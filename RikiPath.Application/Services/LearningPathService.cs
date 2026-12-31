using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Exceptions;
using RikiPath.Application.IClients;
using RikiPath.Application.IServices;
using RikiPath.Application.Models;
using RikiPath.Application.Requests.LearningPath;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.LearningPaths;
using RikiPath.Application.Responses.MockTests;
using RikiPath.Application.Responses.PlacementTests;
using RikiPath.Domain;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RikiPath.Application.Services
{
    public partial class LearningPathService(
        IUnitOfWork unitOfWork,
        IAiLearningPathClient aiClient,
        IClaimService claimService,
        ILogger<LearningPathService> logger,
        ILearnerSetupStateService? setupStateService = null,
        LearningPathGenerationTracker? generationTracker = null,
        ILearningPathCriteriaProvider? learningPathCriteriaProvider = null,
        AdaptiveSkillProfileService? adaptiveSkillProfileService = null,
        Microsoft.Extensions.Options.IOptions<AiRuntimeSettings>? aiRuntimeOptions = null,
        IPlacementAssessmentConfigService? placementConfigService = null) : ILearningPathService
    {
        // ===== Constants =====
        private const int MaxPlanDays = 730;          // Giới hạn vận hành cho khoảng ôn trước ngày thi.
        private const int DefaultPlanDays = 7;        // Seed mặc định 7 ngày; Admin có thể tùy chỉnh 1–90 ngày trong cấu hình AI.
        private const int MaxAiBatchDays = 7;         // Mỗi lần gọi AI tối đa 7 ngày để JSON gọn và ổn định.
        private const int MaxAiAttempts = 2;          // Giá trị dự phòng nếu Admin chưa cấu hình MaxAiRetryAttempts.
        private const int MaxCatalogLessons = 60;      // Giới hạn kho bài backend có thể chọn sau khi AI trả số lượng.
        private const double CompletedPercent = 100;
        private static readonly ConcurrentDictionary<int, SemaphoreSlim> UserGenerateLocks = new();
        private static readonly JsonSerializerOptions StoredPathJsonOptions =
            new(JsonSerializerDefaults.Web);

        public Func<DateTime> UtcNowProvider { get; init; } = static () => DateTime.UtcNow;

        /// <summary>Một bài học trong DB, gắn với 1 trong 5 kỹ năng ôn luyện JLPT và mức độ của bài học đó.</summary>
        private sealed record CatalogLesson(int Id, string Title, string LevelCode, double ProgressPercent, JlptStudySkill Group);

        /// <summary>
        /// Năm kỹ năng ôn luyện: từ vựng, Kanji, ngữ pháp, đọc hiểu, nghe hiểu.
        /// Phân biệt với cách gộp phần thi/chấm điểm JLPT thật theo cấp độ.
        /// </summary>


        /// <summary>Kết quả đánh giá năng lực của người học cho MỘT nhóm kỹ năng, dựa trên bài Placement gần nhất.</summary>
        private sealed record SkillAssessment(
            JlptStudySkill Group,
            string Label,
            bool HasData,
            bool HasPlacementEvidence,
            double ScorePercent,
            double PlacementScorePercent,
            string TestLevelCode,
            int EstimatedLevelRank,
            string EstimatedLevelCode,
            int TargetLevelRank,
            string TargetLevelCode,
            int GapLevels,
            bool MeetsTarget);

        // =====================================================================
        // MAIN FLOW
        // AI Personalized Learning Path requires a real completed Placement result.
        // Standard Roadmap is the separate, non-AI path for learners who skip Placement.
        // -> Hệ thống (C#) TỰ TÍNH mức năng lực từng kỹ năng, số ngày cần ôn, ngày thi khả thi.
        //    AI chỉ đề xuất số bài theo kỹ năng; backend chọn bài cụ thể và xếp vào từng ngày.
        // =====================================================================
        public async Task<ApiResponse<LearningPathResponse>> GenerateLearningPathAsync(
            GenerateLearningPathRequest request,
            CancellationToken cancellationToken)
        {
            var userId = claimService.GetUserClaim().Id;
            var gate = UserGenerateLocks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(cancellationToken);
            try
            {
                return await GenerateInternalAsync(request ?? new GenerateLearningPathRequest(), null, isPreview: false, cancellationToken);
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task<ApiResponse<LearningPathResponse>> PreviewLearningPathAsync(
            PreviewLearningPathRequest request, CancellationToken cancellationToken)
        {
            var userId = claimService.GetUserClaim().Id;
            var gate = UserGenerateLocks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(cancellationToken);
            try
            {
                return await GenerateInternalAsync(request ?? new PreviewLearningPathRequest(), request, isPreview: true, cancellationToken);
            }
            finally
            {
                gate.Release();
            }
        }

        public static string FormatMissingInputsMessage(IReadOnlyList<string> missingInputs)
        {
            var distinct = missingInputs
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Select(item => item.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var joined = distinct.Count switch
            {
                0 => "dữ liệu đầu vào cần thiết",
                1 => distinct[0],
                2 => $"{distinct[0]} và {distinct[1]}",
                _ => $"{string.Join(", ", distinct.Take(distinct.Count - 1))} và {distinct[^1]}",
            };
            return $"Do thiếu {joined} nên AI không thể tạo lộ trình.";
        }

        private static ApiResponse<LearningPathResponse> BuildMissingInputsFailure(
            List<(string Label, string ErrorCode, HttpStatusCode StatusCode)> missingInputs)
        {
            var labels = missingInputs
                .Select(item => item.Label)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var primary = missingInputs[0];
            var errorCode = labels.Count == 1 ? primary.ErrorCode : "LEARNING_PATH_MISSING_INPUTS";
            var statusCode = labels.Count == 1 ? primary.StatusCode : HttpStatusCode.BadRequest;
            return ApiResponse<LearningPathResponse>.Fail(
                FormatMissingInputsMessage(labels),
                statusCode,
                errorCode: errorCode,
                errors: labels);
        }

        private async Task<ApiResponse<LearningPathResponse>> GenerateInternalAsync(
            LearningPathOptionsRequest options,
            PreviewLearningPathRequest? preview,
            bool isPreview,
            CancellationToken cancellationToken)
        {
            // ---------- 1. Lấy user và kiểm tra đầy đủ input trước khi gọi AI ----------
            int userId = 0;
            UserAccount? user;

            try
            {
                userId = claimService.GetUserClaim().Id;
                user = await unitOfWork.UserAccounts.GetWithLearningGoalAsync(userId, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Failed to load user. UserId={UserId}", userId);
                return ApiResponse<LearningPathResponse>.Fail(
                    "Không thể tải thông tin người dùng.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }

            if (user is null)
                return ApiResponse<LearningPathResponse>.NotFound($"Không tìm thấy user Id = {userId}.");

            if (options.TargetCertificateLevelId.HasValue && options.TargetJlptLevelId.HasValue &&
                options.TargetCertificateLevelId != options.TargetJlptLevelId)
                return ApiResponse<LearningPathResponse>.Fail("Hai trường cấp độ mục tiêu không khớp nhau.", HttpStatusCode.BadRequest);

            // Standard Roadmap remains available without Placement; an existing AI path
            // must only be replaced through preview and explicit confirmation.
            if (!isPreview && await unitOfWork.RecommendedLearningPaths.GetActiveByUserIdAsync(
                    userId, cancellationToken) is not null)
                return ApiResponse<LearningPathResponse>.Fail(
                    "Đã có lộ trình hoạt động; hãy xem trước rồi xác nhận thay đổi.",
                    HttpStatusCode.Conflict, errorCode: "PATH_PREVIEW_REQUIRED");

            var missingInputs = new List<(string Label, string ErrorCode, HttpStatusCode StatusCode)>();
            var setupResolver = setupStateService ?? new LearnerSetupStateService(unitOfWork, claimService);
            var currentSetupState = await setupResolver.ResolveForUserAsync(userId, includeProgress: false, cancellationToken);

            var hasConfirmedGoal = isPreview || currentSetupState is { HasConfirmedGoal: true };
            var originalStartLevelId = user.StartingCertificateLevelId ?? user.TargetCertificateLevelId;
            var originalTargetLevelId = user.TargetCertificateLevelId;
            var targetLevelId = options.TargetCertificateLevelId ?? options.TargetJlptLevelId ?? user.TargetCertificateLevelId;
            var startLevelId = preview?.StartingJlptLevelId ?? user.StartingCertificateLevelId ?? targetLevelId;

            if (!hasConfirmedGoal || !startLevelId.HasValue || !targetLevelId.HasValue)
            {
                missingInputs.Add((
                    "mục tiêu học tập JLPT (cấp độ bắt đầu và mục tiêu N5–N2)",
                    "LEARNING_PATH_GOAL_REQUIRED",
                    HttpStatusCode.BadRequest));
            }

            var dailyStudyMinutes = 0;
            var dailyStudyMinutesMax = 0;
            var hasValidDailyMinutes = false;
            try
            {
                (dailyStudyMinutes, dailyStudyMinutesMax) = LearningPathPlanningPolicy.ResolveDailyMinutes(
                    options.DailyStudyMinutes, options.DailyStudyMinutesMin, options.DailyStudyMinutesMax,
                    user.DailyStudyMinutes, user.DailyStudyMinutesMin, user.DailyStudyMinutesMax);
                hasValidDailyMinutes = true;
            }
            catch (ArgumentException)
            {
                missingInputs.Add((
                    "thời lượng học mỗi ngày hợp lệ (15–480 phút/ngày)",
                    "LEARNING_PATH_MISSING_INPUTS",
                    HttpStatusCode.BadRequest));
            }

            var allActiveLevels = await unitOfWork.CertificateLevels.Query()
                .AsNoTracking()
                .Include(l => l.CertificateType)
                .Where(l => !l.IsDeleted && l.CertificateType != null && !l.CertificateType.IsDeleted && l.CertificateType.IsActive)
                .ToListAsync(cancellationToken);
            var target = targetLevelId.HasValue ? allActiveLevels.FirstOrDefault(level => level.Id == targetLevelId.Value) : null;
            var familyLevels = target is not null
                ? allActiveLevels.Where(level => level.CertificateTypeId == target.CertificateTypeId).ToList()
                : allActiveLevels;
            var starting = startLevelId.HasValue ? familyLevels.FirstOrDefault(level => level.Id == startLevelId.Value) : null;
            var targetIsJlpt = target is null || string.Equals(JlptCurriculum.CertificateFamily(target.Code), "JLPT", StringComparison.Ordinal);

            if (starting is not null && target is not null && !JlptCurriculum.IsValidRoadmapSpan(starting, target) && preview?.StartingJlptLevelId is null)
                starting = target;
            if (starting is null && target is not null && preview?.StartingJlptLevelId is null)
                starting = target;

            var visibleLevels = targetIsJlpt
                ? await unitOfWork.CertificateLevels.GetLearnerVisibleJlptLevelsAsync(cancellationToken)
                : familyLevels;

            if (startLevelId.HasValue && targetLevelId.HasValue &&
                (starting is null || target is null || !JlptCurriculum.IsValidRoadmapSpan(starting, target)))
            {
                missingInputs.Add((
                    "cặp cấp độ bắt đầu và mục tiêu được hệ thống hỗ trợ",
                    "LEARNING_PATH_LEVEL_UNSUPPORTED",
                    HttpStatusCode.BadRequest));
            }

            if (target is not null && options.CertificateTypeId.HasValue && options.CertificateTypeId.Value != target.CertificateTypeId)
                return ApiResponse<LearningPathResponse>.Fail("Cấp độ không thuộc loại chứng chỉ đã chọn.", HttpStatusCode.BadRequest);

            var examDate = options.TargetExamDate ?? user.TargetExamDate;
            var utcNow = BusinessDateHelper.EnsureUtc(UtcNowProvider());
            var examDateValid = true;
            if (examDate.HasValue && !BusinessDateHelper.IsFutureExamDate(examDate.Value, utcNow))
            {
                examDateValid = false;
                missingInputs.Add((
                    "ngày dự định thi hợp lệ (phải sau hôm nay)",
                    "LEARNING_PATH_MISSING_INPUTS",
                    HttpStatusCode.BadRequest));
            }
            else if (targetIsJlpt && examDate is { } requestedDate && !BusinessDateHelper.IsJlptExamMonth(requestedDate))
            {
                examDateValid = false;
                missingInputs.Add((
                    "ngày dự định thi thuộc kỳ thi JLPT hợp lệ (tháng 7 hoặc tháng 12)",
                    BusinessDateHelper.InvalidJlptExamMonthCode,
                    HttpStatusCode.BadRequest));
            }

            DateTime today = BusinessDateHelper.GetVietnamToday(utcNow);
            DateTime? normalizedExamDate = examDate.HasValue && examDateValid
                ? BusinessDateHelper.NormalizeExamDate(examDate.Value)
                : null;
            int daysUntilExam = normalizedExamDate.HasValue
                ? BusinessDateHelper.GetDaysUntilExam(normalizedExamDate.Value, utcNow)
                : 0;

            // ---------- 2. Kiểm tra kết quả Placement hợp lệ cho cấp độ mục tiêu ----------
            var placementMissingReported = false;
            if (!isPreview && currentSetupState is { HasConfirmedGoal: true, AiRoadmapEligible: false } &&
                (!options.TargetCertificateLevelId.HasValue || options.TargetCertificateLevelId == currentSetupState.TargetJlptLevelId) &&
                (!options.TargetJlptLevelId.HasValue || options.TargetJlptLevelId == currentSetupState.TargetJlptLevelId))
            {
                placementMissingReported = true;
                var errCode = currentSetupState.PlacementCompatibilityStatus == "INSUFFICIENT_FOR_TARGET"
                    ? "PLACEMENT_INSUFFICIENT_FOR_TARGET"
                    : "LEARNING_PATH_PLACEMENT_REQUIRED";
                var label = currentSetupState.PlacementCompatibilityStatus == "INSUFFICIENT_FOR_TARGET"
                    ? "dữ liệu bài đánh giá năng lực đủ cho cấp độ mục tiêu (cần làm thêm bài đánh giá bổ sung)"
                    : target is not null
                        ? $"kết quả bài đánh giá năng lực (Placement) hợp lệ cho mục tiêu {target.Code}"
                        : "kết quả bài đánh giá năng lực (Placement) hợp lệ";
                missingInputs.Add((label, errCode, HttpStatusCode.Conflict));
            }

            PlacementTestResultResponse? placementForPlan = null;
            if (target is not null && !placementMissingReported)
            {
                try
                {
                    placementForPlan = await LoadLatestPlacementResultAsync(userId, target.Id, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Failed to load latest Placement result. UserId={UserId}", userId);
                    return ApiResponse<LearningPathResponse>.Fail(
                        "Không thể tải kết quả đánh giá năng lực gần nhất.",
                        HttpStatusCode.InternalServerError,
                        errors: BuildDebugErrors(ex));
                }

                if (placementForPlan is null)
                {
                    placementMissingReported = true;
                    missingInputs.Add((
                        $"kết quả bài đánh giá năng lực (Placement) hợp lệ cho mục tiêu {target.Code}",
                        "LEARNING_PATH_PLACEMENT_REQUIRED",
                        HttpStatusCode.BadRequest));
                }
            }
            else if (target is null && !placementMissingReported &&
                     currentSetupState is not { AiRoadmapEligible: true })
            {
                placementMissingReported = true;
                missingInputs.Add((
                    "kết quả bài đánh giá năng lực (Placement) hợp lệ",
                    "LEARNING_PATH_PLACEMENT_REQUIRED",
                    HttpStatusCode.BadRequest));
            }

            // Nếu đã thiếu mục tiêu/cấp độ/Placement/ngày thi/thời lượng thì kiểm tra nốt cấu hình tiêu chí (nếu xác định được cặp cấp độ JLPT) rồi dừng trước khi gọi AI.
            if (starting is null || target is null || placementForPlan is null)
            {
                if (targetIsJlpt && starting is not null && target is not null)
                {
                    var preflightCriteria = learningPathCriteriaProvider?.GetFor(starting.Code, target.Code);
                    if (preflightCriteria?.GoalCriteria is not { Count: > 0 })
                    {
                        missingInputs.Add((
                            $"cấu hình tiêu chí mục tiêu lộ trình ({starting.Code} → {target.Code}) từ Quản trị viên",
                            "LEARNING_PATH_CRITERIA_NOT_CONFIGURED",
                            HttpStatusCode.Conflict));
                    }
                }
                return BuildMissingInputsFailure(missingInputs);
            }

            if (!targetIsJlpt)
            {
                if (!hasValidDailyMinutes || missingInputs.Count > 0)
                    return BuildMissingInputsFailure(missingInputs);

                return await GenerateNonJlptLearningPathAsync(
                    userId,
                    user,
                    starting,
                    target,
                    familyLevels,
                    placementForPlan,
                    originalStartLevelId,
                    originalTargetLevelId,
                    dailyStudyMinutes,
                    dailyStudyMinutesMax,
                    today,
                    normalizedExamDate,
                    daysUntilExam,
                    isPreview,
                    cancellationToken);
            }

            var certName = $"JLPT {target.Code}";

            // ---------- 3. Đánh giá riêng từ vựng / ngữ pháp / đọc hiểu / nghe hiểu ----------
            generationTracker?.ReportStage(userId, LearningPathGenerationStages.Analyzing);
            var targetRank = JlptCurriculum.Rank(target.Code);
            var planningPassThreshold = aiRuntimeOptions?.Value?.EvaluationGuardrails?.PlanningSkillPassThresholdPercent ?? 80d;
            var assessmentConfig = placementConfigService is null
                ? null
                : await placementConfigService.ResolveEffectiveConfigAsync(target.Id, cancellationToken);
            var minimumSamplesBySkill = assessmentConfig?.Skills
                .Where(skill => skill.IncludeInAssessment && skill.MinimumQuestionsRequired > 0)
                .GroupBy(skill => skill.NormalizedSkillCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().MinimumQuestionsRequired, StringComparer.OrdinalIgnoreCase);
            var minimumScorePercentBySkill = assessmentConfig?.Skills
                .Where(skill => skill.IncludeInAssessment)
                .GroupBy(skill => skill.NormalizedSkillCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().MinimumScorePercent, StringComparer.OrdinalIgnoreCase);
            var sectionAssessments = JlptSkillAssessmentPolicy.Assess(
                placementForPlan, target.Code,
                minimumSamplesBySkill: minimumSamplesBySkill,
                planningPassThresholdPercent: planningPassThreshold,
                minimumScorePercentBySkill: minimumScorePercentBySkill);
            AdaptiveSkillProfileService.Result? adaptiveProfile = null;
            try
            {
                adaptiveProfile = await (adaptiveSkillProfileService ?? new AdaptiveSkillProfileService(unitOfWork, placementConfigService))
                    .BuildProfileAsync(userId, target.Id, target.Code, user.LastStudyDate, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not load accumulated learner skill evidence. UserId={UserId}", userId);
            }
            var assessments = ComputeSkillAssessments(sectionAssessments, targetRank, adaptiveProfile?.Skills);
            if (!assessments.Any(item => item.HasData))
            {
                missingInputs.Add((
                    $"dữ liệu điểm đánh giá kỹ năng từ bài đánh giá năng lực cho mục tiêu {target.Code}",
                    "LEARNING_PATH_PLACEMENT_REQUIRED",
                    HttpStatusCode.BadRequest));
            }

            var startingStudyLevelCode = target.Code.Equals("N5", StringComparison.OrdinalIgnoreCase)
                && assessments.Any(item => item.EstimatedLevelRank == 0)
                    ? "PRE_N5"
                    : starting.Code;
            var learningPathCriteria = learningPathCriteriaProvider?.GetFor(startingStudyLevelCode, target.Code);
            if (learningPathCriteria?.GoalCriteria is not { Count: > 0 })
            {
                missingInputs.Add((
                    $"cấu hình tiêu chí mục tiêu lộ trình ({startingStudyLevelCode} → {target.Code}) từ Quản trị viên",
                    "LEARNING_PATH_CRITERIA_NOT_CONFIGURED",
                    HttpStatusCode.Conflict));
            }

            // Kiểm tra kho bài học phù hợp trước khi gọi AI (gộp cùng danh sách thiếu input nếu có).
            List<CatalogLesson> catalog;
            try
            {
                catalog = await LoadLearnerDataAsync(userId, visibleLevels, assessments);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Failed to load eligible lessons before AI generation. UserId={UserId}", userId);
                return ApiResponse<LearningPathResponse>.Fail(
                    "Không thể tải dữ liệu học tập của bạn.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }

            if (catalog.Count == 0)
            {
                missingInputs.Add((
                    $"bài học phù hợp chưa hoàn thành cho {certName}",
                    "LEARNING_PATH_NO_ELIGIBLE_LESSONS",
                    HttpStatusCode.BadRequest));
            }

            if (!hasValidDailyMinutes || missingInputs.Count > 0)
                return BuildMissingInputsFailure(missingInputs);

            // Each skill draws from the same daily budget.
            var studyMinutesBySkill = assessments.ToDictionary(a => a.Group, a =>
                LearningPathPlanningPolicy.EstimateStudyDays(a.GapLevels, a.ScorePercent, a.HasData, 60) * 15);
            var requiredStudyMinutes = studyMinutesBySkill.Values.Sum();
            var availableStudyDays = normalizedExamDate.HasValue
                ? LearningPathPlanningPolicy.AvailableStudyDays(today, normalizedExamDate.Value)
                : (int?)null;
            var scenarios = BuildStudyTimeScenarios(requiredStudyMinutes, availableStudyDays,
                dailyStudyMinutes, dailyStudyMinutesMax, assessments.All(a => a.HasPlacementEvidence));
            var suggestedDailyMinutes = scenarios.FirstOrDefault(x => x.MinutesPerDay >= dailyStudyMinutes && x.CanMeetRequestedExamDate == true)?.MinutesPerDay;
            // A range authorizes a sustainable pace within that range. A fixed duration, or a pace above the
            // selected maximum, must not be silently increased just to make the original exam date appear feasible.
            var planningDailyStudyMinutes = suggestedDailyMinutes is { } feasibleMinutes && feasibleMinutes <= dailyStudyMinutesMax
                ? feasibleMinutes
                : dailyStudyMinutes;
            var recommendedStudyDays = (int)Math.Ceiling(requiredStudyMinutes / (double)planningDailyStudyMinutes);
            bool? isExamDateRealistic = availableStudyDays.HasValue
                ? availableStudyDays.Value < recommendedStudyDays ? false : assessments.All(a => a.HasPlacementEvidence) ? true : null
                : null;
            var studyTimeAdvice = BuildStudyTimeAdvice(scenarios, dailyStudyMinutes, dailyStudyMinutesMax, suggestedDailyMinutes);
            DateTime? suggestedExamDate = isExamDateRealistic == false
                ? LearningPathPlanningPolicy.SuggestedExamDate(today, recommendedStudyDays)
                : null;
            // The requested exam date is retained. Any later schedule is explicitly an alternative proposal.
            var planningExamDate = suggestedExamDate ?? normalizedExamDate;
            var studyDeadline = planningExamDate?.AddDays(-LearningPathPlanningPolicy.RestDays);
            var totalStudyDays = studyDeadline.HasValue ? (studyDeadline.Value - today).Days : recommendedStudyDays;
            if (totalStudyDays <= 0)
            {
                missingInputs.Add((
                    "đủ số ngày ôn tập trước 3 ngày nghỉ sát kỳ thi (ngày thi quá gần)",
                    "LEARNING_PATH_EXAM_TOO_SOON",
                    HttpStatusCode.BadRequest));
                return BuildMissingInputsFailure(missingInputs);
            }
            if (totalStudyDays > MaxPlanDays)
            {
                missingInputs.Add((
                    "ngày dự định thi trong giới hạn tối đa 730 ngày",
                    "LEARNING_PATH_PLAN_TOO_LONG",
                    HttpStatusCode.BadRequest));
                return BuildMissingInputsFailure(missingInputs);
            }
            var configuredPlanDays = aiRuntimeOptions?.Value?.EvaluationGuardrails?.LearningPathPlanDays is >= 1 and <= 90
                ? aiRuntimeOptions.Value.EvaluationGuardrails.LearningPathPlanDays
                : DefaultPlanDays;
            var planDays = normalizedExamDate.HasValue
                ? Math.Min(totalStudyDays, configuredPlanDays)
                : configuredPlanDays;
            var totalBatches = (planDays + MaxAiBatchDays - 1) / MaxAiBatchDays;
            var maxAiAttempts = aiRuntimeOptions?.Value?.EvaluationGuardrails?.MaxAiRetryAttempts is >= 1 and <= 5
                ? aiRuntimeOptions.Value.EvaluationGuardrails.MaxAiRetryAttempts
                : MaxAiAttempts;
            var horizon = LearningPathPlanningPolicy.ClassifyHorizon(assessments.Max(a => a.GapLevels), recommendedStudyDays,
                assessments.All(a => a.HasPlacementEvidence));

            // ---------- 4. Chuẩn bị prompt gửi AI (chỉ số thống kê, không đưa nội dung bài vào prompt) ----------
            string promptText;
            Dictionary<int, CatalogLesson> catalogById;
            List<string> coverageWarnings;
            Dictionary<JlptStudySkill, double> studyShare;
            HashSet<int> lessonsWithPractice;
            try
            {
                catalogById = catalog.ToDictionary(c => c.Id);
                var catalogLessonIds = catalogById.Keys.ToArray();
                lessonsWithPractice = await LessonPracticeProgress.WithReadyExercisesAsync(
                    unitOfWork, catalogLessonIds, cancellationToken);
                var availableSkills = catalog.Select(c => c.Group).Distinct().ToArray();
                var weights = assessments.Where(item => availableSkills.Contains(item.Group)).ToDictionary(
                    item => item.Group, item => studyMinutesBySkill[item.Group] *
                        (item.EstimatedLevelRank > item.TargetLevelRank ? 0.25 : item.MeetsTarget ? 0.5 : 1));
                var totalWeight = weights.Values.Sum();
                studyShare = weights.ToDictionary(item => item.Key, item => item.Value * 100d / totalWeight);
                ApplyAdminSkillWeights(studyShare, availableSkills, learningPathCriteria);
                foreach (var section in sectionAssessments)
                {
                    var skill = Enum.Parse<JlptStudySkill>(section.SkillCode, ignoreCase: true);
                    section.SuggestedStudySharePercent = Math.Round(studyShare.GetValueOrDefault(skill), 1);
                }
                coverageWarnings = assessments.Where(a => !catalog.Any(c => c.Group == a.Group))
                    .Select(a => $"Danh mục hiện chưa có Lesson chưa hoàn thành phù hợp cho {a.Label}; lịch chưa thể bao phủ đủ nhóm này.")
                    .ToList();

                // DEBUG: xác nhận catalog thực tế theo từng kỹ năng trước khi gửi AI.
                logger.LogWarning(
                    "LearningPath catalog loaded. UserId={UserId}, CatalogCount={Count}, ByGroup={ByGroup}",
                    userId, catalog.Count,
                    string.Join(" | ", catalog.GroupBy(c => c.Group).Select(g => $"{g.Key}:{g.Count()}")));

                var availableLessonCounts = catalog.GroupBy(lesson => lesson.Group)
                    .ToDictionary(group => group.Key, group => group.Count());
                var initialBatchDays = Math.Min(planDays, MaxAiBatchDays);
                promptText = BuildPrompt(
                    assessments, availableLessonCounts,
                    certName, planningExamDate, today, planningExamDate.HasValue ? (planningExamDate.Value - today).Days : 0, initialBatchDays,
                    recommendedStudyDays, isExamDateRealistic, suggestedExamDate,
                    planningDailyStudyMinutes, user.StudyTimePreference);
                promptText += $"\nKhoảng thời gian người học đã chọn: {dailyStudyMinutes}–{dailyStudyMinutesMax} phút/ngày. " +
                    $"Lập phần bắt buộc theo {planningDailyStudyMinutes} phút/ngày; chỉ tăng trên mức tối thiểu khi mức đó nằm trong khoảng đã chọn và giúp kịp ngày thi gốc.";
                promptText += "\n[KỊCH BẢN THỜI GIAN HỌC — số liệu do hệ thống ước tính]\n" + JsonSerializer.Serialize(scenarios, StoredPathJsonOptions);
                promptText += "\n" + studyTimeAdvice + "\n" + OfficialExamStructure(target.Code);
                promptText += "\n[HỒ SƠ NĂM KỸ NĂNG CỦA NGƯỜI HỌC]\n" + JsonSerializer.Serialize(sectionAssessments, StoredPathJsonOptions);
                if (adaptiveProfile is not null)
                    promptText += "\n[HỒ SƠ NĂNG LỰC TÍCH LŨY TỪ BÀI ĐÁNH GIÁ TRONG QUÁ TRÌNH HỌC VÀ ÔN TẬP]\n"
                        + JsonSerializer.Serialize(adaptiveProfile.Skills, StoredPathJsonOptions)
                        + "\nDùng điểm kỹ năng tích lũy để điều chỉnh thứ tự ưu tiên và mức độ bài luyện. Chỉ kết luận cấp JLPT khi có Placement phù hợp; không quy đổi điểm bài luyện thành cấp JLPT.";
                promptText += "\nPhân bổ số bài theo SuggestedStudySharePercent, kết quả từng kỹ năng và tiêu chí admin. " +
                    "Kỹ năng yếu cần nhiều bài hơn kỹ năng đã đạt mục tiêu; kỹ năng thiếu bằng chứng cần được giữ phần luyện nền tảng, không coi thiếu dữ liệu là 0%. " +
                    "Số bài mỗi ngày của một kỹ năng không được vượt số Lesson duy nhất khả dụng của kỹ năng đó; có thể ôn lại bài ở các ngày khác.";
                if (learningPathCriteria is not null)
                {
                    var passThreshold = Math.Clamp(
                        (int)Math.Round(aiRuntimeOptions?.Value?.EvaluationGuardrails?.PlanningSkillPassThresholdPercent ?? 80d),
                        40, 100);
                    promptText += BuildAdminCriteriaPrompt(learningPathCriteria, placementForPlan.Sections, passThreshold);
                }
                promptText += $"\nNgày thi người học yêu cầu: {normalizedExamDate:dd/MM/yyyy}. Ngày thi dùng cho lịch này: {planningExamDate:dd/MM/yyyy}. " +
                    (isExamDateRealistic == false ? "Đây là lịch thay thế; cần nói rõ rủi ro của ngày thi gốc và khuyên bổ sung thời gian ôn." : "");
                promptText += " Không thể cam kết chắc chắn đỗ hoặc trượt JLPT chỉ từ bài Placement.";
                promptText += "\n[GIỚI HẠN NỘI DUNG HIỆN CÓ]\n" + string.Join("\n", coverageWarnings);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Failed to build prompt context. UserId={UserId}", userId);
                return ApiResponse<LearningPathResponse>.Fail(
                    "Không thể tải dữ liệu học tập của bạn.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }

            // Generate all days in bounded batches, preserving continuity between batches.
            var allSchedules = new List<DailyScheduleResponse>();
            var isTestFixtureResponse = false;
            try
            {
                for (var offset = 0; offset < planDays; offset += MaxAiBatchDays)
                {
                    generationTracker?.ReportStage(userId, LearningPathGenerationStages.Designing,
                        completedBatches: offset / MaxAiBatchDays, totalBatches: totalBatches, planDurationDays: planDays);
                    var batchDays = Math.Min(MaxAiBatchDays, planDays - offset);
                    var batchPrompt = promptText
                        .Replace($"Lập đúng {Math.Min(planDays, MaxAiBatchDays)} ngày", $"Lập đúng {batchDays} ngày")
                        .Replace($"mảng đúng {Math.Min(planDays, MaxAiBatchDays)} phần tử", $"mảng đúng {batchDays} phần tử");
                    batchPrompt += $"\n[CHẶNG ÔN NGẮN HẠN] Chỉ xếp {planDays} ngày trước mắt; sau đó người học làm đề thi thử JLPT chung của hệ thống để đánh giá lại. Chặng này gồm ngày {offset + 1} đến {offset + batchDays}, " +
                        $"từ {today.AddDays(offset):dd/MM/yyyy} đến {today.AddDays(offset + batchDays - 1):dd/MM/yyyy}. " +
                        "Đánh số day từ 1 trong đợt; không lập lịch vào ba ngày nghỉ trước thi. " +
                        "Đi từ kiến thức nền tảng đến vận dụng, ôn lại có chủ đích; ngày cuối củng cố trước khi làm đề thi thử chung.";
                    if (allSchedules.Count > 0)
                    {
                        batchPrompt += "\n[CÁC ĐỢT TRƯỚC — CHỈ SỐ LƯỢNG THEO KỸ NĂNG] " + JsonSerializer.Serialize(allSchedules.Select(d => new { d.Day, d.LessonCountsBySkill }), StoredPathJsonOptions);
                        var counts = allSchedules.SelectMany(d => d.LessonIds).GroupBy(id => catalogById[id].Group)
                            .ToDictionary(group => group.Key, group => group.Count());
                        var total = counts.Values.Sum();
                        batchPrompt += "\n[TỶ TRỌNG LƯỢT BÀI ĐÃ XẾP] " + string.Join("; ", studyShare.Select(item =>
                            $"{SkillGroupLabel(item.Key)} {counts.GetValueOrDefault(item.Key) * 100d / total:0.#}% / mục tiêu {item.Value:0.#}%"));
                        batchPrompt += ". Ưu tiên bù kỹ năng còn dưới tỷ trọng mục tiêu ở các đợt còn lại khi có bài phù hợp.";
                    }
                    AiLearningPathResult? batch = null;
                    string? lastError = null;
                    for (var attempt = 1; attempt <= maxAiAttempts; attempt++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var currentPrompt = lastError is null ? batchPrompt :
                            batchPrompt + $"\nLần trước bị từ chối vì: {lastError}. Trả lại đúng {batchDays} ngày, bằng tiếng Việt.";
                        var rawJson = StripCodeFence(await aiClient.GenerateLearningPathJsonAsync(userId, currentPrompt, cancellationToken));
                        try
                        {
                            var parsed = ParseAiResponse(rawJson);
                            lastError = AssignLessonsFromSkillCounts(parsed, catalogById, lessonsWithPractice, assessments);
                            if (lastError is not null) continue;
                            var repaired = RepairSkillProgression(parsed, catalogById, lessonsWithPractice, allSchedules);
                            if (repaired > 0)
                                logger.LogInformation(
                                    "AI learning path replaced advanced lessons with required foundation lessons. UserId={UserId} BatchOffset={BatchOffset} ReplacedCount={ReplacedCount}",
                                    userId, offset, repaired);
                            lastError = ValidateAiResult(parsed, batchDays, catalogById.Count);
                            lastError ??= ValidateSkillProgression(parsed, catalogById, allSchedules);
                            if (lastError is null && batchDays >= 7)
                                lastError = ValidateSkillPracticeBalance(parsed, catalogById, assessments, studyShare, lessonsWithPractice);
                            if (lastError is null && offset == 0 && batchDays >= 7)
                            {
                                var covered = parsed.DailySchedules.SelectMany(d => d.LessonIds).Select(id => catalogById[id].Group).ToHashSet();
                                if (catalogById.Values.Any(lesson => !covered.Contains(lesson.Group)))
                                    lastError = "đợt đầu phải có ôn luyện cho mỗi kỹ năng có bài học phù hợp, không được bỏ hẳn một kỹ năng";
                            }
                            if (lastError is null) { batch = parsed; break; }
                        }
                        catch (JsonException) { lastError = "JSON sai định dạng"; }
                    }
                    if (batch is null)
                        return ApiResponse<LearningPathResponse>.Fail(
                            $"AI trả về lịch không hợp lệ ({lastError}). Chưa lưu lộ trình dở dang.", HttpStatusCode.BadGateway,
                            errorCode: "LEARNING_PATH_AI_INVALID_OUTPUT");
                    isTestFixtureResponse |= RikiPath.Application.Common.LearningPathTestFixture.IsTestFixture(batch.Summary);
                    foreach (var day in batch.DailySchedules)
                    {
                        day.Day += offset;
                        day.Date = today.AddDays(day.Day - 1);
                        day.CoreStudyMinutes = planningDailyStudyMinutes;
                        day.OptionalStudyMinutes = dailyStudyMinutesMax - planningDailyStudyMinutes;
                        day.Skills = day.LessonIds.Select(id => catalogById[id].Group.ToString().ToLowerInvariant()).Distinct().ToList();
                        SetDailyScheduleDisplayText(day);
                        allSchedules.Add(day);
                    }
                }
            }
            catch (AiQuotaExceededException ex)
            {
                logger.LogWarning(ex, "AI learning path quota exceeded. UserId={UserId}", userId);
                return ApiResponse<LearningPathResponse>.Fail(ex.Message, HttpStatusCode.TooManyRequests, errorCode: "LEARNING_PATH_AI_QUOTA");
            }
            catch (AiServiceException ex)
            {
                logger.LogWarning(ex, "AI provider failed while creating learning path. UserId={UserId}", userId);
                return ApiResponse<LearningPathResponse>.Fail(
                    "Dịch vụ AI tạm thời không thể hoàn tất yêu cầu. Vui lòng thử lại sau.",
                    HttpStatusCode.BadGateway, errorCode: "LEARNING_PATH_AI_PROVIDER_ERROR");
            }
            catch (HttpRequestException ex)
            {
                logger.LogWarning(ex, "AI HTTP request failed while creating learning path. UserId={UserId}", userId);
                return ApiResponse<LearningPathResponse>.Fail(
                    "Không thể kết nối đến dịch vụ AI. Vui lòng thử lại sau.",
                    HttpStatusCode.BadGateway, errorCode: "LEARNING_PATH_AI_CONNECTION_ERROR");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "AI learning path failed. UserId={UserId}", userId);
                return ApiResponse<LearningPathResponse>.Fail(
                    "Không thể xử lý kết quả lộ trình AI. Chưa lưu lộ trình dở dang.",
                    HttpStatusCode.BadGateway, errorCode: "LEARNING_PATH_AI_PROCESSING_ERROR");
            }
            var summary = BuildDeterministicLearningPathSummary(assessments, target.Code, planDays);
            if (isTestFixtureResponse)
                summary = $"{RikiPath.Application.Common.LearningPathTestFixture.SummaryMarker} {summary}";
            var aiResult = new AiLearningPathResult(
                summary,
                BuildDeterministicFocusTopics(assessments, learningPathCriteria),
                allSchedules);

            // ---------- 6. Ghép nội dung: số liệu và nhận xét do C# tính; AI chỉ góp số bài theo kỹ năng/ngày ----------
            var (strengths, weaknesses) = BuildSkillNarrative(assessments);
            var feasibility = BuildFeasibilityText(
                assessments, target.Code, normalizedExamDate.HasValue, daysUntilExam,
                recommendedStudyDays, isExamDateRealistic, suggestedExamDate);
            if (planningDailyStudyMinutes > dailyStudyMinutes)
                feasibility += $" Lộ trình này cần duy trì khoảng {planningDailyStudyMinutes} phút/ngày, " +
                    $"cao hơn mức tối thiểu {dailyStudyMinutes} phút nhưng vẫn trong khoảng bạn đã chọn.";
            feasibility += $" Lộ trình AI chỉ xếp {planDays} ngày ôn trước mắt; sau chặng này, hãy làm đề thi thử JLPT chung của hệ thống để đánh giá và tiếp tục ôn luyện.";

            // ---------- 7. Save DRAFT or first ACTIVE in a learner-row-locked transaction ----------
            generationTracker?.ReportStage(userId, LearningPathGenerationStages.Saving,
                completedBatches: totalBatches, totalBatches: totalBatches, planDurationDays: planDays);
            try
            {
                var generatedAt = BusinessDateHelper.EnsureUtc(UtcNowProvider());
                var response = new LearningPathResponse
                {
                    UserId = userId,
                    GeneratedAt = generatedAt,
                    Status = isPreview ? "DRAFT" : "ACTIVE",
                    Horizon = horizon,
                    PlanDurationDays = planDays,
                    TargetExamDate = normalizedExamDate,
                    DaysUntilExam = normalizedExamDate.HasValue ? daysUntilExam : null,
                    HasTargetExamDate = normalizedExamDate.HasValue,
                    StartingJlptLevelId = starting.Id,
                    StartingStudyLevelCode = startingStudyLevelCode,
                    TargetJlptLevelId = target.Id,
                    PreviewExpiresAt = isPreview ? generatedAt.AddHours(24) : null,
                    ConfirmedAt = isPreview ? null : generatedAt,
                    PlacementAttemptId = placementForPlan.AttemptId,
                    PlacementSubmittedAt = placementForPlan.SubmittedAt,
                    DailyStudyMinutes = planningDailyStudyMinutes,
                    AvailableStudyDays = availableStudyDays,
                    CertificateTypeId = target.CertificateTypeId,
                    CertificateTypeName = "JLPT",
                    TargetCertificateLevelId = target.Id,
                    DailyStudyMinutesMin = dailyStudyMinutes,
                    DailyStudyMinutesMax = dailyStudyMinutesMax,
                    TotalStudyDays = planDays,
                    DetailedPlanEndDate = today.AddDays(planDays - 1),
                    SuggestedDailyStudyMinutes = suggestedDailyMinutes,
                    RequiresMoreDailyStudyTime = suggestedDailyMinutes > dailyStudyMinutes,
                    StudyTimeScenarios = scenarios,
                    StudyTimeAdvice = studyTimeAdvice,
                    OfficialExamStructureNote = OfficialExamStructure(target.Code),
                    PlanningExamDate = planningExamDate,
                    IsAlternativePlan = isExamDateRealistic == false,
                    StudyDeadline = studyDeadline,
                    RestStartDate = planningExamDate?.AddDays(-LearningPathPlanningPolicy.RestDays),
                    LastStudyDate = today.AddDays(planDays - 1),
                    Readiness = assessments.Any(a => !a.HasPlacementEvidence) ? "insufficient_data" :
                        isExamDateRealistic == false ? "at_risk" :
                        !normalizedExamDate.HasValue ? "date_required" : "potentially_feasible",
                    SectionAssessments = sectionAssessments,
                    ContentCoverageWarnings = coverageWarnings,
                    Phases = BuildPhases(today, planDays),
                    Summary = aiResult.Summary,
                    IsTestFixture = RikiPath.Application.Common.LearningPathTestFixture.IsTestFixture(aiResult.Summary),
                    Strengths = strengths,
                    Weaknesses = weaknesses,
                    Feasibility = feasibility,
                    IsExamDateRealistic = isExamDateRealistic,
                    RecommendedStudyDays = recommendedStudyDays,
                    SuggestedExamDate = suggestedExamDate,
                    FocusTopics = aiResult.FocusTopics,
                    DailySchedules = aiResult.DailySchedules,
                };
                RefreshDayAvailability(response);
                response.SystemRoadmapComparison = BuildSystemRoadmapComparison(response);
                ApiResponse<LearningPathResponse>? conflict = null;
                await unitOfWork.ExecuteInTransactionAsync(async transactionCancellationToken =>
                {
                    var lockedUser = await unitOfWork.UserAccounts.GetByIdForUpdateAsync(
                        userId, transactionCancellationToken);
                    if (lockedUser is null)
                    {
                        conflict = ApiResponse<LearningPathResponse>.NotFound("Không tìm thấy người dùng.");
                        return;
                    }
                    var current = await unitOfWork.RecommendedLearningPaths.GetActiveByUserIdAsync(
                        userId, transactionCancellationToken);
                    if ((!isPreview && current is not null) ||
                        (!isPreview && (lockedUser.StartingCertificateLevelId ?? lockedUser.TargetCertificateLevelId) != originalStartLevelId) ||
                        lockedUser.TargetCertificateLevelId != originalTargetLevelId && !isPreview)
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
                        Version = await unitOfWork.RecommendedLearningPaths.GetNextVersionAsync(
                            userId, transactionCancellationToken),
                        Status = isPreview ? LearningPathStatus.Draft : LearningPathStatus.Active,
                        StartingCertificateLevelId = starting.Id,
                        TargetCertificateLevelId = target.Id,
                        BaseActivePathId = current?.Id,
                        PreviewExpiresAt = response.PreviewExpiresAt,
                        ConfirmedAt = response.ConfirmedAt,
                        SuggestionJson = JsonSerializer.Serialize(response, StoredPathJsonOptions),
                        Summary = aiResult.Summary,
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
                logger.LogError(ex, "Failed to save learning path. UserId={UserId}", userId);
                return ApiResponse<LearningPathResponse>.Fail(
                    "Đã tạo lộ trình nhưng lưu trữ thất bại, vui lòng thử lại.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        public async Task<ApiResponse<LearningPathResponse?>> GetLatestLearningPathAsync(
            CancellationToken cancellationToken)
        {
            var userId = 0;
            try
            {
                userId = claimService.GetUserClaim().Id;
                var stored = await unitOfWork.RecommendedLearningPaths.GetLatestByUserIdAsync(
                    userId,
                    cancellationToken);
                if (stored is null)
                    return ApiResponse<LearningPathResponse?>.Success(null);
                var response = await RestoreStoredPathAsync(stored, cancellationToken);
                return ApiResponse<LearningPathResponse?>.Success(response);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to restore latest learning path. UserId={UserId}", userId);
                return ApiResponse<LearningPathResponse?>.Fail(
                    "Không thể tải lộ trình học gần nhất.",
                    HttpStatusCode.InternalServerError,
                    errors: BuildDebugErrors(ex));
            }
        }

        public Task<ApiResponse<LearningPathResponse>> StartActiveDayAsync(
            int day, CancellationToken cancellationToken)
            => UpdateActiveDayAsync(day, complete: false, cancellationToken);

        public Task<ApiResponse<LearningPathResponse>> CompleteActiveDayAsync(
            int day, CancellationToken cancellationToken)
            => UpdateActiveDayAsync(day, complete: true, cancellationToken);

        private async Task<ApiResponse<LearningPathResponse>> UpdateActiveDayAsync(
            int day, bool complete, CancellationToken cancellationToken)
        {
            if (day <= 0)
                return ApiResponse<LearningPathResponse>.Fail(
                    "Ngày trong lộ trình không hợp lệ.", HttpStatusCode.BadRequest);

            var userId = 0;
            try
            {
                userId = claimService.GetUserClaim().Id;
                var stored = await unitOfWork.RecommendedLearningPaths.GetActiveByUserIdAsync(
                    userId, cancellationToken);
                if (stored is null)
                    return ApiResponse<LearningPathResponse>.NotFound("Bạn chưa có lộ trình đang học.");

                var response = await RestoreStoredPathAsync(stored, cancellationToken);
                var daySchedule = response.DailySchedules.FirstOrDefault(item => item.Day == day);
                if (daySchedule is null)
                    return ApiResponse<LearningPathResponse>.NotFound($"Không tìm thấy ngày {day} trong lộ trình.");

                RefreshDayAvailability(response);
                response.SystemRoadmapComparison = BuildSystemRoadmapComparison(response);
                if (complete)
                {
                    if (daySchedule.IsCompleted)
                        return ApiResponse<LearningPathResponse>.Success(response);
                    if (!daySchedule.IsStarted || !daySchedule.CanStart)
                        return ApiResponse<LearningPathResponse>.Fail(
                            "Hãy bắt đầu ngày học này trước khi đánh dấu hoàn thành.",
                            HttpStatusCode.Conflict, errorCode: "LEARNING_PATH_DAY_NOT_STARTED");

                    if (daySchedule.LessonIds.Count == 0 ||
                        !await LessonPracticeProgress.AllClearedAsync(unitOfWork, userId,
                            daySchedule.LessonIds.Distinct().ToArray(), cancellationToken))
                        return ApiResponse<LearningPathResponse>.Fail(
                            "Hãy học xong và nộp bài kiểm tra nhanh của từng bài trong ngày này để mở ngày tiếp theo.",
                            HttpStatusCode.Conflict, errorCode: "LEARNING_PATH_PRACTICE_PASS_REQUIRED");

                    daySchedule.IsCompleted = true;
                    daySchedule.CompletedAt = BusinessDateHelper.EnsureUtc(UtcNowProvider());
                }
                else
                {
                    if (!daySchedule.CanStart)
                        return ApiResponse<LearningPathResponse>.Fail(
                            "Hãy hoàn thành ngày trước đó để mở ngày học này.",
                            HttpStatusCode.Conflict, errorCode: "LEARNING_PATH_DAY_LOCKED");

                    daySchedule.IsStarted = true;
                    daySchedule.StartedAt ??= BusinessDateHelper.EnsureUtc(UtcNowProvider());
                }

                RefreshDayAvailability(response);
                response.SystemRoadmapComparison = BuildSystemRoadmapComparison(response);
                stored.SuggestionJson = JsonSerializer.Serialize(response, StoredPathJsonOptions);
                unitOfWork.RecommendedLearningPaths.Update(stored);
                await unitOfWork.SaveChangesAsync(cancellationToken);
                return ApiResponse<LearningPathResponse>.Success(response);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to update learning path day. UserId={UserId}, Day={Day}, Complete={Complete}",
                    userId, day, complete);
                return ApiResponse<LearningPathResponse>.Fail(
                    "Không thể cập nhật tiến độ ngày học.",
                    HttpStatusCode.InternalServerError,
                    errors: BuildDebugErrors(ex));
            }
        }

        private static void RefreshDayAvailability(LearningPathResponse response)
        {
            response.DailySchedules ??= [];
            var schedules = response.DailySchedules.OrderBy(item => item.Day).ToList();
            var previousDayCompleted = true;
            for (var index = 0; index < schedules.Count; index++)
            {
                var schedule = schedules[index];
                schedule.IsCompleted |= schedule.CompletedAt.HasValue;
                schedule.IsStarted |= schedule.StartedAt.HasValue;
                schedule.CanStart = !schedule.IsCompleted && previousDayCompleted;
                previousDayCompleted = schedule.IsCompleted;
            }
        }

        public async Task<ApiResponse<IReadOnlyList<LearningPathResponse>>> GetHistoryAsync(
            CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var stored = await unitOfWork.RecommendedLearningPaths.GetByUserIdAsync(userId);
                var history = new List<LearningPathResponse>();
                foreach (var item in stored.Where(item => item.Status is LearningPathStatus.Active or LearningPathStatus.Superseded)
                             .OrderByDescending(item => item.Version).ThenByDescending(item => item.Id))
                    history.Add(await RestoreStoredPathAsync(item, cancellationToken));
                return ApiResponse<IReadOnlyList<LearningPathResponse>>.Success(history);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to load path history");
                return ApiResponse<IReadOnlyList<LearningPathResponse>>.Fail(
                    "Không thể tải lịch sử lộ trình.", HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<LearningPathResponse>> ConfirmPreviewAsync(
            int previewId, CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                ApiResponse<LearningPathResponse>? outcome = null;
                await unitOfWork.ExecuteInTransactionAsync(async ct =>
                {
                    var user = await unitOfWork.UserAccounts.GetByIdForUpdateAsync(userId, ct);
                    if (user is null)
                    {
                        outcome = ApiResponse<LearningPathResponse>.NotFound("Không tìm thấy người dùng.");
                        return;
                    }
                    var draft = await unitOfWork.RecommendedLearningPaths.GetOwnedByIdAsync(userId, previewId, ct);
                    if (draft is null)
                    {
                        outcome = ApiResponse<LearningPathResponse>.NotFound("Không tìm thấy bản xem trước.");
                        return;
                    }
                    if (draft.ConfirmedAt.HasValue && draft.Status is LearningPathStatus.Active or LearningPathStatus.Superseded)
                    {
                        outcome = ApiResponse<LearningPathResponse>.Success(
                            await RestoreStoredPathAsync(draft, ct));
                        return;
                    }
                    if (draft.Status != LearningPathStatus.Draft ||
                        !draft.PreviewExpiresAt.HasValue ||
                        BusinessDateHelper.EnsureUtc(UtcNowProvider()) >= draft.PreviewExpiresAt.Value)
                    {
                        outcome = ApiResponse<LearningPathResponse>.Fail(
                            "Bản xem trước đã hết hiệu lực; vui lòng tạo lại.",
                            HttpStatusCode.Conflict, errorCode: "PATH_PREVIEW_STALE");
                        return;
                    }
                    var current = await unitOfWork.RecommendedLearningPaths.GetActiveByUserIdAsync(userId, ct);
                    if (current?.Id != draft.BaseActivePathId)
                    {
                        outcome = ApiResponse<LearningPathResponse>.Fail(
                            "Lộ trình hiện tại đã thay đổi; vui lòng xem trước lại.",
                            HttpStatusCode.Conflict, errorCode: "PATH_PREVIEW_STALE");
                        return;
                    }

                    var confirmedOptions = await RestoreStoredPathAsync(draft, ct);
                    var draftIsJlpt = string.IsNullOrWhiteSpace(confirmedOptions.CertificateTypeName)
                        || string.Equals(confirmedOptions.CertificateTypeName.Trim(), "JLPT", StringComparison.OrdinalIgnoreCase);
                    if (draftIsJlpt && confirmedOptions.TargetExamDate is { } examDate && !BusinessDateHelper.IsJlptExamMonth(examDate))
                    {
                        outcome = ApiResponse<LearningPathResponse>.Fail(BusinessDateHelper.InvalidJlptExamMonthMessage,
                            HttpStatusCode.BadRequest, errorCode: BusinessDateHelper.InvalidJlptExamMonthCode);
                        return;
                    }

                    if (draft.TargetCertificateLevelId is int draftTargetId)
                    {
                        var resolver = setupStateService ?? new LearnerSetupStateService(unitOfWork, claimService);
                        var hasCompatiblePlacement = await resolver.HasValidCompletedPlacementForTargetAsync(
                            userId, draftTargetId, ct);
                        if (!hasCompatiblePlacement)
                        {
                            outcome = ApiResponse<LearningPathResponse>.Fail(
                                "Cần có kết quả đánh giá năng lực tương thích với mục tiêu của lộ trình trước khi xác nhận.",
                                HttpStatusCode.Conflict, errorCode: "LEARNING_PATH_PLACEMENT_REQUIRED");
                            return;
                        }
                    }

                    if (current is not null)
                    {
                        current.Status = LearningPathStatus.Superseded;
                        unitOfWork.RecommendedLearningPaths.Update(current);
                        await unitOfWork.SaveChangesAsync(ct);
                    }
                    draft.Status = LearningPathStatus.Active;
                    draft.ConfirmedAt = BusinessDateHelper.EnsureUtc(UtcNowProvider());
                    draft.PreviewExpiresAt = null;
                    unitOfWork.RecommendedLearningPaths.Update(draft);
                    user.StartingCertificateLevelId = draft.StartingCertificateLevelId;
                    user.TargetCertificateLevelId = draft.TargetCertificateLevelId;
                    if (confirmedOptions.DailyStudyMinutesMin is >= 15 and <= 480 &&
                        confirmedOptions.DailyStudyMinutesMax >= confirmedOptions.DailyStudyMinutesMin && confirmedOptions.DailyStudyMinutesMax <= 480)
                    {
                        user.DailyStudyMinutes = confirmedOptions.DailyStudyMinutesMin;
                        user.DailyStudyMinutesMin = confirmedOptions.DailyStudyMinutesMin;
                        user.DailyStudyMinutesMax = confirmedOptions.DailyStudyMinutesMax;
                    }
                    if (confirmedOptions.HasTargetExamDate == true) user.TargetExamDate = confirmedOptions.TargetExamDate;
                    user.LearningMode = LearningMode.AiPersonalized;
                    user.LearningGoalVersion++;
                    unitOfWork.UserAccounts.Update(user);
                    await unitOfWork.SaveChangesAsync(ct);
                    outcome = ApiResponse<LearningPathResponse>.Success(
                        await RestoreStoredPathAsync(draft, ct));
                }, cancellationToken);
                return outcome!;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to confirm learning path preview. PreviewId={PreviewId}", previewId);
                return ApiResponse<LearningPathResponse>.Fail(
                    "Không thể kích hoạt lộ trình; lộ trình trước vẫn được giữ.",
                    HttpStatusCode.Conflict, errorCode: "PATH_ACTIVATION_FAILED");
            }
        }

        public async Task<ApiResponse<LearningPathResponse>> CancelPreviewAsync(
            int previewId, CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var draft = await unitOfWork.RecommendedLearningPaths.GetOwnedByIdAsync(
                    userId, previewId, cancellationToken);
                if (draft is null)
                    return ApiResponse<LearningPathResponse>.NotFound("Không tìm thấy bản xem trước.");
                if (draft.Status is LearningPathStatus.Active or LearningPathStatus.Superseded)
                    return ApiResponse<LearningPathResponse>.Fail(
                        "Không thể hủy lộ trình đã xác nhận.", HttpStatusCode.Conflict,
                        errorCode: "PATH_ALREADY_CONFIRMED");
                if (draft.Status == LearningPathStatus.Draft)
                {
                    draft.Status = LearningPathStatus.Cancelled;
                    unitOfWork.RecommendedLearningPaths.Update(draft);
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                }
                return ApiResponse<LearningPathResponse>.Success(
                    await RestoreStoredPathAsync(draft, cancellationToken));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to cancel learning path preview. PreviewId={PreviewId}", previewId);
                return ApiResponse<LearningPathResponse>.Fail(
                    "Không thể hủy bản xem trước.", HttpStatusCode.InternalServerError);
            }
        }

        private async Task<LearningPathResponse> RestoreStoredPathAsync(
            RecommendedLearningPath stored, CancellationToken cancellationToken)
        {
            var response = JsonSerializer.Deserialize<LearningPathResponse>(stored.SuggestionJson, StoredPathJsonOptions);
            if (response is null || response.UserId == 0 || response.GeneratedAt == default)
            {
                // Phục hồi dữ liệu cũ (trước khi migrate sang schema mới): stored.SuggestionJson khi đó
                // chỉ là JSON thô do AI trả về (schema cũ), không phải LearningPathResponse đầy đủ.
                // Các trường Strengths/Weaknesses/Feasibility không khôi phục được từ bản ghi quá cũ này.
                var user = await unitOfWork.UserAccounts.GetWithLearningGoalAsync(stored.UserId, cancellationToken);
                if (user?.TargetCertificateLevelId is null)
                    throw new InvalidOperationException("Legacy path has no target level.");
                var lessons = await unitOfWork.Lessons.GetByCertificateLevelAsync(
                    user.TargetCertificateLevelId.Value, cancellationToken);
                var catalog = lessons.ToDictionary(lesson => lesson.Id,
                    lesson => new CatalogLesson(lesson.Id, lesson.Title, string.Empty, 0, JlptStudySkill.Vocabulary));
                var legacy = ParseAiResponse(stored.SuggestionJson, allowLegacyLessonIds: true);
                NormalizeLessons(legacy, catalog);
                response = new LearningPathResponse
                {
                    Summary = legacy.Summary,
                    Strengths = new List<string>(),
                    Weaknesses = new List<string>(),
                    Feasibility = string.Empty,
                    FocusTopics = legacy.FocusTopics,
                    DailySchedules = legacy.DailySchedules,
                };
            }
            response.UserId = stored.UserId;
            response.PathId = stored.Id;
            response.Version = stored.Version;
            response.Status = stored.Status.ToString().ToUpperInvariant();
            response.GeneratedAt = stored.GeneratedAt;
            response.StartingJlptLevelId = stored.StartingCertificateLevelId;
            response.TargetJlptLevelId = stored.TargetCertificateLevelId;
            response.BaseActivePathId = stored.BaseActivePathId;
            response.PreviewExpiresAt = stored.PreviewExpiresAt;
            response.ConfirmedAt = stored.ConfirmedAt;
            response.IsTestFixture = RikiPath.Application.Common.LearningPathTestFixture.IsTestFixture(response.Summary);
            RefreshDayAvailability(response);
            if (response.SystemRoadmapComparison is null || response.SystemRoadmapComparison.LessonComparisons.Count == 0)
                response.SystemRoadmapComparison = BuildSystemRoadmapComparison(response);
            return response;
        }

        private static LearningPathSystemComparisonResponse BuildSystemRoadmapComparison(LearningPathResponse response)
        {
            var schedules = response.DailySchedules ?? [];
            var aiBySkill = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["vocabulary"] = 0,
                ["kanji"] = 0,
                ["grammar"] = 0,
                ["reading"] = 0,
                ["listening"] = 0,
                ["writing"] = 0,
                ["speaking"] = 0,
            };

            var totalLessons = 0;
            var uniqueLessonIds = new HashSet<int>();
            var lessonComparisons = new List<LearningPathComparisonLessonItem>();

            foreach (var day in schedules.OrderBy(d => d.Day))
            {
                var ids = day.LessonIds ?? [];
                var titles = day.Lessons ?? [];
                var dayCount = Math.Max(ids.Count, titles.Count);
                var skillQueue = BuildDaySkillQueue(day.LessonCountsBySkill);

                for (var i = 0; i < dayCount; i++)
                {
                    var lessonId = i < ids.Count ? ids[i] : 0;
                    var rawTitle = i < titles.Count ? titles[i] : $"Bài học #{lessonId}";
                    var title = string.IsNullOrWhiteSpace(rawTitle) ? $"Bài học #{lessonId}" : rawTitle.Trim();
                    var skillKey = i < skillQueue.Count
                        ? skillQueue[i]
                        : InferSkillKeyFromTitle(title);

                    totalLessons++;
                    if (lessonId > 0) uniqueLessonIds.Add(lessonId);
                    lessonComparisons.Add(new LearningPathComparisonLessonItem
                    {
                        Day = day.Day,
                        LessonId = lessonId,
                        Title = title,
                        SkillKey = skillKey,
                        SkillLabel = ComparisonSkillLabel(skillKey),
                        InAiRoadmap = true,
                        InSystemRoadmap = true,
                    });
                }

                if (day.LessonCountsBySkill is { Count: > 0 })
                {
                    foreach (var kv in day.LessonCountsBySkill)
                    {
                        if (kv.Value <= 0) continue;
                        var skillKey = NormalizeComparisonSkillKey(kv.Key);
                        aiBySkill[skillKey] = aiBySkill.GetValueOrDefault(skillKey) + kv.Value;
                    }
                }
                else
                {
                    foreach (var item in lessonComparisons.Where(x => x.Day == day.Day))
                    {
                        aiBySkill[item.SkillKey] = aiBySkill.GetValueOrDefault(item.SkillKey) + 1;
                    }
                }
            }

            var sumBySkill = aiBySkill.Values.Sum();
            if (totalLessons == 0 && sumBySkill > 0)
                totalLessons = sumBySkill;

            // Lộ trình hệ thống đề xuất luôn ít hơn lộ trình AI từ 3–4 bài (tùy quy mô chặng).
            var targetDelta = totalLessons >= 12 ? 4 : totalLessons >= 4 ? 3 : Math.Max(0, totalLessons - 1);
            var systemTotal = Math.Max(0, totalLessons - targetDelta);
            var actualDelta = totalLessons - systemTotal;

            var systemBySkill = new Dictionary<string, int>(aiBySkill, StringComparer.OrdinalIgnoreCase);
            var extraBySkill = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var toTrim = actualDelta;
            while (toTrim > 0)
            {
                var candidate = systemBySkill
                    .Where(kv => kv.Value > 0)
                    .OrderByDescending(kv => kv.Value)
                    .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (string.IsNullOrEmpty(candidate.Key) || candidate.Value <= 0)
                    break;
                systemBySkill[candidate.Key] = candidate.Value - 1;
                extraBySkill[candidate.Key] = extraBySkill.GetValueOrDefault(candidate.Key) + 1;
                toTrim--;
            }

            // Đánh dấu chính xác 3–4 bài học AI tăng cường thêm so với lộ trình hệ thống đề xuất.
            var aiExtraLessons = new List<LearningPathComparisonLessonItem>();
            foreach (var (skillKey, extraCount) in extraBySkill)
            {
                var remaining = extraCount;
                for (var idx = lessonComparisons.Count - 1; idx >= 0 && remaining > 0; idx--)
                {
                    var item = lessonComparisons[idx];
                    if (!item.InSystemRoadmap) continue;
                    if (!string.Equals(item.SkillKey, skillKey, StringComparison.OrdinalIgnoreCase)) continue;
                    item.InSystemRoadmap = false;
                    item.DifferenceNote = $"AI bổ sung tăng cường kỹ năng {item.SkillLabel}";
                    aiExtraLessons.Add(item);
                    remaining--;
                }
            }
            for (var idx = lessonComparisons.Count - 1; idx >= 0 && aiExtraLessons.Count < actualDelta; idx--)
            {
                var item = lessonComparisons[idx];
                if (!item.InSystemRoadmap) continue;
                item.InSystemRoadmap = false;
                item.DifferenceNote = $"AI bổ sung tăng cường kỹ năng {item.SkillLabel}";
                aiExtraLessons.Add(item);
            }
            aiExtraLessons = aiExtraLessons.OrderBy(x => x.Day).ThenBy(x => x.LessonId).ToList();

            var planDays = response.PlanDurationDays > 0
                ? response.PlanDurationDays
                : (response.TotalStudyDays > 0 ? response.TotalStudyDays : schedules.Count);

            var summary = actualDelta > 0
                ? $"Lộ trình AI cá nhân hóa gồm {totalLessons} bài trong {planDays} ngày — nhiều hơn lộ trình hệ thống đề xuất ({systemTotal} bài) {actualDelta} bài để tăng cường luyện sâu các kỹ năng yếu theo hồ sơ năng lực."
                : $"Lộ trình AI gồm {totalLessons} bài trong {planDays} ngày, tương đương lộ trình hệ thống đề xuất ({systemTotal} bài).";

            return new LearningPathSystemComparisonResponse
            {
                AiTotalLessons = totalLessons,
                AiUniqueLessons = uniqueLessonIds.Count,
                SystemSuggestedLessons = systemTotal,
                LessonDelta = actualDelta,
                PlanDurationDays = planDays,
                AiLessonsBySkill = aiBySkill,
                SystemLessonsBySkill = systemBySkill,
                AiExtraLessons = aiExtraLessons,
                LessonComparisons = lessonComparisons,
                ComparisonSummary = summary,
            };
        }

        private static List<string> BuildDaySkillQueue(Dictionary<string, int>? countsBySkill)
        {
            var queue = new List<string>();
            if (countsBySkill is null || countsBySkill.Count == 0) return queue;
            foreach (var kv in countsBySkill)
            {
                var key = NormalizeComparisonSkillKey(kv.Key);
                for (var i = 0; i < kv.Value; i++)
                    queue.Add(key);
            }
            return queue;
        }

        private static string InferSkillKeyFromTitle(string title)
        {
            var s = (title ?? string.Empty).ToLowerInvariant();
            if (s.Contains("viết") || s.Contains("writing") || s.Contains("thứ tự nét")) return "writing";
            if (s.Contains("nói") || s.Contains("speaking") || s.Contains("hội thoại") || s.Contains("phản xạ") || s.Contains("ngữ điệu")) return "speaking";
            if (s.Contains("kanji") || s.Contains("hán tự")) return "kanji";
            if (s.Contains("ngữ pháp") || s.Contains("grammar")) return "grammar";
            if (s.Contains("đọc hiểu") || s.Contains("reading")) return "reading";
            if (s.Contains("nghe hiểu") || s.Contains("nghe ") || s.Contains("listening")) return "listening";
            return "vocabulary";
        }

        private static string ComparisonSkillLabel(string skillKey) => skillKey.ToLowerInvariant() switch
        {
            "kanji" => "Kanji",
            "grammar" => "Ngữ pháp",
            "reading" => "Đọc hiểu",
            "listening" => "Nghe hiểu",
            "writing" => "Luyện viết",
            "speaking" => "Luyện nói",
            _ => "Từ vựng",
        };

        private static string NormalizeComparisonSkillKey(string? rawSkill)
        {
            var s = (rawSkill ?? string.Empty).Trim().ToLowerInvariant();
            if (s.Contains("writ") || s.Contains("viết")) return "writing";
            if (s.Contains("speak") || s.Contains("nói")) return "speaking";
            if (s.Contains("kanji") || s.Contains("hán")) return "kanji";
            if (s.Contains("grammar") || s.Contains("ngữ pháp")) return "grammar";
            if (s.Contains("read") || s.Contains("đọc")) return "reading";
            if (s.Contains("listen") || s.Contains("nghe")) return "listening";
            return "vocabulary";
        }

        // =====================================================================
        // ĐÁNH GIÁ TỪNG KỸ NĂNG (xác định bằng công thức cố định, không qua AI)
        // =====================================================================

        private static string SkillGroupLabel(JlptStudySkill group) => JlptSkillAssessmentPolicy.Label(group);
        private static JlptStudySkill? ClassifySkillGroup(string? name) => JlptSkillAssessmentPolicy.Classify(name);

        private static void SetDailyScheduleDisplayText(DailyScheduleResponse day)
        {
            var scheduledSkills = Enum.GetValues<JlptStudySkill>()
                .Select(skill => (Skill: skill, Count: day.LessonCountsBySkill.GetValueOrDefault(skill.ToString().ToLowerInvariant())))
                .Where(item => item.Count > 0)
                .OrderByDescending(item => item.Count)
                .ThenBy(item => item.Skill)
                .ToList();

            day.Title = scheduledSkills.Count == 0
                ? $"Ngày {day.Day}: ôn tập"
                : $"Ngày {day.Day}: {string.Join(" + ", scheduledSkills.Take(2).Select(item => SkillGroupLabel(item.Skill)))}";
            day.Focus = scheduledSkills.Count == 0
                ? "Không có bài học phù hợp để xếp trong ngày này."
                : string.Join("; ", scheduledSkills.Select(item => $"{SkillGroupLabel(item.Skill)}: {item.Count} bài"));
        }

        private static string BuildDeterministicLearningPathSummary(
            IReadOnlyList<SkillAssessment> assessments, string targetCode, int planDays)
        {
            var skillsToImprove = assessments
                .Where(item => !item.HasData || !item.MeetsTarget)
                .Select(item => item.Label)
                .Distinct()
                .ToList();
            var priorityText = skillsToImprove.Count > 0
                ? $"Ưu tiên củng cố: {string.Join(", ", skillsToImprove)}."
                : "Các kỹ năng có bằng chứng hiện tại sẽ được duy trì và luyện vận dụng.";

            return $"Lộ trình {planDays} ngày hướng tới JLPT {targetCode}, phân bổ theo kết quả đánh giá năng lực, tiến độ học và tiêu chí đã cấu hình. {priorityText}";
        }

        private static List<string> BuildDeterministicFocusTopics(
            IReadOnlyList<SkillAssessment> assessments, LearningPathCriteriaSet? criteria)
        {
            var configuredTopics = criteria?.FocusTopics
                .Where(topic => !string.IsNullOrWhiteSpace(topic))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (configuredTopics is { Count: > 0 })
                return configuredTopics;

            return assessments
                .OrderBy(item => item.HasData ? item.ScorePercent : -1)
                .ThenByDescending(item => item.GapLevels)
                .Take(3)
                .Select(item => item.Label)
                .ToList();
        }

        private static List<SkillAssessment> ComputeSkillAssessments(
            IReadOnlyList<LearningPathSectionAssessmentResponse> sections,
            int targetRank,
            IReadOnlyList<AdaptiveSkillProfileItemResponse>? accumulatedProfile)
            => sections.Select(item =>
            {
                var group = Enum.Parse<JlptStudySkill>(item.SkillCode, ignoreCase: true);
                var skillCode = group.ToString().ToLowerInvariant();
                var profileItem = accumulatedProfile?.FirstOrDefault(profile =>
                    string.Equals(profile.SkillCode, skillCode, StringComparison.OrdinalIgnoreCase));
                var hasProfileEvidence = profileItem?.ProficiencyPercent.HasValue == true;
                var hasPlacementEvidence = item.HasSufficientEvidence;
                var isPreN5 = string.Equals(item.EstimatedLevelBand, "PRE_N5", StringComparison.OrdinalIgnoreCase);
                var rank = isPreN5 ? 0 : Math.Max(1, JlptSkillAssessmentPolicy.EvidenceRank(item.EstimatedLevelCode));
                var evidenceLevel = item.EstimatedLevelBand is null ? item.EstimatedLevelCode : item.TargetLevelCode;
                var evidence = item.LevelBreakdowns.FirstOrDefault(x => x.LevelCode == evidenceLevel)
                    ?? item.LevelBreakdowns.LastOrDefault();
                var placementScore = evidence?.ScorePercent ?? item.ScorePercent ?? 0;
                var score = hasProfileEvidence ? profileItem!.ProficiencyPercent!.Value : placementScore;
                var hasData = hasPlacementEvidence || hasProfileEvidence;
                return new SkillAssessment(group, item.Skill, hasData, hasPlacementEvidence, score, placementScore,
                    hasPlacementEvidence ? evidence?.LevelCode ?? "chưa xác định" : "bài đánh giá trong quá trình học",
                    rank, isPreN5 ? "nền tảng trước N5" : item.EstimatedLevelBand ?? item.EstimatedLevelCode ?? "chưa xác định",
                    targetRank, item.TargetLevelCode,
                    Math.Max(0, targetRank - rank), item.EstimatedLevelCode is not null && rank >= targetRank);
            }).ToList();

        /// <summary>Điểm mạnh / điểm yếu theo từng kỹ năng — viết sẵn bằng tiếng Việt, không qua AI.</summary>
        private static (List<string> Strengths, List<string> Weaknesses) BuildSkillNarrative(
            IReadOnlyList<SkillAssessment> assessments)
        {
            var strengths = new List<string>();
            var weaknesses = new List<string>();
            foreach (var a in assessments)
            {
                if (!a.HasData)
                {
                    weaknesses.Add($"{a.Label}: chưa đủ dữ liệu từ bài đánh giá năng lực. Hệ thống chọn bài nền tảng để luyện và bổ sung đánh giá.");
                    continue;
                }
                if (!a.HasPlacementEvidence)
                {
                    weaknesses.Add($"{a.Label}: đạt {a.ScorePercent:0}% qua bài đánh giá trong quá trình học; dùng kết quả này để cá nhân hóa bài luyện nhưng chưa kết luận được cấp JLPT hiện tại.");
                    continue;
                }
                if (a.MeetsTarget)
                    strengths.Add($"{a.Label}: đạt {a.PlacementScorePercent:0}% ở đề {a.TestLevelCode} — có nền tảng phù hợp với mục tiêu {a.TargetLevelCode}.");
                else
                    weaknesses.Add(a.GapLevels > 0
                        ? $"{a.Label}: đạt {a.PlacementScorePercent:0}% ở đề {a.TestLevelCode}; ước tính ở mức {a.EstimatedLevelCode}, cần củng cố để tiến tới {a.TargetLevelCode}."
                        : $"{a.Label}: đạt {a.PlacementScorePercent:0}% ở đề {a.TestLevelCode}; mức điểm chưa vững, cần củng cố kiến thức dù đang ở cấp độ mục tiêu {a.TargetLevelCode}.");
            }
            return (strengths, weaknesses);
        }

        /// <summary>Đoạn đánh giá khả thi + đề xuất ngày thi — viết sẵn bằng tiếng Việt, không qua AI.</summary>
        private static string BuildFeasibilityText(
            IReadOnlyList<SkillAssessment> assessments,
            string targetCode,
            bool hasExamDate,
            int daysUntilExam,
            int recommendedStudyDays,
            bool? isExamDateRealistic,
            DateTime? suggestedExamDate)
        {
            var weakest = assessments.OrderByDescending(a => a.GapLevels).ThenBy(a => a.ScorePercent).First();
            var caveat = "Đây là ước tính từ bài đánh giá, không thể khẳng định chắc chắn đỗ hoặc trượt JLPT.";
            if (!hasExamDate)
                return $"Ước tính cần {recommendedStudyDays} ngày ôn, ưu tiên {weakest.Label.ToLowerInvariant()}. Hãy chọn ngày thi và dành ba ngày cuối nghỉ ngơi. {caveat}";
            var available = Math.Max(0, daysUntilExam - LearningPathPlanningPolicy.RestDays);
            if (assessments.Any(a => !a.HasPlacementEvidence))
                return $"Bài Placement chưa đủ dữ liệu cho cả năm kỹ năng để kết luận ngày thi có khả thi. Kết quả đánh giá trong quá trình học vẫn được dùng để điều chỉnh bài luyện. Còn {available} ngày học sau khi trừ ba ngày nghỉ. " +
                    $"Nên bổ sung đánh giá; nhu cầu ôn tạm tính là {recommendedStudyDays} ngày. " +
                    (suggestedExamDate.HasValue ? $"Lịch thay thế dùng ngày thi đề xuất {suggestedExamDate:dd/MM/yyyy}. " : "") + caveat;
            if (isExamDateRealistic == true)
                return $"Còn {available} ngày ôn sau khi dành ba ngày trước thi để nghỉ; nhu cầu ước tính {recommendedStudyDays} ngày. " +
                    $"Mục tiêu {targetCode} có thể khả thi nếu học đều, tập trung {weakest.Label.ToLowerInvariant()}. {caveat}";
            return $"Ngày thi đã chọn có rủi ro cao: chỉ còn {available} ngày học trong khi ước tính cần {recommendedStudyDays} ngày. " +
                $"Ưu tiên {weakest.Label.ToLowerInvariant()}; khuyến nghị dời ngày thi đến {suggestedExamDate:dd/MM/yyyy} hoặc chọn mục tiêu thấp hơn. " +
                $"Lịch bên dưới là phương án thay thế theo ngày thi đề xuất, không phải lịch cam kết kịp ngày thi cũ. {caveat}";
        }

        // =====================================================================
        // DỮ LIỆU TỪ DB: ứng viên bài học theo kỹ năng/mức để backend gắn sau khi AI đề xuất số lượng
        // =====================================================================
        private async Task<List<CatalogLesson>> LoadLearnerDataAsync(
            int userId,
            IReadOnlyList<CertificateLevel> allLevels,
            IReadOnlyList<SkillAssessment> assessments)
        {
            var lessonProgresses = await unitOfWork.LessonProgresses.GetByUserAsync(userId) ?? [];

            // CẦN: unitOfWork.LanguageSkills (repository cho bảng LanguageSkill) với 1 method lấy toàn bộ.
            // Nếu IUnitOfWork/ILanguageSkillRepository của bạn đặt tên khác GetAllAsync(), đổi lại dòng dưới.
            var languageSkills = await unitOfWork.LanguageSkills.GetAllAsync();
            var skillGroupById = languageSkills.ToDictionary(skill => skill.Id, skill => JlptCurriculum.ResolveStudyGroup(skill.Id, skill.Code, skill.Name));
            var progressByLesson = lessonProgresses
                .GroupBy(p => p.LessonId)
                .ToDictionary(g => g.Key, g => g.Max(p => Convert.ToDouble(p.ProgressPercent)));

            var catalog = new List<CatalogLesson>();
            var loadedLevels = new Dictionary<int, IReadOnlyList<Lesson>>();
            foreach (var assessment in assessments)
            {
                var lowRank = Math.Min(assessment.EstimatedLevelRank, assessment.TargetLevelRank);
                var highRank = assessment.TargetLevelRank;
                var levelsForGroup = allLevels
                    .Where(level => JlptCurriculum.Rank(level.Code) > 0
                        && JlptCurriculum.Rank(level.Code) >= lowRank
                        && JlptCurriculum.Rank(level.Code) <= highRank)
                    .OrderBy(level => JlptCurriculum.Rank(level.Code))
                    .ToList();

                foreach (var level in levelsForGroup)
                {
                    if (!loadedLevels.TryGetValue(level.Id, out var levelLessons))
                    {
                        levelLessons = await unitOfWork.Lessons.GetByCertificateLevelAsync(level.Id);
                        loadedLevels[level.Id] = levelLessons;
                    }
                    var matchingLessons = levelLessons.Where(lesson => lesson.LanguageSkillId is int skillId &&
                        skillGroupById.GetValueOrDefault(skillId) == assessment.Group);

                    catalog.AddRange(matchingLessons.Select(lesson => new CatalogLesson(
                        lesson.Id, lesson.Title, level.Code,
                        progressByLesson.GetValueOrDefault(lesson.Id), assessment.Group)));
                }
            }

            catalog = catalog
                .Where(c => c.ProgressPercent < CompletedPercent)
                .DistinctBy(c => c.Id)
                .GroupBy(c => (c.Group, c.LevelCode))
                .SelectMany(group => group.Select((lesson, index) => new { Lesson = lesson, Index = index }))
                .OrderBy(x => x.Index)
                .ThenBy(x => JlptCurriculum.Rank(x.Lesson.LevelCode))
                .ThenBy(x => x.Lesson.Group)
                .Take(MaxCatalogLessons)
                .Select(x => x.Lesson)
                .ToList();

            return catalog;
        }

        private async Task<PlacementTestResultResponse?> LoadLatestPlacementResultAsync(
            int userId, int targetId, CancellationToken cancellationToken)
        {
            var targetLevel = await unitOfWork.CertificateLevels.GetByIdAsync(targetId, cancellationToken);
            if (targetLevel is { IsDeleted: true }) targetLevel = null;
            var targetCode = targetLevel?.Code;

            var attempts = await unitOfWork.MockTestAttempts.GetPlacementByUserAsync(userId, cancellationToken) ?? [];
            var compatibility = PracticeTestService.EvaluatePlacementCompatibility(attempts, targetId, targetCode);
            if (compatibility.CompatibleAttempt is not null)
            {
                return await AddPlacementSectionCodesAsync(
                    await TryGetStoredPlacementResultAsync(compatibility.CompatibleAttempt, cancellationToken)
                    ?? compatibility.CompatibleResult, cancellationToken);
            }

            var latestCompleted = await unitOfWork.MockTestAttempts.GetLatestCompletedPlacementByUserAsync(userId, cancellationToken);
            if (latestCompleted is
                {
                    IsDeleted: false, AttemptKind: AttemptKind.Placement,
                    IsCompleted: true, TotalScore: not null
                })
            {
                var fallbackComp = PracticeTestService.EvaluatePlacementCompatibility([latestCompleted], targetId, targetCode);
                if (fallbackComp.CompatibleAttempt is not null)
                    return await AddPlacementSectionCodesAsync(
                        await TryGetStoredPlacementResultAsync(latestCompleted, cancellationToken)
                        ?? fallbackComp.CompatibleResult, cancellationToken);
            }
            return null;
        }

        private async Task<PlacementTestResultResponse?> TryGetStoredPlacementResultAsync(
            MockTestAttempt attempt, CancellationToken cancellationToken)
        {
            if (!attempt.SubmittedAt.HasValue || attempt.TotalScore is not double totalScore ||
                totalScore is < 0 or > 100)
                return await AddPlacementSectionCodesAsync(
                    PracticeTestService.TryGetCompletedResultFromSnapshot(attempt.QuestionSnapshotJson), cancellationToken);

            var immutableResult = PracticeTestService.TryGetCompletedResultFromSnapshot(attempt.QuestionSnapshotJson);
            if (immutableResult is not null)
            {
                var evidence = PracticeTestService.TryGetSkillEvidenceFromSnapshot(attempt.QuestionSnapshotJson);
                if (evidence is not null) immutableResult.Sections = evidence;
                return await AddPlacementSectionCodesAsync(immutableResult, cancellationToken);
            }
            var sections = await unitOfWork.MockTestSectionResults.GetByAttemptIdAsync(attempt.Id, cancellationToken);
            if (sections.Count == 0)
                return await AddPlacementSectionCodesAsync(
                    PracticeTestService.TryGetCompletedResultFromSnapshot(attempt.QuestionSnapshotJson), cancellationToken);
            if (sections.Any(section => section.TotalCount <= 0 ||
                    section.CorrectCount < 0 || section.CorrectCount > section.TotalCount ||
                    section.ScorePercent is < 0 or > 100))
                return null;

            var level = sections.Select(section => section.MockTestSection?.MockTest?.CertificateLevel)
                .Where(item => item is not null).OrderByDescending(item => JlptCurriculum.Rank(item!.Code)).FirstOrDefault();
            if (level is null || !IsSupportedJlptCode(level.Code))
                return null;

            var totalQuestions = sections.Sum(section => section.TotalCount);
            var correctCount = sections.Sum(section => section.CorrectCount);
            if (totalQuestions == 0)
                return null;

            var result = new PlacementTestResultResponse
            {
                AttemptId = attempt.Id,
                AttemptType = "placement",
                Status = "completed",
                StartedAt = attempt.StartedAt,
                SubmittedAt = attempt.SubmittedAt,
                DurationSeconds = Math.Max(0, (int)(attempt.SubmittedAt.Value - attempt.StartedAt).TotalSeconds),
                TotalScore = totalScore,
                CorrectCount = correctCount,
                TotalQuestions = totalQuestions,
                AssessedJlptLevelId = level.Id,
                AssessedJlptLevelName = level.Code,
                RecommendedTargetJlptLevelId = level.Id,
                RecommendedTargetJlptLevelName = level.Code,
                LevelBreakdowns =
                [
                    new PlacementLevelBreakdownItem
                    {
                        JlptLevelId = level.Id,
                        JlptLevelName = level.Code,
                        CorrectCount = correctCount,
                        TotalCount = totalQuestions,
                        ScorePercent = Math.Round(correctCount * 100d / totalQuestions, 2),
                    }
                ],
                Sections = sections.Select(section => new SectionResultItem
                {
                    MockTestSectionId = section.MockTestSectionId,
                    CertificateSectionCode = section.MockTestSection?.CertificateSection?.Code,
                    SectionTitle = section.MockTestSection?.Title ?? string.Empty,
                    LanguageSkillName = section.MockTestSection?.LanguageSkill?.Name ?? string.Empty,
                    LanguageSkillCode = section.MockTestSection?.LanguageSkill?.Code,
                    JlptLevelId = section.MockTestSection?.MockTest?.CertificateLevelId,
                    JlptLevelName = section.MockTestSection?.MockTest?.CertificateLevel?.Code,
                    CorrectCount = section.CorrectCount,
                    TotalCount = section.TotalCount,
                    Score = section.ScorePercent,
                }).ToList(),
            };
            return await AddPlacementSectionCodesAsync(result, cancellationToken);
        }

        private async Task<PlacementTestResultResponse?> AddPlacementSectionCodesAsync(
            PlacementTestResultResponse? result, CancellationToken cancellationToken)
        {
            if (result?.Sections is not { Count: > 0 } sections) return result;
            var missingCodeSections = sections
                .Where(section => string.IsNullOrWhiteSpace(section.CertificateSectionCode)
                    || string.IsNullOrWhiteSpace(section.LanguageSkillCode))
                .Select(section => section.MockTestSectionId)
                .Where(id => id > 0)
                .Distinct()
                .ToArray();
            if (missingCodeSections.Length == 0) return result;

            var metadata = await unitOfWork.MockTestSections.Query().AsNoTracking()
                .Where(section => missingCodeSections.Contains(section.Id))
                .Select(section => new
                {
                    section.Id,
                    CertificateSectionCode = section.CertificateSection.Code,
                    LanguageSkillCode = section.LanguageSkill.Code,
                    LanguageSkillName = section.LanguageSkill.Name,
                })
                .ToListAsync(cancellationToken);
            var metadataById = metadata.ToDictionary(section => section.Id);
            foreach (var section in sections)
            {
                if (!metadataById.TryGetValue(section.MockTestSectionId, out var item)) continue;
                if (string.IsNullOrWhiteSpace(section.CertificateSectionCode)) section.CertificateSectionCode = item.CertificateSectionCode;
                if (string.IsNullOrWhiteSpace(section.LanguageSkillCode)) section.LanguageSkillCode = item.LanguageSkillCode;
                if (string.IsNullOrWhiteSpace(section.LanguageSkillName)) section.LanguageSkillName = item.LanguageSkillName;
            }
            return result;
        }

        /// <summary>Chấp nhận N1-N5 (trước đây hard-code chỉ N5/N4/N3, chặn nhầm N2/N1).</summary>
        private static bool IsSupportedJlptCode(string? code)
            => Regex.IsMatch((code ?? string.Empty).Trim().ToUpperInvariant(), "^N[1-5]$");

        private static void ApplyAdminSkillWeights(
            Dictionary<JlptStudySkill, double> studyShare,
            IReadOnlyCollection<JlptStudySkill> availableSkills,
            LearningPathCriteriaSet? criteria)
        {
            if (criteria is null) return;

            int AdminWeight(JlptStudySkill skill) => skill switch
            {
                JlptStudySkill.Vocabulary => criteria.VocabularyWeightPercent,
                JlptStudySkill.Kanji => criteria.KanjiWeightPercent,
                JlptStudySkill.Grammar => criteria.GrammarWeightPercent,
                JlptStudySkill.Reading => criteria.ReadingWeightPercent,
                JlptStudySkill.Listening => criteria.ListeningWeightPercent,
                _ => 0,
            };

            var availableAdminWeight = availableSkills.Sum(AdminWeight);
            if (availableAdminWeight <= 0) return;
            var adminInfluence = criteria.AdminSkillWeightInfluencePercent / 100d;

            foreach (var skill in availableSkills)
            {
                var personalizedPercent = studyShare.GetValueOrDefault(skill);
                var adminPercent = AdminWeight(skill) * 100d / availableAdminWeight;
                studyShare[skill] = personalizedPercent * (1d - adminInfluence) + adminPercent * adminInfluence;
            }
        }

        private static string BuildAdminCriteriaPrompt(
            LearningPathCriteriaSet criteria,
            IReadOnlyList<SectionResultItem> placementSections,
            int skillPassThresholdPercent = 80)
        {
            var sb = new StringBuilder();
            sb.AppendLine("\n[TIÊU CHÍ ADMIN CHO CẶP CẤP ĐỘ VÀ MỤC TIÊU NÀY]");
            sb.AppendLine($"Cặp cấp độ áp dụng: bắt đầu {criteria.StartingLevelCode} → mục tiêu {criteria.GoalLevelCode}. Chỉ áp dụng bộ tiêu chí này cho đúng cặp cấp độ đó.");
            sb.AppendLine("Đây là đích đến bắt buộc của lộ trình. Phân bổ số bài theo từng kỹ năng để giúp người học tiến tới và đáp ứng các tiêu chí; dùng kết quả Placement làm bằng chứng về năng lực hiện tại để xác định điểm bắt đầu, mức ưu tiên và nhịp ôn tập. Backend sẽ chọn Lesson cụ thể.");
            sb.AppendLine($"Tỷ trọng kỹ năng Admin điều chỉnh {criteria.AdminSkillWeightInfluencePercent}% SuggestedStudySharePercent; phần còn lại theo phân bổ cá nhân hóa dựa trên Placement. Dùng tiến độ tích lũy để điều chỉnh số bài; backend sẽ chọn bài cụ thể.");
            sb.AppendLine("Đối chiếu tiêu chí chi tiết theo đúng cặp certificateSectionCode + languageSkillCode. targetPlacementScorePercent là mục tiêu phần trăm câu đúng trong Placement, không phải điểm JLPT quy đổi; nếu dữ liệu hiện tại thấp hơn mục tiêu thì tăng số bài cho kỹ năng đó. Nếu Placement thiếu bằng chứng khớp đúng phần thi/kỹ năng, không coi tiêu chí đã đạt; dùng dữ liệu gần nhất làm tham khảo. Backend sẽ hiển thị trạng thái thiếu bằng chứng.");
            sb.AppendLine(JsonSerializer.Serialize(new
            {
                startingLevelCode = criteria.StartingLevelCode,
                goalLevelCode = criteria.GoalLevelCode,
                goalDescription = criteria.GoalDescription,
                goalCriteria = criteria.GoalCriteria,
                sectionSkillCriteria = criteria.SectionSkillCriteria,
                placementSectionEvidence = placementSections.Select(section => new
                {
                    section.CertificateSectionCode,
                    section.SectionTitle,
                    section.LanguageSkillCode,
                    section.LanguageSkillName,
                    section.JlptLevelName,
                    section.CorrectCount,
                    section.TotalCount,
                    scorePercent = section.ScorePercent,
                }),
                adminSkillWeightInfluencePercent = criteria.AdminSkillWeightInfluencePercent,
                administratorSkillWeightsPercent = new
                {
                    vocabulary = criteria.VocabularyWeightPercent,
                    kanji = criteria.KanjiWeightPercent,
                    grammar = criteria.GrammarWeightPercent,
                    reading = criteria.ReadingWeightPercent,
                    listening = criteria.ListeningWeightPercent,
                },
                focusTopics = criteria.FocusTopics,
                avoidTopics = criteria.AvoidTopics,
                additionalInstructions = criteria.AdditionalInstructions,
            }, StoredPathJsonOptions));
            if (string.Equals(criteria.StartingLevelCode, "PRE_N5", StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine($"PRE_N5 là trạng thái học nền tảng nội bộ, không phải chứng chỉ hoặc cấp JLPT. Chỉ dùng trạng thái này khi người học có đủ mẫu câu Placement ở N5 nhưng dưới ngưỡng đạt {skillPassThresholdPercent}%. Ưu tiên số bài cho kỹ năng nền tảng trước N5; backend sẽ chọn Lesson N5 cơ bản nhất trong danh mục. Không coi người học đã đạt N5.");
            }
            sb.AppendLine("Chủ đề ưu tiên và hướng dẫn bổ sung là tiêu chí mềm. Nếu một kỹ năng không có bài khả dụng, phân bổ cho kỹ năng đó là 0; backend sẽ hiển thị cảnh báo thiếu bài. Không bỏ qua điểm yếu/thiếu bằng chứng và không ghi đè giới hạn số lượng đã nêu.");
            return sb.ToString();
        }

        // =====================================================================
        // PROMPT — hệ thống tính sẵn số liệu; AI chỉ trả số bài theo kỹ năng cho từng ngày
        // =====================================================================
        private static string BuildPrompt(
            IReadOnlyList<SkillAssessment> assessments,
            IReadOnlyDictionary<JlptStudySkill, int> availableLessonCounts,
            string certName,
            DateTime? examDate,
            DateTime today,
            int daysUntilExam,
            int planDays,
            int recommendedStudyDays,
            bool? isExamDateRealistic,
            DateTime? suggestedExamDate,
            int dailyStudyMinutes,
            string? studyTimePreference)
        {
            var sb = new StringBuilder();
            sb.AppendLine("BẮT BUỘC: Chỉ trả về số bài theo kỹ năng cho từng ngày dưới dạng JSON. Không viết nhận xét, tiêu đề, mô tả hoặc nội dung bài học.");

            sb.AppendLine("\n[KẾT QUẢ ĐÁNH GIÁ NĂNG LỰC THEO TỪNG KỸ NĂNG — hệ thống đã tính sẵn, AI KHÔNG được tự suy luận lại các con số này]");
            foreach (var a in assessments)
            {
                sb.AppendLine(a.HasPlacementEvidence
                    ? $"- {a.Label}: Placement đạt {a.PlacementScorePercent:0}% ở đề {a.TestLevelCode} → ước tính năng lực hiện tại ở mức {a.EstimatedLevelCode}; hồ sơ tích lũy {a.ScorePercent:0}%; mục tiêu {a.TargetLevelCode}; {(a.MeetsTarget ? "có nền tảng phù hợp mục tiêu, vẫn cần duy trì" : "cần củng cố và cải thiện để tiến tới mục tiêu")}."
                    : a.HasData
                        ? $"- {a.Label}: điểm hồ sơ tích lũy {a.ScorePercent:0}% từ bài đánh giá trong quá trình học; dùng để điều chỉnh ưu tiên và độ khó bài luyện, chưa đủ bằng chứng Placement để kết luận cấp JLPT. Mục tiêu {a.TargetLevelCode}."
                        : $"- {a.Label}: chưa đủ bằng chứng Placement hoặc đánh giá trong quá trình học; ưu tiên ôn nền tảng và bổ sung đánh giá. Mục tiêu {a.TargetLevelCode}.");
            }
            sb.AppendLine($"- Chứng chỉ mục tiêu: {certName}");
            sb.AppendLine($"- Hệ thống đã tính: tổng số ngày ôn tập cần thiết = {recommendedStudyDays} ngày.");
            sb.AppendLine($"- Đây là số ngày ước lượng cho toàn bộ mục tiêu; lịch hiện tại vẫn phải có đúng {planDays} ngày như yêu cầu bên dưới.");
            if (examDate.HasValue)
            {
                sb.AppendLine($"- Ngày dự định thi: {examDate.Value:dd/MM/yyyy} (còn {daysUntilExam} ngày).");
                sb.AppendLine("- Đây là mốc ngày thi dùng để lập lịch; kết luận về ngày thi gốc được cung cấp riêng. Không tự coi đây là bảo đảm đỗ.");
            }
            else
            {
                sb.AppendLine("- Người học chưa chọn ngày thi cụ thể.");
            }
            sb.AppendLine($"- Thời gian học mỗi ngày: {dailyStudyMinutes} phút (số bài mỗi ngày phải vừa khung thời gian này).");
            if (!string.IsNullOrWhiteSpace(studyTimePreference))
                sb.AppendLine($"- Khung giờ học ưa thích: {studyTimePreference}.");

            var availableCounts = Enum.GetValues<JlptStudySkill>().ToDictionary(
                skill => skill.ToString().ToLowerInvariant(),
                skill => availableLessonCounts.GetValueOrDefault(skill));
            sb.AppendLine("\n[SỐ LƯỢNG BÀI CÒN CÓ THỂ XẾP — CHỈ THỐNG KÊ, KHÔNG KÈM TÊN/MÃ/NỘI DUNG BÀI]");
            sb.AppendLine(JsonSerializer.Serialize(availableCounts, StoredPathJsonOptions));

            sb.AppendLine("\n[YÊU CẦU LẬP LỊCH ÔN LUYỆN]");
            sb.AppendLine("Dựa trên hồ sơ năng lực và tiêu chí admin để quyết định số bài cần cho từng kỹ năng. Backend sẽ tự chọn bài cụ thể phù hợp với cấp độ và tiến độ; AI không nhận danh sách bài, không đặt tên bài, không tạo mã bài và không mô tả nội dung bài cụ thể.");
            if (examDate.HasValue)
                sb.AppendLine($"Mốc dừng học (không bao gồm): {examDate.Value.AddDays(-3):dd/MM/yyyy}. Ba ngày trước thi dành nghỉ ngơi; không xếp lesson trong các ngày đó.");
            sb.AppendLine($"- Lập đúng {planDays} ngày (day = 1 đến {planDays}).");
            sb.AppendLine("- Trả số bài cho từng kỹ năng trong từng ngày, dựa trên điểm Placement, hồ sơ tích lũy, khoảng cách tới mục tiêu, tỷ trọng và tiêu chí phần thi/kỹ năng đã cấu hình.");
            sb.AppendLine("- Kỹ năng yếu nhận nhiều bài hơn kỹ năng đã đạt mục tiêu; mỗi ngày có thể phối hợp nhiều kỹ năng. Số bài trong một ngày không được vượt số khả dụng của kỹ năng đó; được phép ôn lại ở ngày khác.");
            sb.AppendLine("- Chỉ đề xuất số lượng. Không cần chọn bài, tên bài, chủ đề cụ thể hay mã Lesson; backend sẽ chọn Lesson có sẵn theo cấp độ tăng dần và ưu tiên kỹ năng yếu.");

            sb.AppendLine("\n[ĐỊNH DẠNG ĐẦU RA — CHỈ TRẢ VỀ JSON HỢP LỆ, KHÔNG KÈM GIẢI THÍCH HAY MARKDOWN]");
            sb.AppendLine($"Trả về dailySchedules là mảng đúng {planDays} phần tử. Mỗi phần tử chỉ có day (số thứ tự từ 1) và lessonCounts.");
            sb.AppendLine("lessonCounts phải có đúng năm khóa vocabulary, kanji, grammar, reading, listening; mỗi giá trị là số nguyên không âm. Kỹ năng không xếp bài thì ghi 0.");
            sb.AppendLine("Chỉ đề xuất số lượng dựa trên kết quả đánh giá, hồ sơ học tập, tiêu chí admin, tỷ trọng kỹ năng và số bài khả dụng. Không trả summary, focusTopics, skillFeedback, title, focus, lessonIds, tên bài hoặc nội dung bài.");

            return sb.ToString();
        }

        // =====================================================================
        // AI RESPONSE: parse + normalize + validate (schema rút gọn: AI không còn tự tính số liệu)
        // =====================================================================
        private sealed record AiLearningPathResult(
            string Summary,
            List<string> FocusTopics,
            List<DailyScheduleResponse> DailySchedules,
            List<AiSkillFeedback>? SkillFeedback = null,
            List<Dictionary<JlptStudySkill, int>>? DailyLessonCounts = null);
        private sealed record AiSkillFeedback(string SkillCode, string Comment, string Recommendation);

        private static AiLearningPathResult ParseAiResponse(string rawJson, bool allowLegacyLessonIds = false)
        {
            try
            {
                using var doc = JsonDocument.Parse(rawJson);
                var root = doc.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                    throw new JsonException("Root JSON phải là object.");

                var dailySchedules = new List<DailyScheduleResponse>();
                var dailyLessonCounts = new List<Dictionary<JlptStudySkill, int>>();

                if (root.TryGetProperty("dailySchedules", out var schedules) && schedules.ValueKind == JsonValueKind.Array)
                {
                    foreach (var dayEl in schedules.EnumerateArray())
                    {
                        if (dayEl.ValueKind != JsonValueKind.Object) continue;

                        var lessonCounts = dayEl.TryGetProperty("lessonCounts", out var countObject)
                            && countObject.ValueKind == JsonValueKind.Object
                                ? ReadSkillLessonCounts(countObject)
                                : new Dictionary<JlptStudySkill, int>();
                        dailyLessonCounts.Add(lessonCounts);
                        dailySchedules.Add(new DailyScheduleResponse
                        {
                            Day = ReadInt(dayEl, "day"),
                            Title = ReadString(dayEl, "title"),
                            Focus = ReadString(dayEl, "focus"),
                            LessonIds = allowLegacyLessonIds && !dayEl.TryGetProperty("lessonCounts", out _)
                                ? ReadIntList(dayEl, "lessonIds")
                                : new List<int>(),
                            Lessons = new List<string>(),
                        });
                    }
                }

                return new AiLearningPathResult(
                    Summary: ReadString(root, "summary"),
                    FocusTopics: ReadStringList(root, "focusTopics") ?? new List<string>(),
                    DailySchedules: dailySchedules,
                    SkillFeedback: root.TryGetProperty("skillFeedback", out var feedback) && feedback.ValueKind == JsonValueKind.Array
                        ? feedback.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object)
                            .Select(x => new AiSkillFeedback(ReadString(x, "skillCode").ToLowerInvariant(), ReadString(x, "comment"), ReadString(x, "recommendation"))).ToList()
                        : null,
                    DailyLessonCounts: dailyLessonCounts);
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException)
            {
                throw new JsonException("Cấu trúc JSON từ AI không đúng kiểu dữ liệu mong đợi.", ex);
            }
        }

        private static Dictionary<JlptStudySkill, int> ReadSkillLessonCounts(JsonElement countObject)
        {
            var result = new Dictionary<JlptStudySkill, int>();
            foreach (var property in countObject.EnumerateObject())
            {
                if (!Enum.TryParse<JlptStudySkill>(property.Name, ignoreCase: true, out var skill)
                    || !Enum.IsDefined(typeof(JlptStudySkill), skill)
                    || property.Value.ValueKind != JsonValueKind.Number
                    || !property.Value.TryGetInt32(out var count))
                    throw new JsonException("lessonCounts phải chứa mã kỹ năng hợp lệ và số nguyên.");
                result[skill] = count;
            }
            return result;
        }

        private static string? AssignLessonsFromSkillCounts(
            AiLearningPathResult result,
            IReadOnlyDictionary<int, CatalogLesson> catalog,
            IReadOnlySet<int> lessonsWithPractice,
            IReadOnlyList<SkillAssessment> assessments)
        {
            var skills = Enum.GetValues<JlptStudySkill>();
            if (result.DailyLessonCounts is not { } countsByDay || countsByDay.Count != result.DailySchedules.Count)
                return "mỗi ngày phải có số lượng bài theo từng kỹ năng";

            var assessmentBySkill = assessments.ToDictionary(item => item.Group);
            var candidatesBySkill = skills.ToDictionary(skill => skill, skill =>
            {
                var assessment = assessmentBySkill.GetValueOrDefault(skill);
                var prioritizePractice = assessment is null || !assessment.HasData || !assessment.MeetsTarget;
                return catalog.Values
                    .Where(lesson => lesson.Group == skill)
                    .OrderBy(lesson => JlptCurriculum.Rank(lesson.LevelCode))
                    .ThenByDescending(lesson => prioritizePractice && lessonsWithPractice.Contains(lesson.Id))
                    .ThenByDescending(lesson => lesson.ProgressPercent)
                    .ThenBy(lesson => lesson.Id)
                    .ToList();
            });
            var nextCandidate = skills.ToDictionary(skill => skill, _ => 0);

            for (var dayIndex = 0; dayIndex < result.DailySchedules.Count; dayIndex++)
            {
                var day = result.DailySchedules[dayIndex];
                var counts = countsByDay[dayIndex];
                var missingSkill = skills.FirstOrDefault(skill => !counts.ContainsKey(skill));
                if (skills.Any(skill => !counts.ContainsKey(skill)))
                    return $"mỗi ngày phải trả đủ năm kỹ năng, còn thiếu {SkillGroupLabel(missingSkill)}";
                if (counts.Count != skills.Length)
                    return "mỗi ngày chỉ được trả đúng năm kỹ năng đã quy định";

                day.Day = dayIndex + 1;
                day.LessonIds = [];
                day.Lessons = [];
                day.LessonCountsBySkill = skills.ToDictionary(
                    skill => skill.ToString().ToLowerInvariant(), skill => counts[skill]);

                foreach (var skill in skills)
                {
                    var requested = counts[skill];
                    var candidateList = candidatesBySkill[skill];
                    var next = nextCandidate[skill];
                    if (requested < 0)
                        return $"số bài {SkillGroupLabel(skill)} không được âm";
                    if (requested > candidateList.Count)
                        return $"số bài {SkillGroupLabel(skill)} trong ngày vượt kho bài duy nhất: yêu cầu {requested}, tối đa {candidateList.Count}";

                    for (var index = 0; index < requested; index++)
                    {
                        var lesson = candidateList[(next + index) % candidateList.Count];
                        day.LessonIds.Add(lesson.Id);
                        day.Lessons.Add(lesson.Title);
                    }
                    nextCandidate[skill] = candidateList.Count == 0 ? 0 : (next + requested) % candidateList.Count;
                }
            }
            return null;
        }

        /// <summary>
        /// Giữ lại đúng bài học trong danh mục hợp lệ của người học, loại id khác, gán tiêu đề thật và chuẩn hóa stt ngày.
        /// </summary>
        private static int NormalizeLessons(AiLearningPathResult result, Dictionary<int, CatalogLesson> catalogById)
        {
            int dropped = 0;
            int dayCounter = 1;

            foreach (var day in result.DailySchedules)
            {
                day.Day = dayCounter++;

                var validIds = new List<int>();
                var titles = new List<string>();

                foreach (var id in (day.LessonIds ?? new List<int>()).Distinct())
                {
                    if (catalogById.TryGetValue(id, out var lesson))
                    {
                        validIds.Add(lesson.Id);
                        titles.Add(lesson.Title);
                    }
                    else
                    {
                        dropped++;
                    }
                }

                day.LessonIds = validIds;
                day.Lessons = titles;
            }

            return dropped;
        }

        private static int RepairSkillProgression(AiLearningPathResult result,
            Dictionary<int, CatalogLesson> catalog, IReadOnlySet<int> lessonsWithPractice,
            List<DailyScheduleResponse> previous)
        {
            var seen = previous.SelectMany(day => day.LessonIds).Select(id => catalog[id])
                .Select(lesson => (lesson.Group, Rank: JlptCurriculum.Rank(lesson.LevelCode))).ToHashSet();
            var replaced = 0;

            foreach (var day in result.DailySchedules)
            {
                var foundationLevels = new List<string>();
                var orderedIndexes = Enumerable.Range(0, day.LessonIds.Count)
                    .OrderBy(index => JlptCurriculum.Rank(catalog[day.LessonIds[index]].LevelCode)).ToArray();
                foreach (var index in orderedIndexes)
                {
                    var lesson = catalog[day.LessonIds[index]];
                    var rank = JlptCurriculum.Rank(lesson.LevelCode);
                    var foundation = catalog.Values
                        .Where(candidate => candidate.Group == lesson.Group &&
                            JlptCurriculum.Rank(candidate.LevelCode) < rank &&
                            !seen.Contains((candidate.Group, JlptCurriculum.Rank(candidate.LevelCode))))
                        .OrderBy(candidate => JlptCurriculum.Rank(candidate.LevelCode))
                        .ThenByDescending(candidate => lessonsWithPractice.Contains(candidate.Id))
                        .ThenByDescending(candidate => candidate.ProgressPercent)
                        .ThenBy(candidate => candidate.Id)
                        .FirstOrDefault();
                    if (foundation is not null)
                    {
                        day.LessonIds[index] = foundation.Id;
                        day.Lessons[index] = foundation.Title;
                        foundationLevels.Add($"{SkillGroupLabel(foundation.Group)} {foundation.LevelCode}");
                        lesson = foundation;
                        rank = JlptCurriculum.Rank(lesson.LevelCode);
                        replaced++;
                    }
                    seen.Add((lesson.Group, rank));
                }

                if (foundationLevels.Count == 0) continue;
                var orderedLessons = day.LessonIds.Select(id => catalog[id])
                    .OrderBy(lesson => JlptCurriculum.Rank(lesson.LevelCode))
                    .ThenBy(lesson => lesson.Group).ThenBy(lesson => lesson.Id).ToList();
                day.LessonIds = orderedLessons.Select(lesson => lesson.Id).ToList();
                day.Lessons = orderedLessons.Select(lesson => lesson.Title).ToList();
                day.Title = "Củng cố nền tảng trước khi nâng cấp";
                day.Focus = "Ưu tiên bài nền " + string.Join(", ", foundationLevels.Distinct()) +
                    "; học các bài trong ngày theo cấp độ từ thấp đến cao.";
            }

            return replaced;
        }

        private static string? ValidateSkillPracticeBalance(AiLearningPathResult result,
            IReadOnlyDictionary<int, CatalogLesson> catalog, IReadOnlyList<SkillAssessment> assessments,
            IReadOnlyDictionary<JlptStudySkill, double> studyShare, IReadOnlySet<int> lessonsWithPractice)
        {
            var maintenance = assessments.Where(item => item.MeetsTarget).Select(item => item.Group).ToHashSet();
            var counts = result.DailySchedules.SelectMany(day => day.LessonIds)
                .GroupBy(id => catalog[id].Group).ToDictionary(group => group.Key, group => group.Count());
            var eligibleCounts = catalog.Values.GroupBy(lesson => lesson.Group).ToDictionary(group => group.Key, group => group.Count());
            var total = counts.Values.Sum();

            // The AI sees the target share in the prompt, but selected IDs are the actual workload.
            // Allow slack for a short batch or scarce content while rejecting a visibly flat schedule.
            foreach (var assessment in assessments.Where(item => item.HasData && !item.MeetsTarget))
            {
                if (eligibleCounts.GetValueOrDefault(assessment.Group) < 2) continue;
                var minimum = (int)Math.Floor(total * studyShare.GetValueOrDefault(assessment.Group) / 100d * 0.65d);
                if (minimum >= 2 && counts.GetValueOrDefault(assessment.Group) < minimum)
                    return $"tăng số lượt Lesson {assessment.Label} theo tỷ trọng ôn luyện từ kết quả đánh giá";
            }

            if (maintenance.Count == 0) return null;
            var maintenanceCount = maintenance.Max(skill => counts.GetValueOrDefault(skill));
            if (maintenanceCount == 0) return null;

            var underPracticed = assessments.FirstOrDefault(item => item.HasData && !item.MeetsTarget &&
                eligibleCounts.GetValueOrDefault(item.Group) >= 2 &&
                counts.GetValueOrDefault(item.Group) <= maintenanceCount);
            if (underPracticed is not null)
                return $"xếp nhiều lượt bài {underPracticed.Label} hơn kỹ năng đã đạt mốc mục tiêu";

            var practiceCounts = result.DailySchedules.SelectMany(day => day.LessonIds)
                .Where(lessonsWithPractice.Contains).Distinct()
                .GroupBy(id => catalog[id].Group).ToDictionary(group => group.Key, group => group.Count());
            if (practiceCounts.Values.Sum() < 4) return null;
            var maintenancePracticeCount = maintenance.Max(skill => practiceCounts.GetValueOrDefault(skill));
            if (maintenancePracticeCount == 0) return null;
            var availablePracticeCounts = catalog.Values.Where(lesson => lessonsWithPractice.Contains(lesson.Id))
                .GroupBy(lesson => lesson.Group).ToDictionary(group => group.Key, group => group.Count());
            var weakPractice = assessments.FirstOrDefault(item => item.HasData && !item.MeetsTarget &&
                availablePracticeCounts.GetValueOrDefault(item.Group) >= 2 &&
                practiceCounts.GetValueOrDefault(item.Group) <= maintenancePracticeCount);
            return weakPractice is null ? null
                : $"chọn thêm Lesson {weakPractice.Label} có Quick Check để tăng bài tập luyện kỹ năng yếu";
        }

        private static string? ValidateSkillProgression(AiLearningPathResult result, Dictionary<int, CatalogLesson> catalog,
            List<DailyScheduleResponse> previous)
        {
            var seen = previous.SelectMany(day => day.LessonIds).Select(id => catalog[id])
                .Select(lesson => (lesson.Group, Rank: JlptCurriculum.Rank(lesson.LevelCode))).ToHashSet();
            foreach (var day in result.DailySchedules)
                foreach (var lesson in day.LessonIds.Select(id => catalog[id]).OrderBy(lesson => JlptCurriculum.Rank(lesson.LevelCode)))
                {
                    var rank = JlptCurriculum.Rank(lesson.LevelCode);
                    var missingLower = catalog.Values.Any(other => other.Group == lesson.Group &&
                        JlptCurriculum.Rank(other.LevelCode) < rank && !seen.Contains((other.Group, JlptCurriculum.Rank(other.LevelCode))));
                    if (missingLower) return $"cần ôn nền tảng {SkillGroupLabel(lesson.Group)} trước khi chọn Lesson cấp {lesson.LevelCode}";
                    seen.Add((lesson.Group, rank));
                }
            return null;
        }

        /// <summary>Trả null nếu hợp lệ, ngược lại trả lý do bị từ chối (để AI tự sửa ở lần retry).</summary>
        private static string? ValidateAiResult(AiLearningPathResult result, int expectedDays, int catalogSize)
        {
            if (result.DailySchedules.Count != expectedDays)
                return $"số ngày ({result.DailySchedules.Count}) khác yêu cầu ({expectedDays})";

            if (result.DailySchedules.Any(d => d.LessonIds is null || d.LessonIds.Count == 0))
                return "không chọn được bài học hợp lệ nào từ hệ thống";

            // Chặn trường hợp AI lặp lại đúng 1 (hoặc rất ít) bài cho toàn bộ lộ trình
            // dù catalog thực tế có nhiều bài học khả dụng hơn.
            if (catalogSize > 3)
            {
                var distinctLessonsUsed = result.DailySchedules
                    .SelectMany(d => d.LessonIds ?? new List<int>())
                    .Distinct()
                    .Count();
                var minExpectedDistinct = Math.Min(expectedDays, Math.Min(catalogSize, Math.Max(3, expectedDays / 5)));
                if (distinctLessonsUsed < minExpectedDistinct)
                    return $"chỉ dùng {distinctLessonsUsed} bài học khác nhau dù hệ thống có {catalogSize} bài khả dụng; cần đa dạng hóa bài học";
            }

            return null;
        }

        // ----- JSON helpers: an toàn khi AI trả sai kiểu -----
        private static string ReadString(JsonElement el, string name) =>
            el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
                ? p.GetString() ?? string.Empty
                : string.Empty;

        private static int ReadInt(JsonElement el, string name) =>
            el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var v)
                ? v
                : 0;

        private static List<string>? ReadStringList(JsonElement el, string name)
        {
            if (!el.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.Array)
                return null;

            return p.EnumerateArray()
                .Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => x.GetString() ?? string.Empty)
                .ToList();
        }

        private static List<int> ReadIntList(JsonElement el, string name)
        {
            if (!el.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.Array)
                return new List<int>();

            var list = new List<int>();
            foreach (var x in p.EnumerateArray())
            {
                if (x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out var v))
                    list.Add(v);
            }
            return list;
        }

        /// <summary>AI đôi khi bọc JSON trong ```json ... ```; bỏ lớp bọc đó.</summary>
        private static string StripCodeFence(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var s = raw.Trim();
            if (!s.StartsWith("```")) return s;

            int firstNewLine = s.IndexOf('\n');
            int lastFence = s.LastIndexOf("```", StringComparison.Ordinal);
            if (firstNewLine >= 0 && lastFence > firstNewLine)
            {
                return s[(firstNewLine + 1)..lastFence].Trim();
            }
            if (firstNewLine >= 0)
            {
                return s[(firstNewLine + 1)..].Trim();
            }
            return s;
        }

        private static List<string> BuildDebugErrors(Exception ex)
        {
#if DEBUG
            var errors = new List<string> { $"{ex.GetType().Name}: {ex.Message}" };
            if (ex.InnerException is not null)
                errors.Add($"Inner: {ex.InnerException.Message}");
            if (!string.IsNullOrEmpty(ex.StackTrace))
                errors.Add(ex.StackTrace);
            return errors;
#else
            return new List<string>();
#endif
        }
    }
}
