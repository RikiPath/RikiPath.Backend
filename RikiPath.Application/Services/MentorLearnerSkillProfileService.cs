using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Helpers;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MockTests;
using RikiPath.Application.Responses.MentorMeetings;
using RikiPath.Application.Responses.PlacementTests;
using RikiPath.Domain;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed class MentorLearnerSkillProfileService(
    IUnitOfWork uow,
    IClaimService claims,
    IMentorGroupPolicyService? groupPolicies = null,
    IPracticeTestService? assessmentEngine = null,
    IPlacementAssessmentConfigService? placementConfigService = null) : IMentorLearnerSkillProfileService
{
    private static readonly JsonSerializerOptions FeedbackJsonOptions = new(JsonSerializerDefaults.Web);
    private sealed record FeedbackEnvelope(string? Feedback);
    private sealed record SkillSample(double Score, DateTime At, string Source);
    private sealed record SkillDescriptor(string Code, string Label);

    private static string SkillLabelVi(string codeOrName, string? fallbackName = null)
    {
        var key = (codeOrName ?? string.Empty).Trim().ToLowerInvariant();
        return key switch
        {
            "vocabulary" or "vocab" or "từ vựng" => "Từ vựng",
            "kanji" or "hán tự" => "Hán tự",
            "grammar" or "ngữ pháp" => "Ngữ pháp",
            "listening" or "nghe" or "nghe hiểu" => "Nghe hiểu",
            "reading" or "đọc" or "đọc hiểu" => "Đọc hiểu",
            "writing" or "viết" => "Viết",
            "speaking" or "nói" => "Nói",
            _ => string.IsNullOrWhiteSpace(fallbackName) ? codeOrName : fallbackName.Trim(),
        };
    }

    private static string NormalizeSkillKey(int? skillId, string? skillCode, string? skillName)
    {
        var resolved = JlptCurriculum.ResolveSkillCode(skillId, skillCode, skillName);
        if (!string.IsNullOrWhiteSpace(resolved))
            return resolved.ToLowerInvariant();
        return (skillCode ?? skillName ?? "vocabulary").Trim().ToLowerInvariant();
    }

    private static int SkillSortOrder(string? code) => (code ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "vocabulary" or "vocab" => 1,
        "kanji" => 2,
        "grammar" => 3,
        "reading" => 4,
        "listening" => 5,
        "writing" => 6,
        "speaking" => 7,
        _ => 99,
    };

    private static string? ExtractPlacementLevelCode(
        string? explicitCode,
        string? sectionTitle,
        IReadOnlyList<Responses.PlacementTests.PlacementLevelBreakdownItem> levelBreakdowns)
    {
        var code = (explicitCode ?? string.Empty).Trim().ToUpperInvariant();
        if (JlptCurriculum.Rank(code) > 0)
            return code;
        if (!string.IsNullOrWhiteSpace(sectionTitle))
        {
            var m = Regex.Match(sectionTitle.ToUpperInvariant(), @"\bN[1-5]\b");
            if (m.Success && JlptCurriculum.Rank(m.Value) > 0)
                return m.Value;
        }
        if (levelBreakdowns.Count == 1)
        {
            var single = (levelBreakdowns[0].JlptLevelName ?? string.Empty).Trim().ToUpperInvariant();
            if (JlptCurriculum.Rank(single) > 0)
                return single;
        }
        return null;
    }

    private async Task ApplyConfiguredPlacementThresholdsAsync(
        PlacementTestResultResponse result,
        IReadOnlyList<SectionResultItem> sections,
        CancellationToken cancellationToken)
    {
        if (placementConfigService is null)
            return;

        foreach (var breakdown in result.LevelBreakdowns.Where(item => !item.MeetsMinimumSkillThresholds.HasValue))
        {
            var config = await placementConfigService.ResolveEffectiveConfigAsync(breakdown.JlptLevelId, cancellationToken);
            var levelSections = sections.Where(section =>
                    section.JlptLevelId == breakdown.JlptLevelId ||
                    string.Equals(
                        ExtractPlacementLevelCode(section.JlptLevelName, section.SectionTitle, result.LevelBreakdowns),
                        breakdown.JlptLevelName,
                        StringComparison.OrdinalIgnoreCase))
                .ToList();
            var scoresBySkill = levelSections
                .GroupBy(section => NormalizeSkillKey(null, section.LanguageSkillCode, section.LanguageSkillName), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => (Correct: group.Sum(section => section.CorrectCount), Total: group.Sum(section => section.TotalCount)),
                    StringComparer.OrdinalIgnoreCase);
            var rulesToCheck = config.Skills
                .Where(skill => skill.IncludeInAssessment && (!skill.IsOptional || scoresBySkill.ContainsKey(skill.NormalizedSkillCode)))
                .ToList();
            if (rulesToCheck.Count == 0)
                continue;

            breakdown.MeetsMinimumSkillThresholds = rulesToCheck.All(skill =>
                scoresBySkill.TryGetValue(skill.NormalizedSkillCode, out var score)
                && score.Total >= Math.Max(1, skill.MinimumQuestionsRequired)
                && score.Correct * 100d / score.Total >= skill.MinimumScorePercent);
        }
    }

    private static string? TryExtractMentorFeedbackText(string? explicitFeedback, string? gradingFeedbackJson)
    {
        if (!string.IsNullOrWhiteSpace(explicitFeedback))
            return explicitFeedback.Trim();
        if (string.IsNullOrWhiteSpace(gradingFeedbackJson))
            return null;
        try
        {
            var parsed = JsonSerializer.Deserialize<FeedbackEnvelope>(gradingFeedbackJson, FeedbackJsonOptions);
            if (!string.IsNullOrWhiteSpace(parsed?.Feedback))
                return parsed.Feedback.Trim();
        }
        catch (JsonException)
        {
            // Keep plaintext feedback readable if not serialized JSON.
        }
        return gradingFeedbackJson.TrimStart().StartsWith("{", StringComparison.Ordinal) ? null : gradingFeedbackJson.Trim();
    }

    public async Task<ApiResponse<MentorLearnerSkillProfileResponse>> GetLearnerCourseCompetencyAsync(
        int enrollmentId, CancellationToken cancellationToken = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Learner)
            return ApiResponse<MentorLearnerSkillProfileResponse>.Fail("Chỉ học viên mới xem được hồ sơ năng lực của mình.", HttpStatusCode.Forbidden);
        var course = await uow.StudyCourses.Query().AsNoTracking()
            .Where(c => c.Id == enrollmentId && c.LearnerId == actor.Id)
            .Select(c => new { c.Id, c.CohortId })
            .FirstOrDefaultAsync(cancellationToken);
        if (course is null)
            return ApiResponse<MentorLearnerSkillProfileResponse>.NotFound("Không tìm thấy lớp học của bạn.");
        return await GetSkillProfileAsync(actor.Id, course.CohortId, cancellationToken);
    }

    public async Task<ApiResponse<MentorLearnerSkillProfileResponse>> GetSkillProfileAsync(
        int learnerId, int? cohortId = null, CancellationToken cancellationToken = default)
    {
        var actor = claims.GetUserClaim();
        var isAdminActor = actor.Role == Role.Admin;
        var isMentorActor = actor.Role == Role.Mentor;
        var isSelfLearnerActor = actor.Role == Role.Learner && actor.Id == learnerId;
        if (!isAdminActor && !isMentorActor && !isSelfLearnerActor)
            return ApiResponse<MentorLearnerSkillProfileResponse>.Fail(
                "Bạn không có quyền xem hồ sơ năng lực học viên này.", HttpStatusCode.Forbidden);
        if (learnerId <= 0)
            return ApiResponse<MentorLearnerSkillProfileResponse>.Fail("Học viên không hợp lệ.");

        var nowUtc = DateTime.UtcNow;
        int enrollmentId;
        string scopeType;
        StudyCohort? cohort = null;
        StudyCourse? learnerEnrollment = null;

        if (cohortId.HasValue)
        {
            cohort = await uow.StudyCohorts.Query().AsNoTracking()
                .Include(x => x.GroupPolicy)
                .Include(x => x.Enrollments)
                .Include(x => x.Sessions).ThenInclude(s => s.Availability).ThenInclude(a => a.GroupPolicy)
                .AsSplitQuery()
                .FirstOrDefaultAsync(x => x.Id == cohortId.Value, cancellationToken);

            if (cohort is null)
                return ApiResponse<MentorLearnerSkillProfileResponse>.NotFound("Không tìm thấy lớp học.");
            if (isMentorActor && cohort.MentorId != actor.Id)
                return ApiResponse<MentorLearnerSkillProfileResponse>.Fail(
                    "Bạn chỉ được xem hồ sơ học viên thuộc lớp nhóm do mình phụ trách.", HttpStatusCode.Forbidden);

            var cohortEnrollmentSummary = cohort.Enrollments
                .Where(c => c.LearnerId == learnerId
                    && c.PaymentStatus is "Paid" or "PartiallyRefunded"
                    && c.Status is "Active" or "Completed" or "Ready")
                .OrderByDescending(c => c.Id)
                .FirstOrDefault();

            if (cohortEnrollmentSummary is null)
                return ApiResponse<MentorLearnerSkillProfileResponse>.Fail(
                    isMentorActor
                        ? "Bạn chỉ được xem hồ sơ học viên đã ghi danh thuộc lớp do mình phụ trách."
                        : "Không tìm thấy ghi danh hợp lệ tại lớp học này.",
                    HttpStatusCode.Forbidden);

            enrollmentId = cohortEnrollmentSummary.Id;
            learnerEnrollment = await uow.StudyCourses.Query().AsNoTracking()
                .Include(c => c.CertificateLevel)
                .Include(c => c.Sessions)
                .Include(c => c.Homework)
                .AsSplitQuery()
                .FirstOrDefaultAsync(c => c.Id == enrollmentId, cancellationToken);
            scopeType = "Cohort";
        }
        else
        {
            learnerEnrollment = await uow.StudyCourses.Query().AsNoTracking()
                .Include(c => c.CertificateLevel)
                .Include(c => c.Cohort)
                .Include(c => c.Sessions)
                .Include(c => c.Homework)
                .AsSplitQuery()
                .Where(c => c.LearnerId == learnerId
                    && (c.PaymentStatus == "Paid" || c.PaymentStatus == "PartiallyRefunded")
                    && (c.Status == "Active" || c.Status == "Completed" || c.Status == "Ready")
                    && (isAdminActor || isSelfLearnerActor || c.MentorId == actor.Id || (c.Cohort != null && c.Cohort.MentorId == actor.Id)))
                .OrderByDescending(c => c.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (learnerEnrollment is null)
                return ApiResponse<MentorLearnerSkillProfileResponse>.Fail(
                    "Không tìm thấy hồ sơ học tập hợp lệ.", HttpStatusCode.Forbidden);

            enrollmentId = learnerEnrollment.Id;
            scopeType = "Course";
        }

        var learner = await uow.UserAccounts.Query().AsNoTracking()
            .Where(u => u.Id == learnerId && !u.IsDeleted)
            .Select(u => new
            {
                u.Id,
                u.FirstName,
                u.LastName,
                u.AvatarUrl,
                TargetJlptLevel = u.TargetCertificateLevel != null ? u.TargetCertificateLevel.Code : null,
                AssessedJlptLevel = u.AssessedCertificateLevel != null ? u.AssessedCertificateLevel.Code : null,
                u.TargetExamDate,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (learner is null)
            return ApiResponse<MentorLearnerSkillProfileResponse>.NotFound("Không tìm thấy học viên.");

        // 1. Dynamic system skills from DB configuration (never hardcode a fixed count like 7).
        var dbSkills = uow.LanguageSkills is null
            ? []
            : await uow.LanguageSkills.Query().AsNoTracking()
                .Where(s => !s.IsDeleted)
                .OrderBy(s => s.Id)
                .Select(s => new { s.Id, s.Code, s.Name })
                .ToListAsync(cancellationToken);

        var skillDescriptors = new Dictionary<string, SkillDescriptor>(StringComparer.OrdinalIgnoreCase);
        foreach (var ds in dbSkills)
        {
            var key = NormalizeSkillKey(ds.Id, ds.Code, ds.Name);
            if (!skillDescriptors.ContainsKey(key))
                skillDescriptors[key] = new SkillDescriptor(key, SkillLabelVi(key, ds.Name));
        }

        // 2. Cohort lifecycle & baseline cutoff (baseline preserved once class starts).
        int? targetLevelId = cohort is null
            ? learnerEnrollment?.CertificateLevelId
            : await uow.CertificateLevels.Query().AsNoTracking().Where(level => level.Code == cohort.Level)
                .Select(level => (int?)level.Id).FirstOrDefaultAsync(cancellationToken);
        string? targetLevelCode = cohort?.Level ?? learnerEnrollment?.CertificateLevel?.Code;
        var hasClassStarted = false;
        var baselineCutoffUtc = nowUtc;
        var totalScheduledSessionsCount = 0;
        var completedSessionsCount = 0;
        LearnerCompetencyCohortContextResponse? cohortContext = null;

        var deliveredLearnerSessions = (learnerEnrollment?.Sessions ?? [])
            .Where(s => s.Status is "Present" or "Absent" or "ExcusedAbsent" or "Completed")
            .ToList();
        var deliveredSessionNumbers = deliveredLearnerSessions.Select(s => s.Number).Distinct().Count();
        DateTime? earliestDeliveredSessionUtc = deliveredLearnerSessions.Count > 0
            ? deliveredLearnerSessions.Select(s => BusinessDateHelper.EnsureUtc(s.ScheduledAt)).Min()
            : null;

        if (cohort is not null)
        {
            var validSessions = cohort.Sessions
                .Where(s => s.Availability is not null
                    && s.Availability.IsApproved
                    && !s.Availability.IsDeleted
                    && s.Availability.RejectedAt == null)
                .OrderBy(s => s.Availability.StartTime)
                .ToList();
            var firstValidStartUtc = BusinessDateHelper.EnsureUtc(
                validSessions.FirstOrDefault()?.Availability.StartTime ?? cohort.StartsAt);

            var confirmedLearnerCount = cohort.Enrollments
                .Where(c => c.PaymentStatus is "Paid" or "PartiallyRefunded"
                    && c.Status is "Ready" or "Active" or "Completed")
                .Select(c => c.LearnerId)
                .Distinct()
                .Count();

            var hasDeliveredLearnerSession = deliveredLearnerSessions.Count > 0;
            var cohortNotAborted = !string.Equals(cohort.Status, "Cancelled", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(cohort.Status, "Draft", StringComparison.OrdinalIgnoreCase);

            hasClassStarted = string.Equals(cohort.Status, "Completed", StringComparison.OrdinalIgnoreCase)
                || hasDeliveredLearnerSession
                || (cohortNotAborted && confirmedLearnerCount >= 1 && firstValidStartUtc <= nowUtc);

            baselineCutoffUtc = hasClassStarted
                ? (earliestDeliveredSessionUtc.HasValue && earliestDeliveredSessionUtc.Value < firstValidStartUtc
                    ? earliestDeliveredSessionUtc.Value
                    : firstValidStartUtc)
                : nowUtc;

            totalScheduledSessionsCount = Math.Max(validSessions.Count, learnerEnrollment?.TotalSessions ?? 0);
            // Completed sessions come from the persisted session lifecycle, never from the clock alone.
            var endedCohortSessionsCount = string.Equals(cohort.Status, "Completed", StringComparison.OrdinalIgnoreCase)
                ? validSessions.Count
                : validSessions.Count(s => string.Equals(s.Status, "Completed", StringComparison.OrdinalIgnoreCase));
            completedSessionsCount = totalScheduledSessionsCount > 0
                ? Math.Min(totalScheduledSessionsCount, Math.Max(endedCohortSessionsCount, deliveredSessionNumbers))
                : Math.Max(endedCohortSessionsCount, deliveredSessionNumbers);

            var enrolledAtUtc = BusinessDateHelper.EnsureUtc(
                learnerEnrollment?.PaymentConfirmedAtUtc ?? learnerEnrollment?.CreatedAt ?? cohort.CreatedAtUtc);

            cohortContext = new LearnerCompetencyCohortContextResponse(
                cohort.Id,
                cohort.Name,
                targetLevelCode,
                cohort.Status,
                BusinessDateHelper.EnsureUtc(cohort.StartsAt),
                BusinessDateHelper.EnsureUtc(cohort.EndsAt),
                firstValidStartUtc,
                baselineCutoffUtc,
                enrollmentId,
                learnerEnrollment?.Status ?? "Ready",
                enrolledAtUtc,
                learner.AvatarUrl);
        }
        else if (learnerEnrollment is not null)
        {
            var firstStartUtc = BusinessDateHelper.EnsureUtc(learnerEnrollment.StartsAt ?? nowUtc);
            hasClassStarted = string.Equals(learnerEnrollment.Status, "Completed", StringComparison.OrdinalIgnoreCase)
                || deliveredLearnerSessions.Count > 0
                || firstStartUtc <= nowUtc;
            baselineCutoffUtc = hasClassStarted
                ? (earliestDeliveredSessionUtc.HasValue && earliestDeliveredSessionUtc.Value < firstStartUtc
                    ? earliestDeliveredSessionUtc.Value
                    : firstStartUtc)
                : nowUtc;
            totalScheduledSessionsCount = learnerEnrollment.TotalSessions;
            completedSessionsCount = totalScheduledSessionsCount > 0
                ? Math.Min(totalScheduledSessionsCount, deliveredSessionNumbers)
                : deliveredSessionNumbers;
        }

        // 3. A — Official Baseline Placement (strictly before class start once started; never overwritten by later study).
        var allPlacements = await uow.MockTestAttempts.GetPlacementByUserAsync(learnerId, cancellationToken);
        var preStartPlacements = allPlacements
            .Where(a => a.IsCompleted && a.TotalScore.HasValue)
            .Where(a => !hasClassStarted || BusinessDateHelper.EnsureUtc(a.SubmittedAt ?? a.StartedAt) < baselineCutoffUtc)
            .ToList();

        // Class-bound assessments (pinned pre-course baseline and end-of-course attempts) for this learner.
        var courseAssessmentAttempts = cohortId.HasValue
            ? await uow.MockTestAttempts.Query().AsNoTracking()
                .Where(a => a.UserId == learnerId && !a.IsDeleted && a.AttemptKind == AttemptKind.CourseAssessment)
                .ToListAsync(cancellationToken)
            : [];
        var pinnedBaseline = cohortId.HasValue
            ? CourseCompetencyPolicy.PinnedBaseline(courseAssessmentAttempts, cohortId.Value, enrollmentId, hasClassStarted ? baselineCutoffUtc : null)
            : null;
        if (pinnedBaseline is not null)
            preStartPlacements = [pinnedBaseline];

        var baselineCompatibility = PracticeTestService.EvaluatePlacementCompatibility(
            preStartPlacements, targetLevelId, targetLevelCode);
        var chosenPlacementAttempt = baselineCompatibility.CompatibleAttempt ?? baselineCompatibility.LatestAttempt;
        var chosenPlacementResult = baselineCompatibility.CompatibleResult ?? baselineCompatibility.LatestResult;

        BaselinePlacementSummaryResponse? baselinePlacement = null;
        var baselineByJlptSkill = new Dictionary<string, (double ScorePercent, string Label)>(StringComparer.OrdinalIgnoreCase);

        if (chosenPlacementAttempt is not null && chosenPlacementResult is not null)
        {
            var audioEvidence = PracticeTestService.TryGetSkillEvidenceFromSnapshot(chosenPlacementAttempt.QuestionSnapshotJson);
            var rawEvidenceSections = audioEvidence ?? chosenPlacementResult.Sections;
            var evalLevel = !string.IsNullOrWhiteSpace(targetLevelCode)
                ? targetLevelCode
                : (!string.IsNullOrWhiteSpace(chosenPlacementResult.AssessedJlptLevelName) ? chosenPlacementResult.AssessedJlptLevelName : "N5");
            var assessmentConfig = placementConfigService is null
                ? null
                : await placementConfigService.ResolveEffectiveConfigAsync(
                    chosenPlacementResult.AssessmentTargetLevelId ?? targetLevelId, cancellationToken);
            var minimumSamplesBySkill = assessmentConfig?.Skills
                .Where(skill => skill.IncludeInAssessment && skill.MinimumQuestionsRequired > 0)
                .GroupBy(skill => skill.NormalizedSkillCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().MinimumQuestionsRequired, StringComparer.OrdinalIgnoreCase);
            var minimumScorePercentBySkill = assessmentConfig?.Skills
                .Where(skill => skill.IncludeInAssessment)
                .GroupBy(skill => skill.NormalizedSkillCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().MinimumScorePercent, StringComparer.OrdinalIgnoreCase);
            var assessed = JlptSkillAssessmentPolicy.Assess(
                chosenPlacementResult,
                evalLevel,
                audioEvidence,
                minimumSamplesBySkill,
                minimumScorePercentBySkill: minimumScorePercentBySkill);
            await ApplyConfiguredPlacementThresholdsAsync(chosenPlacementResult, rawEvidenceSections, cancellationToken);

            var structureStudySkills = chosenPlacementResult.Sections
                .Select(sec => JlptSkillAssessmentPolicy.Classify(
                    string.IsNullOrWhiteSpace(sec.LanguageSkillName) ? sec.SectionTitle : sec.LanguageSkillName))
                .Where(sk => sk.HasValue)
                .Select(sk => sk!.Value.ToString().ToLowerInvariant())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var baselineSkills = new List<BaselineSkillItemResponse>();
            var baselineStrengths = new List<string>();
            var baselineFocusAreas = new List<string>();
            var handledSkillCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in assessed)
            {
                // Preserve assessed skills OR skills declared in the test structure (e.g. Listening lacking audio), without fabricating missing sections.
                if (!item.HasData && !structureStudySkills.Contains(item.SkillCode))
                    continue;

                handledSkillCodes.Add(item.SkillCode);
                if (item.HasData && item.ScorePercent.HasValue)
                    baselineByJlptSkill[item.SkillCode] = (item.ScorePercent.Value, SkillLabelVi(item.SkillCode, item.SectionTitle));

                var labelVi = SkillLabelVi(item.SkillCode, item.SectionTitle);
                baselineSkills.Add(new BaselineSkillItemResponse(
                    item.SkillCode,
                    labelVi,
                    item.HasData ? item.ScorePercent : null,
                    item.CorrectCount,
                    item.TotalCount,
                    item.Priority,
                    item.HasData ? (item.HasSufficientEvidence ? "Assessed" : "LowSample") : "Unassessed",
                    item.EstimatedLevelCode,
                    item.Comment,
                    item.Recommendation));

                if (item.HasData && item.HasSufficientEvidence && item.Priority == "maintenance")
                    baselineStrengths.Add(labelVi);
                if (item.HasData && item.Priority == "high")
                    baselineFocusAreas.Add(labelVi);
            }

            // Include dynamic additional skills in placement structure (e.g., Kanji, Writing, Speaking) if present.
            foreach (var extraGroup in rawEvidenceSections
                .Select(sec => new
                {
                    Section = sec,
                    StudySkill = JlptSkillAssessmentPolicy.Classify(
                        string.IsNullOrWhiteSpace(sec.LanguageSkillName) ? sec.SectionTitle : sec.LanguageSkillName),
                    Key = NormalizeSkillKey(
                        null,
                        sec.LanguageSkillCode,
                        string.IsNullOrWhiteSpace(sec.LanguageSkillName) ? sec.SectionTitle : sec.LanguageSkillName)
                })
                .Where(x => !x.StudySkill.HasValue && !handledSkillCodes.Contains(x.Key))
                .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                var total = extraGroup.Sum(x => x.Section.TotalCount);
                var correct = extraGroup.Sum(x => x.Section.CorrectCount);
                var labelVi = SkillLabelVi(extraGroup.Key, extraGroup.First().Section.LanguageSkillName);
                double? pct = total > 0 ? Math.Round(correct * 100d / total, 1) : null;
                var sufficient = total >= PlacementAssessmentModePolicy.MinimumQuestionsPerSkillAndLevel;
                var priority = !sufficient ? "needs_assessment" : pct >= 80d ? "maintenance" : "high";
                var status = total <= 0 ? "Unassessed" : (sufficient ? "Assessed" : "LowSample");

                if (pct.HasValue)
                    baselineByJlptSkill[extraGroup.Key] = (pct.Value, labelVi);

                baselineSkills.Add(new BaselineSkillItemResponse(
                    extraGroup.Key,
                    labelVi,
                    pct,
                    correct,
                    total,
                    priority,
                    status,
                    null,
                    total <= 0
                        ? $"{labelVi}: chưa có câu hỏi hợp lệ để chấm điểm."
                        : (!sufficient ? $"{labelVi}: chưa đủ câu hỏi hợp lệ để kết luận mức độ." : null),
                    null));

                if (total > 0 && sufficient && priority == "maintenance")
                    baselineStrengths.Add(labelVi);
                if (total > 0 && priority == "high")
                    baselineFocusAreas.Add(labelVi);
            }

            baselineSkills = baselineSkills
                .OrderBy(s => SkillSortOrder(s.SkillCode))
                .ThenBy(s => s.SkillLabel)
                .ToList();

            // Enforce strict consistency between valid skill breakdown denominator and overall score.
            var assessedSkillRows = baselineSkills.Where(s => s.Status != "Unassessed" && s.TotalCount > 0).ToList();
            int validCorrectCount;
            int validTotalQuestions;
            double validOverallScorePercent;
            if (audioEvidence is not null)
            {
                validCorrectCount = assessedSkillRows.Sum(s => s.CorrectCount);
                validTotalQuestions = assessedSkillRows.Sum(s => s.TotalCount);
                validOverallScorePercent = validTotalQuestions > 0
                    ? Math.Round(validCorrectCount * 100d / validTotalQuestions, 1)
                    : 0d;
            }
            else if (assessedSkillRows.Count > 0 && assessedSkillRows.Sum(s => s.TotalCount) != chosenPlacementResult.TotalQuestions)
            {
                validCorrectCount = assessedSkillRows.Sum(s => s.CorrectCount);
                validTotalQuestions = assessedSkillRows.Sum(s => s.TotalCount);
                validOverallScorePercent = validTotalQuestions > 0
                    ? Math.Round(validCorrectCount * 100d / validTotalQuestions, 1)
                    : 0d;
            }
            else
            {
                validCorrectCount = chosenPlacementResult.CorrectCount;
                validTotalQuestions = chosenPlacementResult.TotalQuestions;
                validOverallScorePercent = validTotalQuestions > 0
                    ? Math.Round(chosenPlacementResult.TotalScore, 1)
                    : 0d;
            }
            var excludedInvalidQuestionCount = Math.Max(0, chosenPlacementResult.TotalQuestions - validTotalQuestions);

            // Derive level achieved honestly from valid tested level breakdowns instead of trusting legacy fallback lower-bounds.
            var validLevelBreakdowns = (audioEvidence is not null
                ? audioEvidence
                    .Where(sec =>
                    {
                        var sk = JlptSkillAssessmentPolicy.Classify(
                            string.IsNullOrWhiteSpace(sec.LanguageSkillName) ? sec.SectionTitle : sec.LanguageSkillName);
                        return (sk != JlptStudySkill.Listening || sec.HasAudioEvidence == true) && sec.TotalCount > 0;
                    })
                    .Select(sec => new
                    {
                        Section = sec,
                        LevelCode = ExtractPlacementLevelCode(sec.JlptLevelName, sec.SectionTitle, chosenPlacementResult.LevelBreakdowns),
                    })
                    .Where(x => !string.IsNullOrWhiteSpace(x.LevelCode))
                    .GroupBy(x => x.LevelCode!, StringComparer.OrdinalIgnoreCase)
                    .Select(g =>
                    {
                        var t = g.Sum(x => x.Section.TotalCount);
                        var c = g.Sum(x => x.Section.CorrectCount);
                        return new
                        {
                            LevelCode = g.Key.ToUpperInvariant(),
                            CorrectCount = c,
                            TotalCount = t,
                            ScorePercent = t > 0 ? Math.Round(c * 100d / t, 2) : 0d,
                            MeetsMinimumSkillThresholds = chosenPlacementResult.LevelBreakdowns
                                .FirstOrDefault(level => string.Equals(level.JlptLevelName, g.Key, StringComparison.OrdinalIgnoreCase))?
                                .MeetsMinimumSkillThresholds,
                        };
                    })
                : chosenPlacementResult.LevelBreakdowns
                    .Where(b => b.TotalCount > 0 && JlptCurriculum.Rank(b.JlptLevelName) > 0)
                    .Select(b => new
                    {
                        LevelCode = b.JlptLevelName.Trim().ToUpperInvariant(),
                        b.CorrectCount,
                        b.TotalCount,
                        b.ScorePercent,
                        b.MeetsMinimumSkillThresholds,
                    }))
                .OrderBy(x => JlptCurriculum.Rank(x.LevelCode))
                .ToList();

            var testedLevelCodes = validLevelBreakdowns
                .Select(b => b.LevelCode)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (testedLevelCodes.Count == 0 && !string.IsNullOrWhiteSpace(chosenPlacementResult.ScreeningLevelName))
                testedLevelCodes.Add(chosenPlacementResult.ScreeningLevelName.Trim().ToUpperInvariant());
            var testedLevelScope = testedLevelCodes.Count > 0 ? string.Join("–", testedLevelCodes) : null;

            var assessedSkillCount = baselineSkills.Count(s => s.Status != "Unassessed");
            var sufficientSkillCount = baselineSkills.Count(s => s.Status == "Assessed");
            string? assessedJlptLevel;
            string assessedLevelStatus;
            if (validTotalQuestions == 0 || assessedSkillCount == 0 || (baselineSkills.Count >= 2 && sufficientSkillCount == 0))
            {
                assessedJlptLevel = null;
                assessedLevelStatus = "InsufficientData";
            }
            else
            {
                var passedTestedLevels = validLevelBreakdowns
                    .Where(b => b.MeetsMinimumSkillThresholds == true)
                    .OrderBy(b => JlptCurriculum.Rank(b.LevelCode))
                    .ToList();
                if (passedTestedLevels.Count > 0)
                {
                    assessedJlptLevel = passedTestedLevels[^1].LevelCode;
                    assessedLevelStatus = "Assessed";
                }
                else
                {
                    assessedJlptLevel = null;
                    assessedLevelStatus = "BelowTestedLevel";
                }
            }

            baselinePlacement = new BaselinePlacementSummaryResponse(
                chosenPlacementAttempt.Id,
                targetLevelCode,
                assessedJlptLevel,
                string.IsNullOrWhiteSpace(chosenPlacementResult.RecommendedTargetJlptLevelName) ? null : chosenPlacementResult.RecommendedTargetJlptLevelName,
                validOverallScorePercent,
                validCorrectCount,
                validTotalQuestions,
                BusinessDateHelper.EnsureUtc(chosenPlacementAttempt.SubmittedAt ?? chosenPlacementAttempt.StartedAt),
                baselineCompatibility.Status,
                baselineCompatibility.Reason,
                baselineSkills,
                baselineStrengths.Distinct().ToList(),
                baselineFocusAreas.Distinct().ToList(),
                assessedLevelStatus,
                testedLevelScope,
                assessedSkillCount,
                baselineSkills.Count,
                excludedInvalidQuestionCount);
        }

        // 4. Separate Pre-Course vs Post-Start Independent Practice / Mock Tests / AI Speaking-Writing.
        var nonPlacementMockSections = await uow.MockTestSectionResults.Query().AsNoTracking()
            .Where(r => !r.IsDeleted
                && r.TotalCount > 0
                && !r.MockTestAttempt.IsDeleted
                && r.MockTestAttempt.UserId == learnerId
                && r.MockTestAttempt.IsCompleted
                && r.MockTestAttempt.AttemptKind == AttemptKind.MockTest
                && !r.MockTestAttempt.IsPlacementAssessment)
            .Select(r => new
            {
                r.MockTestAttemptId,
                CertificateLevelId = (int?)r.MockTestSection.MockTest.CertificateLevelId,
                ExamKind = r.MockTestSection.MockTest.ExamKind,
                AttemptTotalScore = r.MockTestAttempt.TotalScore,
                SkillId = (int?)r.MockTestSection.LanguageSkillId,
                SkillCode = r.MockTestSection.LanguageSkill.Code,
                SkillName = r.MockTestSection.LanguageSkill.Name,
                SectionTitle = r.MockTestSection.Title,
                r.CorrectCount,
                r.TotalCount,
                r.ScorePercent,
                At = r.MockTestAttempt.SubmittedAt ?? r.MockTestAttempt.StartedAt
            })
            .ToListAsync(cancellationToken);

        var nonHomeworkPracticeAttempts = await uow.PracticeExerciseAttempts.Query().AsNoTracking()
            .Where(a => !a.IsDeleted
                && a.UserId == learnerId
                && a.HomeworkAssignmentId == null
                && a.IsCompleted
                && a.ScorePercent.HasValue)
            .Select(a => new
            {
                SkillId = (int?)a.PracticeExercise.LanguageSkillId,
                SkillCode = a.PracticeExercise.LanguageSkill.Code,
                SkillName = a.PracticeExercise.LanguageSkill.Name,
                Score = a.ScorePercent!.Value,
                At = a.SubmittedAt ?? a.StartedAt
            })
            .ToListAsync(cancellationToken);

        var practiceAiGrades = await uow.GradingResults.Query().AsNoTracking()
            .Where(g => !g.IsDeleted
                && g.PracticeSubmission != null
                && !g.PracticeSubmission.IsDeleted
                && g.PracticeSubmission.UserId == learnerId
                && g.PracticeSubmission.Type == SubmissionType.Writing
                && g.OverallScore.HasValue)
            .Select(g => new
            {
                OverallScore = g.OverallScore!.Value,
                At = g.GradedAt
            })
            .ToListAsync(cancellationToken);

        var preCourseBuckets = new Dictionary<string, List<SkillSample>>(StringComparer.OrdinalIgnoreCase);
        var parallelSelfStudyBuckets = new Dictionary<string, List<SkillSample>>(StringComparer.OrdinalIgnoreCase);
        var legacySamples = new Dictionary<string, List<SkillSample>>(StringComparer.OrdinalIgnoreCase);

        void AddBucketSample(
            Dictionary<string, List<SkillSample>> target,
            string key,
            string? fallbackName,
            double score,
            DateTime atUtc,
            string source)
        {
            if (!skillDescriptors.ContainsKey(key))
                skillDescriptors[key] = new SkillDescriptor(key, SkillLabelVi(key, fallbackName));
            if (!target.TryGetValue(key, out var list))
                target[key] = list = [];
            list.Add(new SkillSample(score, atUtc, source));

            if (!legacySamples.TryGetValue(key, out var leg))
                legacySamples[key] = leg = [];
            leg.Add(new SkillSample(score, atUtc, source));
        }

        foreach (var m in nonPlacementMockSections)
        {
            var atUtc = BusinessDateHelper.EnsureUtc(m.At);
            var key = NormalizeSkillKey(m.SkillId, m.SkillCode, m.SkillName ?? m.SectionTitle);
            if (!hasClassStarted || atUtc < baselineCutoffUtc)
                AddBucketSample(preCourseBuckets, key, m.SkillName ?? m.SectionTitle, m.ScorePercent, atUtc, "MockTest");
            else
                AddBucketSample(parallelSelfStudyBuckets, key, m.SkillName ?? m.SectionTitle, m.ScorePercent, atUtc, "MockTest");
        }

        foreach (var p in nonHomeworkPracticeAttempts)
        {
            var atUtc = BusinessDateHelper.EnsureUtc(p.At);
            var key = NormalizeSkillKey(p.SkillId, p.SkillCode, p.SkillName);
            if (!hasClassStarted || atUtc < baselineCutoffUtc)
                AddBucketSample(preCourseBuckets, key, p.SkillName, p.Score, atUtc, "PracticeExercise");
            else
                AddBucketSample(parallelSelfStudyBuckets, key, p.SkillName, p.Score, atUtc, "PracticeExercise");
        }

        foreach (var g in practiceAiGrades)
        {
            var atUtc = BusinessDateHelper.EnsureUtc(g.At);
            var key = "writing";
            var clamped = Math.Clamp(g.OverallScore, 0, 100);
            if (!hasClassStarted || atUtc < baselineCutoffUtc)
                AddBucketSample(preCourseBuckets, key, SkillLabelVi(key), clamped, atUtc, "AiPracticeGrading");
            else
                AddBucketSample(parallelSelfStudyBuckets, key, SkillLabelVi(key), clamped, atUtc, "AiPracticeGrading");
        }

        var preCoursePracticeSkills = preCourseBuckets
            .Select(kv => new PreCoursePracticeSkillResponse(
                kv.Key,
                SkillLabelVi(kv.Key, skillDescriptors.GetValueOrDefault(kv.Key)?.Label),
                Math.Round(kv.Value.Average(s => s.Score), 1),
                kv.Value.Count,
                kv.Value.Max(s => s.At),
                string.Join(",", kv.Value.Select(s => s.Source).Distinct().OrderBy(x => x))))
            .OrderByDescending(x => x.SampleCount)
            .ThenBy(x => x.SkillLabel)
            .ToList();

        var parallelSelfStudySkills = hasClassStarted
            ? parallelSelfStudyBuckets
                .Select(kv => new ParallelSelfStudySkillResponse(
                    kv.Key,
                    SkillLabelVi(kv.Key, skillDescriptors.GetValueOrDefault(kv.Key)?.Label),
                    Math.Round(kv.Value.Average(s => s.Score), 1),
                    kv.Value.Count,
                    kv.Value.Max(s => s.At),
                    string.Join(",", kv.Value.Select(s => s.Source).Distinct().OrderBy(x => x))))
                .OrderByDescending(x => x.SampleCount)
                .ThenBy(x => x.SkillLabel)
                .ToList()
            : [];

        // 5. B — Strictly Cohort-Scoped In-Class Competency & Assessments.
        var courseHw = (learnerEnrollment?.Homework ?? []).ToList();
        var cohortAssignmentsQuery = uow.HomeworkAssignments.Query().AsNoTracking()
            .Where(h => !h.IsDeleted && h.LearnerId == learnerId);
        cohortAssignmentsQuery = cohortId.HasValue
            ? cohortAssignmentsQuery.Where(h => h.CohortId == cohortId.Value && (h.StudyCourseId == enrollmentId || h.StudyCourseId == null))
            : cohortAssignmentsQuery.Where(h => !h.CohortId.HasValue && (h.StudyCourseId == enrollmentId || h.StudyCourseId == null));

        var hwRows = await cohortAssignmentsQuery
            .Include(h => h.Submission).ThenInclude(s => s!.GradingResult)
            .AsSplitQuery()
            .OrderByDescending(h => h.PublishedFeedbackAtUtc ?? h.CreatedDate)
            .ToListAsync(cancellationToken);

        var assignedCount = courseHw.Count + hwRows.Count;
        var submittedCount = courseHw.Count(h => h.SubmittedAt.HasValue)
            + hwRows.Count(h => h.Submission != null && !h.Submission.IsDeleted);
        var onTimeCount = courseHw.Count(h => h.SubmittedAt.HasValue && h.SubmittedAt.Value <= h.DueAt)
            + hwRows.Count(h => h.Submission != null && !h.Submission.IsDeleted
                && (!h.DueAt.HasValue || h.Submission.SubmittedAt <= h.DueAt.Value));
        var passedCount = courseHw.Count(h => h.Passed == true) + hwRows.Count(h => h.Passed == true);

        var activityDates = courseHw
            .SelectMany(h => new DateTime?[] { h.SubmittedAt, h.ReviewedAt })
            .Concat(hwRows.SelectMany(h => new DateTime?[]
            {
                h.Submission != null && !h.Submission.IsDeleted ? h.Submission.SubmittedAt : null,
                h.PublishedFeedbackAtUtc
            }))
            .Where(d => d.HasValue)
            .Select(d => BusinessDateHelper.EnsureUtc(d!.Value))
            .ToList();
        DateTime? latestHomeworkAt = activityDates.Count > 0 ? activityDates.Max() : null;
        double? onTimePercent = assignedCount > 0 ? Math.Round(onTimeCount * 100d / assignedCount, 2) : null;

        var hwStats = new LearnerCohortHomeworkStatsResponse(
            assignedCount, submittedCount, onTimeCount, passedCount, onTimePercent, latestHomeworkAt);

        // In-class attendance rate (marked sessions only; null if 0 sessions recorded).
        var sessionLatestByNum = (learnerEnrollment?.Sessions ?? [])
            .Where(s => s.Status is "Present" or "Absent" or "ExcusedAbsent")
            .GroupBy(s => s.Number)
            .Select(g => g.OrderByDescending(x => x.Attempt).First())
            .ToList();
        var attendanceMarkedCount = sessionLatestByNum.Count;
        var attendancePresentCount = sessionLatestByNum.Count(s => s.Status == "Present");
        double? attendanceRatePercent = attendanceMarkedCount > 0
            ? Math.Round(attendancePresentCount * 100d / attendanceMarkedCount, 1)
            : null;

        var inClassAssessments = new List<InClassAssessmentEventResponse>();
        var homeworkTimeline = new List<HomeworkScorePointResponse>();

        if (hasClassStarted)
        {
            foreach (var h in hwRows)
            {
                var sub = h.Submission != null && !h.Submission.IsDeleted ? h.Submission : null;
                var isPublished = h.PublishedFeedbackAtUtc.HasValue;
                // Only grades the Mentor has published count; AI drafts and unpublished scores are never shown or averaged.
                double? publishedScore = isPublished && h.MentorScore.HasValue
                    ? Math.Round(Math.Clamp(h.MentorScore.Value, 0d, 100d), 1)
                    : null;
                DateTime? dueUtc = h.DueAt.HasValue ? BusinessDateHelper.EnsureUtc(h.DueAt.Value) : null;
                DateTime? publishedUtc = isPublished ? BusinessDateHelper.EnsureUtc(h.PublishedFeedbackAtUtc!.Value) : null;
                var status = isPublished
                    ? "Graded"
                    : sub is not null
                        ? "Submitted"
                        : dueUtc.HasValue && dueUtc.Value <= nowUtc ? "Overdue" : "NotSubmitted";
                var mentorNote = isPublished
                    ? TryExtractMentorFeedbackText(h.MentorFeedback, sub?.GradingResult is { IsDeleted: false } grade ? grade.FeedbackJson : null)
                    : null;

                inClassAssessments.Add(new InClassAssessmentEventResponse(
                    h.Id,
                    h.Title,
                    h.AssignmentScope == "CohortIndividual" ? "Bài giao riêng" : "Bài tập lớp",
                    dueUtc,
                    sub is not null ? BusinessDateHelper.EnsureUtc(sub.SubmittedAt) : null,
                    publishedUtc,
                    publishedScore,
                    isPublished ? h.Passed : null,
                    [],
                    mentorNote,
                    status,
                    publishedScore.HasValue ? Math.Round(publishedScore.Value / 10d, 2) : null));

                if (publishedScore.HasValue && publishedUtc.HasValue)
                    homeworkTimeline.Add(new HomeworkScorePointResponse(h.Id, h.Title, Math.Round(publishedScore.Value / 10d, 2), publishedUtc.Value));
            }

            foreach (var ch in courseHw)
            {
                var dueUtc = BusinessDateHelper.EnsureUtc(ch.DueAt);
                var status = ch.ReviewedAt.HasValue ? "Graded"
                    : ch.SubmittedAt.HasValue ? "Submitted"
                    : dueUtc <= nowUtc ? "Overdue" : "NotSubmitted";
                inClassAssessments.Add(new InClassAssessmentEventResponse(
                    -ch.Id,
                    ch.Title,
                    "Bài tập khóa học",
                    dueUtc,
                    ch.SubmittedAt.HasValue ? BusinessDateHelper.EnsureUtc(ch.SubmittedAt.Value) : null,
                    ch.ReviewedAt.HasValue ? BusinessDateHelper.EnsureUtc(ch.ReviewedAt.Value) : null,
                    null,
                    ch.ReviewedAt.HasValue ? ch.Passed : null,
                    [],
                    ch.ReviewedAt.HasValue && !string.IsNullOrWhiteSpace(ch.Feedback) ? ch.Feedback.Trim() : null,
                    status,
                    null));
            }
        }

        var gradedScores = inClassAssessments.Where(a => a.ScorePercent.HasValue).Select(a => a.ScorePercent!.Value).ToList();
        var gradedHomeworkCount = gradedScores.Count;
        double? averageGradedHomeworkScorePercent = gradedHomeworkCount > 0 ? Math.Round(gradedScores.Average(), 1) : null;
        double? averageHomeworkScore10 = gradedHomeworkCount > 0 ? Math.Round(gradedScores.Average() / 10d, 2) : null;

        // In-class quizzes: own statistics (0–100%), never mixed into homework or the end-of-course comparison.
        InClassQuizSummaryResponse? quizSummary = null;
        if (cohortId.HasValue)
        {
            var quizAssignments = await uow.ClassQuizAssignments.Query().AsNoTracking()
                .Include(a => a.Quiz)
                .Where(a => a.LearnerId == learnerId && a.Quiz.CohortId == cohortId.Value
                    && !a.Quiz.IsDeleted && a.Quiz.Status == "Published")
                .ToListAsync(cancellationToken);
            var pendingAttempts = quizAssignments.Where(a => a.AttemptId.HasValue && a.CompletedAtUtc == null)
                .Select(a => a.AttemptId!.Value).ToList();
            if (pendingAttempts.Count > 0 && assessmentEngine is not null)
            {
                await assessmentEngine.FinalizeExpiredClassQuizAttemptsAsync(pendingAttempts, cancellationToken);
                quizAssignments = await uow.ClassQuizAssignments.Query().AsNoTracking()
                    .Include(a => a.Quiz)
                    .Where(a => quizAssignments.Select(x => x.Id).Contains(a.Id))
                    .ToListAsync(cancellationToken);
            }
            var quizAttemptIds = quizAssignments.Where(a => a.AttemptId.HasValue).Select(a => a.AttemptId!.Value).ToList();
            var quizAttempts = quizAttemptIds.Count == 0
                ? []
                : await uow.MockTestAttempts.Query().AsNoTracking()
                    .Where(a => quizAttemptIds.Contains(a.Id) && a.IsCompleted && !a.IsDeleted)
                    .ToDictionaryAsync(a => a.Id, cancellationToken);
            var results = new List<InClassQuizResultResponse>();
            foreach (var a in quizAssignments.Where(a => a.CompletedAtUtc.HasValue && a.AttemptId.HasValue))
            {
                if (!quizAttempts.TryGetValue(a.AttemptId!.Value, out var att)
                    || !PracticeTestService.TryDeserializeSnapshot(att.QuestionSnapshotJson, out var snap)) continue;
                var skills = CourseCompetencyPolicy.ScopedSkills(snap, null)
                    .OrderBy(kv => SkillSortOrder(kv.Key))
                    .Select(kv => new QuizSkillPointResponse(kv.Key, kv.Value.Correct, kv.Value.Total, CourseCompetencyPolicy.Percent(kv.Value.Correct, kv.Value.Total)))
                    .ToList();
                var qc = skills.Sum(s => s.CorrectCount);
                var qt = skills.Sum(s => s.TotalCount);
                if (qt == 0) continue;
                results.Add(new InClassQuizResultResponse(
                    a.QuizId, a.Id, a.Quiz.Title, BusinessDateHelper.EnsureUtc(a.CompletedAtUtc!.Value),
                    CourseCompetencyPolicy.Percent(qc, qt), qc, qt, a.Quiz.StructureKey, skills));
            }
            results = results.OrderBy(r => r.CompletedAtUtc).ThenBy(r => r.QuizId).ToList();

            // Progress is only measured inside one group of comparable quizzes (same level = same class, same structure).
            var comparableKey = results.Count > 0 ? results[^1].StructureKey : null;
            var group = results.Where(r => r.StructureKey == comparableKey).ToList();
            var changes = new List<QuizSkillChangeResponse>();
            foreach (var code in group.SelectMany(r => r.Skills).Select(s => s.SkillCode).Distinct().OrderBy(SkillSortOrder))
            {
                var withSkill = group.Where(r => r.Skills.Any(s => s.SkillCode == code)).ToList();
                var first = withSkill[0];
                var last = withSkill[^1];
                var fs = first.Skills.First(s => s.SkillCode == code).ScorePercent;
                var ls = last.Skills.First(s => s.SkillCode == code).ScorePercent;
                changes.Add(new QuizSkillChangeResponse(code, fs, ls,
                    withSkill.Count >= 2 ? Math.Round(ls - fs, 1) : null, first.QuizId, last.QuizId));
            }
            quizSummary = new InClassQuizSummaryResponse(
                quizAssignments.Count,
                results.Count,
                // Average of each quiz's exact correct ratio (not of already-rounded percentages).
                results.Count > 0 ? Math.Round(results.Average(r => r.CorrectCount * 100d / r.TotalCount), 1, MidpointRounding.AwayFromZero) : null,
                results,
                changes,
                group.Count >= 2,
                comparableKey);
        }

        var inClassHasData = hasClassStarted && (assignedCount > 0 || attendanceMarkedCount > 0 || completedSessionsCount > 0
            || (quizSummary?.AssignedCount ?? 0) > 0);
        var inClassCompetency = new InClassCompetencyResponse(
            hasClassStarted,
            inClassHasData,
            hwStats,
            [],
            inClassAssessments,
            attendancePresentCount,
            attendanceMarkedCount,
            attendanceRatePercent,
            completedSessionsCount,
            totalScheduledSessionsCount,
            gradedHomeworkCount,
            averageGradedHomeworkScorePercent,
            0,
            [],
            [],
            [],
            averageHomeworkScore10,
            homeworkTimeline.OrderBy(p => p.GradedAtUtc).ThenBy(p => p.AssignmentId).ToList(),
            quizSummary);

        // 6. C — End-of-course assessment (official milestone) and pre/post comparison on one shared scale.
        CourseFinalAssessmentSummaryResponse? finalSummary = null;
        CourseCompetencyPolicy.FinalAttemptState? finalState = null;
        if (cohort is not null && learnerEnrollment is not null)
        {
            var forEnrollment = CourseCompetencyPolicy.FinalAttemptsFor(courseAssessmentAttempts, cohort.Id, enrollmentId);
            finalState = CourseCompetencyPolicy.ResolveFinalState(
                string.Equals(cohort.Status, "Completed", StringComparison.OrdinalIgnoreCase),
                CourseCompetencyPolicy.IsEligibleEnrollment(learnerEnrollment),
                forEnrollment,
                nowUtc);

            var finalSkills = new List<FinalSkillResultResponse>();
            double? finalOverall = null;
            int? finalCorrect = null;
            int? finalTotal = null;
            if (finalState.OfficialSnapshot is { } officialSnapshot)
            {
                foreach (var kv in CourseCompetencyPolicy.ScopedSkills(officialSnapshot, null)
                    .OrderBy(kv => SkillSortOrder(kv.Key)))
                {
                    finalSkills.Add(new FinalSkillResultResponse(
                        kv.Key, SkillLabelVi(kv.Key), CourseCompetencyPolicy.Percent(kv.Value.Correct, kv.Value.Total),
                        kv.Value.Correct, kv.Value.Total));
                }
                finalCorrect = finalSkills.Sum(s => s.CorrectCount);
                finalTotal = finalSkills.Sum(s => s.TotalCount);
                finalOverall = finalTotal > 0 ? CourseCompetencyPolicy.Percent(finalCorrect.Value, finalTotal.Value) : null;
            }

            finalSummary = new CourseFinalAssessmentSummaryResponse(
                finalState.Availability,
                targetLevelCode,
                CourseCompetencyPolicy.FinalAttemptLimit,
                finalState.AttemptsUsed,
                finalState.Active?.Id,
                finalState.PendingSubmission?.Id,
                finalState.Official?.Id,
                finalState.Official?.SubmittedAt is { } finalAt ? BusinessDateHelper.EnsureUtc(finalAt) : null,
                finalOverall,
                finalCorrect,
                finalTotal,
                finalOverall.HasValue ? finalOverall.Value >= CourseCompetencyPolicy.FinalPassThresholdPercent : null,
                CourseCompetencyPolicy.FinalPassThresholdPercent,
                finalSkills);
        }

        CompetencyComparisonResponse NotComparable(string code, string reason) => new(
            false, reason, targetLevelCode, null,
            baselinePlacement?.AssessedAtUtc, finalSummary?.CompletedAtUtc,
            baselinePlacement?.OverallScorePercent, finalSummary?.OverallScorePercent, null,
            [], [], [], ReasonCode: code);

        CompetencyComparisonResponse comparison;
        if (cohort is null || finalState is null)
        {
            comparison = NotComparable("NO_CLASS_SCOPE", "Mức tiến bộ chỉ được so sánh trong phạm vi một lớp học.");
        }
        else if (baselinePlacement is null || chosenPlacementAttempt is null)
        {
            comparison = NotComparable("NO_BASELINE", "Chưa có kết quả đánh giá đầu vào trước khi lớp bắt đầu.");
        }
        else if (finalState.Official is null || finalState.OfficialSnapshot is null)
        {
            comparison = finalState.Availability == CourseFinalAvailability.NotOpen
                ? NotComparable("CLASS_NOT_COMPLETED", "Bài đánh giá cuối khóa mở sau khi lớp học hoàn thành.")
                : NotComparable("FINAL_NOT_COMPLETED", "Chưa có kết quả đánh giá cuối khóa.");
        }
        else if (!PracticeTestService.TryDeserializeSnapshot(chosenPlacementAttempt.QuestionSnapshotJson, out var baselineSnapshot)
            || baselineSnapshot.Questions.Count == 0)
        {
            comparison = NotComparable("BASELINE_DETAIL_UNAVAILABLE", "Kết quả đầu vào không có dữ liệu chi tiết theo câu hỏi để so sánh.");
        }
        else
        {
            // Compare only the JLPT levels both assessments tested (e.g. the N5 part of an N5–N4 baseline vs an N5 final).
            var sharedLevels = CourseCompetencyPolicy.TestedLevels(baselineSnapshot);
            sharedLevels.IntersectWith(CourseCompetencyPolicy.TestedLevels(finalState.OfficialSnapshot));
            var baseScoped = CourseCompetencyPolicy.ScopedSkills(baselineSnapshot, sharedLevels);
            var finalScoped = CourseCompetencyPolicy.ScopedSkills(finalState.OfficialSnapshot, sharedLevels);
            var minimum = PlacementAssessmentModePolicy.MinimumQuestionsPerSkillAndLevel;

            var rows = new List<SkillComparisonItemResponse>();
            var gaps = new List<SkillComparisonGapResponse>();
            foreach (var skill in Enum.GetValues<JlptStudySkill>())
            {
                var code = skill.ToString().ToLowerInvariant();
                var hasBase = baseScoped.TryGetValue(code, out var b) && b.Total >= minimum;
                var hasFinal = finalScoped.TryGetValue(code, out var f) && f.Total >= minimum;
                if (hasBase && hasFinal)
                {
                    var bp = CourseCompetencyPolicy.Percent(b.Correct, b.Total);
                    var fp = CourseCompetencyPolicy.Percent(f.Correct, f.Total);
                    var delta = Math.Round(fp - bp, 1);
                    var st = delta >= CourseCompetencyPolicy.MeaningfulDeltaPoints ? "Improved"
                        : delta <= -CourseCompetencyPolicy.MeaningfulDeltaPoints ? "Declined" : "Stable";
                    rows.Add(new SkillComparisonItemResponse(code, SkillLabelVi(code), bp, fp, delta, st, b.Correct, b.Total, f.Correct, f.Total));
                }
                else if (baseScoped.ContainsKey(code) || finalScoped.ContainsKey(code))
                {
                    gaps.Add(new SkillComparisonGapResponse(
                        code,
                        SkillLabelVi(code),
                        baseScoped.TryGetValue(code, out var bb) && bb.Total > 0 ? CourseCompetencyPolicy.Percent(bb.Correct, bb.Total) : null,
                        finalScoped.TryGetValue(code, out var ff) && ff.Total > 0 ? CourseCompetencyPolicy.Percent(ff.Correct, ff.Total) : null,
                        !hasBase && !hasFinal ? "NOT_ENOUGH_BOTH" : !hasBase ? "NOT_ENOUGH_BASELINE" : "NOT_ENOUGH_FINAL"));
                }
            }

            if (sharedLevels.Count == 0 || rows.Count == 0)
            {
                comparison = NotComparable("SCOPE_MISMATCH", "Bài đánh giá đầu vào và cuối khóa chưa có phạm vi kỹ năng tương đương để so sánh.");
            }
            else
            {
                var bc = rows.Sum(r => r.BaselineCorrectCount);
                var bt = rows.Sum(r => r.BaselineTotalCount);
                var fc = rows.Sum(r => r.CurrentCorrectCount);
                var ft = rows.Sum(r => r.CurrentTotalCount);
                var baseOverall = CourseCompetencyPolicy.Percent(bc, bt);
                var finalOverallScoped = CourseCompetencyPolicy.Percent(fc, ft);
                var top = rows.Where(r => r.DeltaPercent > 0).OrderByDescending(r => r.DeltaPercent).ThenBy(r => SkillSortOrder(r.SkillCode)).FirstOrDefault();
                var lowest = rows.OrderBy(r => r.CurrentScorePercent).ThenBy(r => SkillSortOrder(r.SkillCode)).First();
                var focus = rows
                    .Where(r => r.CurrentScorePercent < CourseCompetencyPolicy.FinalPassThresholdPercent || r.Status == "Declined")
                    .OrderBy(r => r.CurrentScorePercent)
                    .ToList();
                var scope = string.Join("–", sharedLevels.OrderBy(JlptCurriculum.Rank));

                comparison = new CompetencyComparisonResponse(
                    true,
                    null,
                    targetLevelCode,
                    $"JLPT {scope}",
                    baselinePlacement.AssessedAtUtc,
                    finalSummary!.CompletedAtUtc,
                    baseOverall,
                    finalOverallScoped,
                    Math.Round(finalOverallScoped - baseOverall, 1),
                    rows,
                    rows.Where(r => r.Status == "Improved").Select(r => r.SkillCode).ToList(),
                    focus.Select(r => r.SkillCode).ToList(),
                    [],
                    gaps,
                    top?.SkillCode,
                    top?.DeltaPercent,
                    focus.FirstOrDefault()?.SkillCode,
                    rows.Where(r => r.CurrentScorePercent >= 80d).Select(r => r.SkillCode).ToList(),
                    [],
                    null,
                    scope,
                    bc,
                    bt,
                    fc,
                    ft,
                    rows.Where(r => r.Status == "Declined").Select(r => r.SkillCode).ToList(),
                    rows.Where(r => r.Status == "Stable").Select(r => r.SkillCode).ToList(),
                    lowest.SkillCode,
                    lowest.CurrentScorePercent);
            }
        }

        // 7. Post-course support data: raw (unrounded) submitted-homework ratio against the class policy threshold.
        var supportThreshold = cohort?.GroupPolicy?.RemediationCompletionThresholdPercent
            ?? (learnerEnrollment is { MinimumHomeworkPercent: > 0 } ? (decimal)learnerEnrollment.MinimumHomeworkPercent : MentorGroupPolicy.DefaultRetakeHomeworkThresholdPercent);
        var supportComparison = CourseRetakePolicy.Comparison;
        var meetsHomework = CourseRetakePolicy.MeetsThreshold(submittedCount, assignedCount, supportThreshold);
        var finalPassed = finalSummary?.Passed;
        var postCourseSupport = new PostCourseSupportResponse(
            assignedCount,
            submittedCount,
            Math.Max(0, assignedCount - submittedCount),
            assignedCount > 0 ? Math.Round(submittedCount * 100d / assignedCount, 1) : null,
            supportThreshold,
            supportComparison,
            meetsHomework,
            finalSummary?.AttemptId is not null,
            finalPassed,
            meetsHomework && finalPassed == false);

        // Legacy compatibility list preserving dynamic skill rows from DB.
        var skillMetrics = skillDescriptors.Values.Select(desc =>
        {
            legacySamples.TryGetValue(desc.Code, out var list);
            if (list is null || list.Count == 0)
                return new LearnerSkillMetricResponse(desc.Label, null, 0, null, null, desc.Label);
            var avg = Math.Round(list.Average(x => x.Score), 2);
            var latestAt = list.Max(x => x.At);
            var source = string.Join(",", list.Select(x => x.Source).Distinct().OrderBy(x => x));
            return new LearnerSkillMetricResponse(desc.Label, avg, list.Count, latestAt, source, desc.Label);
        }).ToList();

        return ApiResponse<MentorLearnerSkillProfileResponse>.Success(new MentorLearnerSkillProfileResponse(
            learner.Id,
            $"{learner.FirstName} {learner.LastName}".Trim(),
            cohortId,
            scopeType,
            enrollmentId,
            baselinePlacement?.AssessedJlptLevel ?? learner.AssessedJlptLevel,
            skillMetrics,
            hwStats,
            cohortContext,
            baselinePlacement,
            preCoursePracticeSkills,
            inClassCompetency,
            comparison,
            parallelSelfStudySkills,
            learner.TargetJlptLevel,
            learner.TargetExamDate,
            finalSummary,
            // Reinforcement-plan data is a Mentor/Admin decision aid; the Learner payload never carries it.
            cohort is not null && !isSelfLearnerActor ? postCourseSupport : null,
            isSelfLearnerActor ? "Learner" : isAdminActor ? "Admin" : "Mentor"));
    }
}
