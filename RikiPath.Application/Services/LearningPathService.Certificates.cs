using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Application.Exceptions;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.LearningPaths;
using RikiPath.Application.Responses.PlacementTests;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public partial class LearningPathService
{
    private sealed record CertCatalogLesson(int Id, string Title, string LevelCode, double ProgressPercent, string SkillCode);

    private sealed record CertSkillAssessment(
        string SkillCode,
        string Label,
        bool HasData,
        bool HasPlacementEvidence,
        double ScorePercent,
        double PlacementScorePercent,
        string TargetLevelCode,
        bool MeetsTarget);

    /// <summary>
    /// AI Personalized Learning Path generator for Kanken (Kanji + Writing) and JSST (Listening + Speaking).
    /// Produces the exact same canonical <see cref="LearningPathResponse"/> contract (DailySchedules, Phases,
    /// SectionAssessments, SystemRoadmapComparison, Strengths/Weaknesses) without requiring new DB entities.
    /// </summary>
    private async Task<ApiResponse<LearningPathResponse>> GenerateNonJlptLearningPathAsync(
        int userId,
        UserAccount user,
        CertificateLevel starting,
        CertificateLevel target,
        IReadOnlyList<CertificateLevel> familyLevels,
        PlacementTestResultResponse placementForPlan,
        int? originalStartLevelId,
        int? originalTargetLevelId,
        int dailyStudyMinutes,
        int dailyStudyMinutesMax,
        DateTime today,
        DateTime? normalizedExamDate,
        int daysUntilExam,
        bool isPreview,
        CancellationToken cancellationToken)
    {
        var family = JlptCurriculum.CertificateFamily(target.Code);
        var certDisplayName = target.CertificateType?.Name?.Trim() ?? family;
        var certName = $"{certDisplayName} {target.Code}";
        var canonicalSkills = JlptCurriculum.CanonicalSkillsForLevel(target.Code);

        generationTracker?.ReportStage(userId, LearningPathGenerationStages.Analyzing);

        var assessmentConfig = placementConfigService is null
            ? null
            : await placementConfigService.ResolveEffectiveConfigAsync(target.Id, cancellationToken);

        var sectionAssessments = assessmentConfig is not null
            ? PracticeTestService.AssessNonJlptCertificateSkills(
                placementForPlan,
                target.Code,
                assessmentConfig,
                placementForPlan.Sections)
            : BuildFallbackCertSectionAssessments(placementForPlan, target.Code, canonicalSkills);

        AdaptiveSkillProfileService.Result? adaptiveProfile = null;
        try
        {
            adaptiveProfile = await (adaptiveSkillProfileService ?? new AdaptiveSkillProfileService(unitOfWork, placementConfigService))
                .BuildProfileAsync(userId, target.Id, target.Code, user.LastStudyDate, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not load adaptive skill profile for {Cert}. UserId={UserId}", certName, userId);
        }

        var assessments = canonicalSkills.Select(skillCode =>
        {
            var sec = sectionAssessments.FirstOrDefault(s => string.Equals(s.SkillCode, skillCode, StringComparison.OrdinalIgnoreCase));
            var prof = adaptiveProfile?.Skills.FirstOrDefault(s => string.Equals(s.SkillCode, skillCode, StringComparison.OrdinalIgnoreCase));
            var hasPlacement = sec is { HasSufficientEvidence: true };
            var hasProf = prof?.ProficiencyPercent.HasValue == true;
            var placementPct = sec?.ScorePercent ?? 0d;
            var score = hasProf ? prof!.ProficiencyPercent!.Value : placementPct;
            var meets = sec?.EstimatedLevelCode is not null;
            return new CertSkillAssessment(
                skillCode,
                JlptCurriculum.SkillLabel(skillCode),
                hasPlacement || hasProf,
                hasPlacement,
                score,
                placementPct,
                target.Code,
                meets);
        }).ToList();

        // Load eligible lessons for this certificate level (and foundational levels below if needed)
        var catalog = await LoadNonJlptCatalogAsync(userId, target, familyLevels, canonicalSkills, cancellationToken);
        if (catalog.Count == 0)
        {
            return ApiResponse<LearningPathResponse>.Fail(
                $"Chưa có bài học khả dụng cho {certName}. Vui lòng khởi động lại hệ thống để nạp học liệu {certDisplayName}.",
                HttpStatusCode.BadRequest,
                errorCode: "LEARNING_PATH_NO_ELIGIBLE_LESSONS");
        }

        var catalogById = catalog.ToDictionary(c => c.Id);
        var lessonsWithPractice = await LessonPracticeProgress.WithReadyExercisesAsync(
            unitOfWork, catalogById.Keys.ToArray(), cancellationToken);

        var studyMinutesBySkill = assessments.ToDictionary(
            a => a.SkillCode,
            a => LearningPathPlanningPolicy.EstimateStudyDays(a.MeetsTarget ? 0 : 1, a.ScorePercent, a.HasData, 60) * 20,
            StringComparer.OrdinalIgnoreCase);
        var requiredStudyMinutes = Math.Max(300, studyMinutesBySkill.Values.Sum());
        var availableStudyDays = normalizedExamDate.HasValue
            ? LearningPathPlanningPolicy.AvailableStudyDays(today, normalizedExamDate.Value)
            : (int?)null;
        var scenarios = BuildStudyTimeScenarios(
            requiredStudyMinutes,
            availableStudyDays,
            dailyStudyMinutes,
            dailyStudyMinutesMax,
            assessments.All(a => a.HasPlacementEvidence));
        var suggestedDailyMinutes = scenarios
            .FirstOrDefault(x => x.MinutesPerDay >= dailyStudyMinutes && x.CanMeetRequestedExamDate == true)
            ?.MinutesPerDay;
        var planningDailyStudyMinutes = suggestedDailyMinutes is { } feasible && feasible <= dailyStudyMinutesMax
            ? feasible
            : dailyStudyMinutes;
        var recommendedStudyDays = Math.Max(7, (int)Math.Ceiling(requiredStudyMinutes / (double)planningDailyStudyMinutes));
        bool? isExamDateRealistic = availableStudyDays.HasValue
            ? availableStudyDays.Value < recommendedStudyDays ? false : assessments.All(a => a.HasPlacementEvidence) ? true : null
            : null;
        DateTime? suggestedExamDate = isExamDateRealistic == false
            ? today.AddDays(recommendedStudyDays + LearningPathPlanningPolicy.RestDays)
            : null;
        var planningExamDate = suggestedExamDate ?? normalizedExamDate;
        var studyDeadline = planningExamDate?.AddDays(-LearningPathPlanningPolicy.RestDays);
        var totalStudyDays = studyDeadline.HasValue ? Math.Max(1, (studyDeadline.Value - today).Days) : recommendedStudyDays;
        var configuredPlanDays = aiRuntimeOptions?.Value?.EvaluationGuardrails?.LearningPathPlanDays is >= 1 and <= 90
            ? aiRuntimeOptions.Value.EvaluationGuardrails.LearningPathPlanDays
            : DefaultPlanDays;
        var planDays = normalizedExamDate.HasValue
            ? Math.Max(1, Math.Min(totalStudyDays, configuredPlanDays))
            : configuredPlanDays;

        // Load Admin LearningPathCriteriaSet for this certificate pair (e.g. 5-KYU → 5-KYU or LV4-6 → LV4-6)
        var adminCriteria = learningPathCriteriaProvider?.GetFor(starting.Code, target.Code)
            ?? learningPathCriteriaProvider?.GetFor(target.Code, target.Code);

        // Calculate priority share across certificate skills, blended with Admin skill weights if configured
        var availableSkills = catalog.Select(c => c.SkillCode).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var weights = assessments
            .Where(a => availableSkills.Contains(a.SkillCode, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(
                a => a.SkillCode,
                a => Math.Max(10d, (110d - a.ScorePercent) * (a.MeetsTarget ? 0.65d : 1.15d)),
                StringComparer.OrdinalIgnoreCase);
        var totalWeight = Math.Max(1d, weights.Values.Sum());
        var studyShare = weights.ToDictionary(kv => kv.Key, kv => kv.Value * 100d / totalWeight, StringComparer.OrdinalIgnoreCase);
        ApplyNonJlptAdminSkillWeights(studyShare, availableSkills, adminCriteria);
        foreach (var sec in sectionAssessments)
        {
            sec.SuggestedStudySharePercent = Math.Round(studyShare.GetValueOrDefault(sec.SkillCode), 1);
        }

        var coverageWarnings = assessments
            .Where(a => !catalog.Any(c => string.Equals(c.SkillCode, a.SkillCode, StringComparison.OrdinalIgnoreCase)))
            .Select(a => $"Danh mục hiện chưa có bài học khả dụng cho {a.Label}; lịch tập trung vào các kỹ năng đã có học liệu.")
            .ToList();

        // Ask AI to allocate daily lesson counts across the certificate's skills; fall back deterministically if AI fails formatting.
        generationTracker?.ReportStage(userId, LearningPathGenerationStages.Designing, completedBatches: 0, totalBatches: 1, planDurationDays: planDays);
        List<Dictionary<string, int>>? aiDailyCounts = null;
        try
        {
            var prompt = BuildNonJlptPrompt(
                certName, family, assessments, catalog, studyShare, adminCriteria, planDays, planningDailyStudyMinutes, today, planningExamDate);
            var rawJson = StripCodeFence(await aiClient.GenerateLearningPathJsonAsync(userId, prompt, cancellationToken));
            aiDailyCounts = TryParseNonJlptDailyCounts(rawJson, canonicalSkills, planDays);
        }
        catch (AiQuotaExceededException ex)
        {
            logger.LogWarning(ex, "AI learning path quota exceeded for {Cert}. UserId={UserId}", certName, userId);
            return ApiResponse<LearningPathResponse>.Fail(ex.Message, HttpStatusCode.TooManyRequests, errorCode: "LEARNING_PATH_AI_QUOTA");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "AI returned non-standard schedule for {Cert}; falling back to adaptive weighted schedule.", certName);
        }

        var dailyCounts = aiDailyCounts ?? BuildDeterministicNonJlptDailyCounts(canonicalSkills, catalog, studyShare, planDays, planningDailyStudyMinutes);
        var allSchedules = MaterializeNonJlptDailySchedules(
            dailyCounts, canonicalSkills, catalog, lessonsWithPractice, assessments, today, planningDailyStudyMinutes, dailyStudyMinutesMax);

        var (strengths, weaknesses) = BuildNonJlptNarrative(assessments, certName);
        var summary = $"Lộ trình AI {planDays} ngày hướng tới {certName}, phân bổ ưu tiên theo kết quả đánh giá năng lực và tiến độ thực tế.";
        var feasibility = normalizedExamDate.HasValue
            ? $"Còn {availableStudyDays} ngày ôn tập trước 3 ngày nghỉ; nhu cầu ước tính khoảng {recommendedStudyDays} ngày cho mục tiêu {certName}."
            : $"Ước tính cần khoảng {recommendedStudyDays} ngày ôn đều đặn ({planningDailyStudyMinutes} phút/ngày) để vững kiến thức cho mục tiêu {certName}.";
        var officialStructureNote = family == "KANKEN"
            ? "Kanken đánh giá chuyên sâu Đọc Hán tự (読み) và Viết tay Hán tự (書き取り). Kỳ thi giấy công khai tổ chức 3 lần/năm (tháng 2, tháng 6, tháng 10) và có thi CBT linh hoạt quanh năm."
            : "JSST đánh giá kỹ năng Nghe hiểu và Nói phản xạ tiếng Nhật qua hệ thống ghi âm tự động (10 câu hỏi theo tình huống thực tế), có thể đặt lịch thi linh hoạt quanh năm.";
        var configuredFocusTopics = adminCriteria?.FocusTopics
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var focusTopics = configuredFocusTopics is { Count: > 0 }
            ? configuredFocusTopics
            : assessments
                .OrderBy(a => a.HasData ? a.ScorePercent : -1)
                .Select(a => $"{a.Label} ({certName})")
                .ToList();

        generationTracker?.ReportStage(userId, LearningPathGenerationStages.Saving, completedBatches: 1, totalBatches: 1, planDurationDays: planDays);

        try
        {
            var generatedAt = BusinessDateHelper.EnsureUtc(UtcNowProvider());
            var response = new LearningPathResponse
            {
                UserId = userId,
                GeneratedAt = generatedAt,
                Status = isPreview ? "DRAFT" : "ACTIVE",
                Horizon = LearningPathPlanningPolicy.ClassifyHorizon(assessments.Any(a => !a.MeetsTarget) ? 1 : 0, recommendedStudyDays, assessments.All(a => a.HasPlacementEvidence)),
                PlanDurationDays = planDays,
                TargetExamDate = normalizedExamDate,
                DaysUntilExam = normalizedExamDate.HasValue ? daysUntilExam : null,
                HasTargetExamDate = normalizedExamDate.HasValue,
                StartingJlptLevelId = starting.Id,
                StartingStudyLevelCode = starting.Code,
                TargetJlptLevelId = target.Id,
                PreviewExpiresAt = isPreview ? generatedAt.AddHours(24) : null,
                ConfirmedAt = isPreview ? null : generatedAt,
                PlacementAttemptId = placementForPlan.AttemptId,
                PlacementSubmittedAt = placementForPlan.SubmittedAt,
                DailyStudyMinutes = planningDailyStudyMinutes,
                AvailableStudyDays = availableStudyDays,
                CertificateTypeId = target.CertificateTypeId,
                CertificateTypeName = certDisplayName,
                TargetCertificateLevelId = target.Id,
                DailyStudyMinutesMin = dailyStudyMinutes,
                DailyStudyMinutesMax = dailyStudyMinutesMax,
                TotalStudyDays = planDays,
                DetailedPlanEndDate = today.AddDays(planDays - 1),
                SuggestedDailyStudyMinutes = suggestedDailyMinutes,
                RequiresMoreDailyStudyTime = suggestedDailyMinutes > dailyStudyMinutes,
                StudyTimeScenarios = scenarios,
                StudyTimeAdvice = BuildStudyTimeAdvice(scenarios, dailyStudyMinutes, dailyStudyMinutesMax, suggestedDailyMinutes),
                OfficialExamStructureNote = officialStructureNote,
                PlanningExamDate = planningExamDate,
                IsAlternativePlan = isExamDateRealistic == false,
                StudyDeadline = studyDeadline,
                RestStartDate = planningExamDate?.AddDays(-LearningPathPlanningPolicy.RestDays),
                LastStudyDate = today.AddDays(planDays - 1),
                Readiness = assessments.Any(a => !a.HasPlacementEvidence) ? "insufficient_data"
                    : isExamDateRealistic == false ? "at_risk"
                    : !normalizedExamDate.HasValue ? "date_required" : "potentially_feasible",
                SectionAssessments = sectionAssessments,
                ContentCoverageWarnings = coverageWarnings,
                Phases = BuildPhases(today, planDays),
                Summary = summary,
                Strengths = strengths,
                Weaknesses = weaknesses,
                Feasibility = feasibility,
                IsExamDateRealistic = isExamDateRealistic,
                RecommendedStudyDays = recommendedStudyDays,
                SuggestedExamDate = suggestedExamDate,
                FocusTopics = focusTopics,
                DailySchedules = allSchedules,
            };
            RefreshDayAvailability(response);
            response.SystemRoadmapComparison = BuildSystemRoadmapComparison(response);

            ApiResponse<LearningPathResponse>? conflict = null;
            await unitOfWork.ExecuteInTransactionAsync(async transactionCancellationToken =>
            {
                var lockedUser = await unitOfWork.UserAccounts.GetByIdForUpdateAsync(userId, transactionCancellationToken);
                if (lockedUser is null)
                {
                    conflict = ApiResponse<LearningPathResponse>.NotFound("Không tìm thấy người dùng.");
                    return;
                }
                var current = await unitOfWork.RecommendedLearningPaths.GetActiveByUserIdAsync(userId, transactionCancellationToken);
                if ((!isPreview && current is not null) ||
                    (!isPreview && (lockedUser.StartingCertificateLevelId ?? lockedUser.TargetCertificateLevelId) != originalStartLevelId) ||
                    (lockedUser.TargetCertificateLevelId != originalTargetLevelId && !isPreview))
                {
                    conflict = ApiResponse<LearningPathResponse>.Fail(
                        "Hồ sơ hoặc lộ trình đã thay đổi; vui lòng tải lại.",
                        HttpStatusCode.Conflict, errorCode: "PATH_PREVIEW_REQUIRED");
                    return;
                }

                var suggestion = new RecommendedLearningPath
                {
                    UserId = userId,
                    GeneratedAt = generatedAt,
                    Version = await unitOfWork.RecommendedLearningPaths.GetNextVersionAsync(userId, transactionCancellationToken),
                    Status = isPreview ? LearningPathStatus.Draft : LearningPathStatus.Active,
                    StartingCertificateLevelId = starting.Id,
                    TargetCertificateLevelId = target.Id,
                    BaseActivePathId = current?.Id,
                    PreviewExpiresAt = response.PreviewExpiresAt,
                    ConfirmedAt = response.ConfirmedAt,
                    SuggestionJson = JsonSerializer.Serialize(response, StoredPathJsonOptions),
                    Summary = summary,
                    IsViewed = false,
                };
                if (!isPreview)
                {
                    lockedUser.StartingCertificateLevelId = starting.Id;
                    lockedUser.TargetCertificateLevelId = target.Id;
                    lockedUser.DailyStudyMinutes = dailyStudyMinutes;
                    lockedUser.DailyStudyMinutesMin = dailyStudyMinutes;
                    lockedUser.DailyStudyMinutesMax = dailyStudyMinutesMax;
                    lockedUser.TargetExamDate = normalizedExamDate;
                    lockedUser.LearningMode = LearningMode.AiPersonalized;
                    lockedUser.LearningGoalVersion++;
                    unitOfWork.UserAccounts.Update(lockedUser);
                }
                await unitOfWork.RecommendedLearningPaths.AddAsync(suggestion, transactionCancellationToken);
                await unitOfWork.SaveChangesAsync(transactionCancellationToken);
                response.PathId = suggestion.Id;
                response.Version = suggestion.Version;
                response.BaseActivePathId = current?.Id;
            }, cancellationToken);

            if (conflict is not null)
                return conflict;

            return ApiResponse<LearningPathResponse>.Success(response);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to save {Cert} learning path. UserId={UserId}", certName, userId);
            return ApiResponse<LearningPathResponse>.Fail(
                "Đã tạo lộ trình nhưng lưu trữ thất bại, vui lòng thử lại.",
                HttpStatusCode.InternalServerError,
                errors: BuildDebugErrors(ex));
        }
    }

    private async Task<List<CertCatalogLesson>> LoadNonJlptCatalogAsync(
        int userId,
        CertificateLevel target,
        IReadOnlyList<CertificateLevel> familyLevels,
        IReadOnlyList<string> canonicalSkills,
        CancellationToken cancellationToken)
    {
        var lessonProgresses = await unitOfWork.LessonProgresses.GetByUserAsync(userId, cancellationToken) ?? [];
        var languageSkills = await unitOfWork.LanguageSkills.GetAllAsync(cancellationToken);
        var skillCodeById = languageSkills.ToDictionary(
            s => s.Id,
            s => JlptCurriculum.ResolveSkillCode(s.Id, s.Code, s.Name));
        var progressByLesson = lessonProgresses
            .GroupBy(p => p.LessonId)
            .ToDictionary(g => g.Key, g => g.Max(p => Convert.ToDouble(p.ProgressPercent)));

        var targetRank = JlptCurriculum.CertificateRank(target.Code);
        var candidateLevels = familyLevels
            .Where(l => JlptCurriculum.CertificateRank(l.Code) > 0 && JlptCurriculum.CertificateRank(l.Code) <= targetRank)
            .OrderByDescending(l => l.Id == target.Id)
            .ThenByDescending(l => JlptCurriculum.CertificateRank(l.Code))
            .ToList();

        var allowedSkills = new HashSet<string>(canonicalSkills, StringComparer.OrdinalIgnoreCase);
        var catalog = new List<CertCatalogLesson>();

        foreach (var level in candidateLevels)
        {
            var levelLessons = await unitOfWork.Lessons.GetByCertificateLevelAsync(level.Id, cancellationToken);
            foreach (var lesson in levelLessons.OrderBy(l => l.SortOrder).ThenBy(l => l.Id))
            {
                var skillCode = lesson.LanguageSkillId is int sid && skillCodeById.TryGetValue(sid, out var resolved)
                    ? resolved
                    : canonicalSkills[0];
                if (!allowedSkills.Contains(skillCode))
                    continue;

                var progress = progressByLesson.GetValueOrDefault(lesson.Id);
                catalog.Add(new CertCatalogLesson(lesson.Id, lesson.Title, level.Code, progress, skillCode));
            }
            // Prefer target level lessons when already rich enough
            if (level.Id == target.Id && catalog.Count >= 4)
                break;
        }

        var unfinished = catalog.Where(c => c.ProgressPercent < CompletedPercent).DistinctBy(c => c.Id).ToList();
        return unfinished.Count > 0 ? unfinished.Take(MaxCatalogLessons).ToList() : catalog.DistinctBy(c => c.Id).Take(MaxCatalogLessons).ToList();
    }

    private static List<LearningPathSectionAssessmentResponse> BuildFallbackCertSectionAssessments(
        PlacementTestResultResponse placement,
        string targetCode,
        IReadOnlyList<string> canonicalSkills)
    {
        return canonicalSkills.Select(skillCode =>
        {
            var matching = (placement.Sections ?? [])
                .Where(s => string.Equals(
                    JlptCurriculum.ResolveSkillCode(null, s.LanguageSkillCode, string.IsNullOrWhiteSpace(s.LanguageSkillName) ? s.SectionTitle : s.LanguageSkillName),
                    skillCode,
                    StringComparison.OrdinalIgnoreCase) && s.TotalCount > 0)
                .ToList();
            var total = matching.Sum(s => s.TotalCount);
            var correct = matching.Sum(s => s.CorrectCount);
            var pct = total > 0 ? Math.Round(correct * 100d / total, 2) : (double?)null;
            return new LearningPathSectionAssessmentResponse
            {
                SkillCode = skillCode,
                Skill = JlptCurriculum.SkillLabel(skillCode),
                SectionTitle = JlptCurriculum.SkillLabel(skillCode),
                TargetLevelCode = targetCode,
                HasData = total > 0,
                HasSufficientEvidence = total > 0,
                EstimatedLevelCode = pct >= 70 ? targetCode : null,
                HighestTestedLevelCode = total > 0 ? targetCode : null,
                RecommendedStudyLevelCode = targetCode,
                CorrectCount = correct,
                TotalCount = total,
                ScorePercent = pct,
                Priority = total == 0 ? "needs_assessment" : pct >= 70 ? "maintenance" : "high",
            };
        }).ToList();
    }

    private static void ApplyNonJlptAdminSkillWeights(
        Dictionary<string, double> studyShare,
        IReadOnlyCollection<string> availableSkills,
        RikiPath.Domain.LearningPathCriteriaSet? criteria)
    {
        if (criteria is null) return;

        int AdminWeight(string skillCode) => skillCode.Trim().ToLowerInvariant() switch
        {
            "vocabulary" => criteria.VocabularyWeightPercent,
            "kanji" => criteria.KanjiWeightPercent,
            "grammar" => criteria.GrammarWeightPercent,
            "reading" => criteria.ReadingWeightPercent,
            "listening" => criteria.ListeningWeightPercent,
            "writing" => criteria.WritingWeightPercent,
            "speaking" => criteria.SpeakingWeightPercent,
            _ => 0,
        };

        var availableAdminWeight = availableSkills.Sum(AdminWeight);
        if (availableAdminWeight <= 0) return;
        var adminInfluence = Math.Clamp(criteria.AdminSkillWeightInfluencePercent, 0, 50) / 100d;

        foreach (var skill in availableSkills)
        {
            var personalizedPercent = studyShare.GetValueOrDefault(skill);
            var adminPercent = AdminWeight(skill) * 100d / availableAdminWeight;
            studyShare[skill] = personalizedPercent * (1d - adminInfluence) + adminPercent * adminInfluence;
        }
    }

    private static string BuildNonJlptPrompt(
        string certName,
        string family,
        IReadOnlyList<CertSkillAssessment> assessments,
        IReadOnlyList<CertCatalogLesson> catalog,
        IReadOnlyDictionary<string, double> studyShare,
        RikiPath.Domain.LearningPathCriteriaSet? adminCriteria,
        int planDays,
        int dailyStudyMinutes,
        DateTime today,
        DateTime? planningExamDate)
    {
        var skillKeys = assessments.Select(a => a.SkillCode).ToList();
        var availableCounts = skillKeys.ToDictionary(
            key => key,
            key => catalog.Count(c => string.Equals(c.SkillCode, key, StringComparison.OrdinalIgnoreCase)));

        var sb = new StringBuilder();
        sb.AppendLine($"BẮT BUỘC: Chỉ trả về JSON phân bổ số bài học mỗi ngày cho lộ trình {certName} ({family}). Không viết giải thích hay markdown.");
        sb.AppendLine($"Lập đúng {planDays} ngày (day = 1..{planDays}), từ {today:dd/MM/yyyy}, thời lượng học {dailyStudyMinutes} phút/ngày.");
        if (planningExamDate.HasValue)
            sb.AppendLine($"Ngày thi dự kiến: {planningExamDate.Value:dd/MM/yyyy}.");
        sb.AppendLine("Điểm đánh giá theo kỹ năng:");
        foreach (var a in assessments)
        {
            sb.AppendLine($"- {a.SkillCode} ({a.Label}): {a.ScorePercent:0.#}% | Tỷ trọng mục tiêu: {studyShare.GetValueOrDefault(a.SkillCode):0.#}% | Số bài khả dụng: {availableCounts.GetValueOrDefault(a.SkillCode)}");
        }
        if (adminCriteria is not null)
        {
            sb.AppendLine("\n[TIÊU CHÍ ADMIN CHO CẶP CẤP ĐỘ NÀY]");
            if (!string.IsNullOrWhiteSpace(adminCriteria.GoalDescription))
                sb.AppendLine($"Mô tả mục tiêu: {adminCriteria.GoalDescription}");
            if (adminCriteria.GoalCriteria is { Count: > 0 })
                sb.AppendLine("Điều kiện đạt mục tiêu: " + string.Join("; ", adminCriteria.GoalCriteria));
            if (adminCriteria.FocusTopics is { Count: > 0 })
                sb.AppendLine("Chủ đề ưu tiên: " + string.Join(", ", adminCriteria.FocusTopics));
            if (adminCriteria.AvoidTopics is { Count: > 0 })
                sb.AppendLine("Chủ đề cần tránh: " + string.Join(", ", adminCriteria.AvoidTopics));
            if (!string.IsNullOrWhiteSpace(adminCriteria.AdditionalInstructions))
                sb.AppendLine($"Hướng dẫn bổ sung: {adminCriteria.AdditionalInstructions}");
        }
        sb.AppendLine($"Định dạng JSON bắt buộc: {{\"dailySchedules\":[{{\"day\":1,\"lessonCounts\":{{{string.Join(",", skillKeys.Select(k => $"\"{k}\":1"))}}}}}]}}.");
        sb.AppendLine($"Mỗi ngày có tổng từ 1 đến 3 bài học (không vượt số bài khả dụng mỗi kỹ năng). Ưu tiên kỹ năng có điểm thấp hơn.");
        return sb.ToString();
    }

    private static List<Dictionary<string, int>>? TryParseNonJlptDailyCounts(
        string rawJson,
        IReadOnlyList<string> canonicalSkills,
        int expectedDays)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            if (!doc.RootElement.TryGetProperty("dailySchedules", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return null;

            var result = new List<Dictionary<string, int>>();
            foreach (var dayEl in arr.EnumerateArray())
            {
                if (dayEl.ValueKind != JsonValueKind.Object) continue;
                var counts = canonicalSkills.ToDictionary(k => k, _ => 0, StringComparer.OrdinalIgnoreCase);
                if (dayEl.TryGetProperty("lessonCounts", out var obj) && obj.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in obj.EnumerateObject())
                    {
                        var normKey = NormalizeComparisonSkillKey(prop.Name);
                        if (counts.ContainsKey(normKey) && prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out var val) && val >= 0)
                        {
                            counts[normKey] = Math.Min(3, val);
                        }
                    }
                }
                if (counts.Values.Sum() == 0)
                    counts[canonicalSkills[result.Count % canonicalSkills.Count]] = 1;
                result.Add(counts);
            }

            return result.Count == expectedDays ? result : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<Dictionary<string, int>> BuildDeterministicNonJlptDailyCounts(
        IReadOnlyList<string> canonicalSkills,
        IReadOnlyList<CertCatalogLesson> catalog,
        IReadOnlyDictionary<string, double> studyShare,
        int planDays,
        int dailyStudyMinutes)
    {
        var lessonsPerDay = dailyStudyMinutes >= 90 ? 3 : dailyStudyMinutes >= 45 ? 2 : 1;
        var orderedSkills = canonicalSkills
            .Where(s => catalog.Any(c => string.Equals(c.SkillCode, s, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(s => studyShare.GetValueOrDefault(s))
            .ToList();
        if (orderedSkills.Count == 0) orderedSkills = canonicalSkills.ToList();

        var list = new List<Dictionary<string, int>>(planDays);
        for (var day = 0; day < planDays; day++)
        {
            var counts = canonicalSkills.ToDictionary(k => k, _ => 0, StringComparer.OrdinalIgnoreCase);
            for (var slot = 0; slot < lessonsPerDay; slot++)
            {
                var skill = orderedSkills[(day + slot) % orderedSkills.Count];
                var cap = Math.Max(1, catalog.Count(c => string.Equals(c.SkillCode, skill, StringComparison.OrdinalIgnoreCase)));
                if (counts[skill] < cap)
                    counts[skill]++;
            }
            list.Add(counts);
        }
        return list;
    }

    private static List<DailyScheduleResponse> MaterializeNonJlptDailySchedules(
        List<Dictionary<string, int>> dailyCounts,
        IReadOnlyList<string> canonicalSkills,
        IReadOnlyList<CertCatalogLesson> catalog,
        IReadOnlySet<int> lessonsWithPractice,
        IReadOnlyList<CertSkillAssessment> assessments,
        DateTime today,
        int planningDailyStudyMinutes,
        int dailyStudyMinutesMax)
    {
        var assessmentBySkill = assessments.ToDictionary(a => a.SkillCode, StringComparer.OrdinalIgnoreCase);
        var candidatesBySkill = canonicalSkills.ToDictionary(
            skill => skill,
            skill =>
            {
                var assessment = assessmentBySkill.GetValueOrDefault(skill);
                var prioritizePractice = assessment is null || !assessment.HasData || !assessment.MeetsTarget;
                return catalog
                    .Where(l => string.Equals(l.SkillCode, skill, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(l => prioritizePractice && lessonsWithPractice.Contains(l.Id))
                    .ThenBy(l => l.ProgressPercent)
                    .ThenBy(l => l.Id)
                    .ToList();
            },
            StringComparer.OrdinalIgnoreCase);
        var cursorBySkill = canonicalSkills.ToDictionary(skill => skill, _ => 0, StringComparer.OrdinalIgnoreCase);

        var schedules = new List<DailyScheduleResponse>(dailyCounts.Count);
        for (var i = 0; i < dailyCounts.Count; i++)
        {
            var counts = dailyCounts[i];
            var dayNum = i + 1;
            var lessonIds = new List<int>();
            var lessonTitles = new List<string>();
            var actualCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var skill in canonicalSkills)
            {
                var requested = Math.Max(0, counts.GetValueOrDefault(skill));
                var candidates = candidatesBySkill[skill];
                if (candidates.Count == 0 || requested == 0)
                {
                    actualCounts[skill] = 0;
                    continue;
                }

                var take = Math.Min(requested, candidates.Count);
                var cursor = cursorBySkill[skill];
                for (var k = 0; k < take; k++)
                {
                    var lesson = candidates[(cursor + k) % candidates.Count];
                    lessonIds.Add(lesson.Id);
                    lessonTitles.Add(lesson.Title);
                }
                cursorBySkill[skill] = (cursor + take) % candidates.Count;
                actualCounts[skill] = take;
            }

            // Guarantee at least 1 lesson per day
            if (lessonIds.Count == 0 && catalog.Count > 0)
            {
                var fallback = catalog[i % catalog.Count];
                lessonIds.Add(fallback.Id);
                lessonTitles.Add(fallback.Title);
                actualCounts[fallback.SkillCode] = 1;
            }

            var activeDaySkills = actualCounts
                .Where(kv => kv.Value > 0)
                .OrderByDescending(kv => kv.Value)
                .ToList();

            schedules.Add(new DailyScheduleResponse
            {
                Day = dayNum,
                Date = today.AddDays(dayNum - 1),
                CoreStudyMinutes = planningDailyStudyMinutes,
                OptionalStudyMinutes = Math.Max(0, dailyStudyMinutesMax - planningDailyStudyMinutes),
                LessonIds = lessonIds,
                Lessons = lessonTitles,
                LessonCountsBySkill = actualCounts,
                Skills = activeDaySkills.Select(kv => kv.Key).ToList(),
                Title = activeDaySkills.Count == 0
                    ? $"Ngày {dayNum}: Ôn tập"
                    : $"Ngày {dayNum}: {string.Join(" + ", activeDaySkills.Select(kv => JlptCurriculum.SkillLabel(kv.Key)))}",
                Focus = activeDaySkills.Count == 0
                    ? "Ôn tập củng cố kiến thức."
                    : string.Join("; ", activeDaySkills.Select(kv => $"{JlptCurriculum.SkillLabel(kv.Key)}: {kv.Value} bài")),
            });
        }

        return schedules;
    }

    private static (List<string> Strengths, List<string> Weaknesses) BuildNonJlptNarrative(
        IReadOnlyList<CertSkillAssessment> assessments,
        string certName)
    {
        var strengths = new List<string>();
        var weaknesses = new List<string>();
        foreach (var a in assessments)
        {
            if (!a.HasData)
            {
                weaknesses.Add($"{a.Label}: chưa có đủ dữ liệu đánh giá cho {certName}; hệ thống ưu tiên xếp bài nền tảng.");
            }
            else if (a.MeetsTarget)
            {
                strengths.Add($"{a.Label}: đạt {a.ScorePercent:0.#}% — nền tảng vững cho mục tiêu {certName}.");
            }
            else
            {
                weaknesses.Add($"{a.Label}: đạt {a.ScorePercent:0.#}% — cần tăng cường luyện tập để đạt ngưỡng mục tiêu {certName}.");
            }
        }
        return (strengths, weaknesses);
    }
}
