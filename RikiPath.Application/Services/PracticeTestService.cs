using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.MockTests;
using RikiPath.Application.Requests.PlacementTests;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MockTests;
using RikiPath.Application.Responses.PlacementTests;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Net;
using System.Text.Json;

namespace RikiPath.Application.Services
{
    public static class BusinessDateHelper
    {
        public static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

        public static DateTime EnsureUtc(DateTime value)
            => value.Kind switch
            {
                DateTimeKind.Utc => value,
                DateTimeKind.Local => value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            };

        public static DateTime GetVietnamToday(DateTime utcNow)
            => DateTime.SpecifyKind((EnsureUtc(utcNow) + VietnamOffset).Date, DateTimeKind.Unspecified);

        public static DateTime NormalizeExamDate(DateTime value)
        {
            if (value.TimeOfDay == TimeSpan.Zero)
            {
                return DateTime.SpecifyKind(value.Date, DateTimeKind.Unspecified);
            }

            return value.Kind switch
            {
                DateTimeKind.Utc => DateTime.SpecifyKind((value + VietnamOffset).Date, DateTimeKind.Unspecified),
                DateTimeKind.Local => DateTime.SpecifyKind((value.ToUniversalTime() + VietnamOffset).Date, DateTimeKind.Unspecified),
                _ => DateTime.SpecifyKind(value.Date, DateTimeKind.Unspecified),
            };
        }

        public const string InvalidJlptExamMonthCode = "JLPT_EXAM_MONTH_INVALID";
        public const string InvalidJlptExamMonthMessage = "Ngày dự định thi JLPT phải nằm trong tháng 7 hoặc tháng 12.";

        public static bool IsJlptExamMonth(DateTime date) => NormalizeExamDate(date).Month is 7 or 12;
        public static bool IsJlptExamDate(DateTime date)
        {
            var day = NormalizeExamDate(date);
            return IsJlptExamMonth(day) && day.Day <= 7 && day.DayOfWeek == DayOfWeek.Sunday;
        }

        public static int GetDaysUntilExam(DateTime targetExamDate, DateTime utcNow)
            => (NormalizeExamDate(targetExamDate) - GetVietnamToday(utcNow)).Days;

        public static bool IsFutureExamDate(DateTime? targetExamDate, DateTime utcNow)
            => targetExamDate.HasValue && GetDaysUntilExam(targetExamDate.Value, utcNow) >= 1;
    }

    public partial class PracticeTestService(
        IUnitOfWork unitOfWork,
        IClaimService claimService,
        IMentorGroupPolicyService? groupPolicies = null,
        IMockTestService? legacyMockTestService = null,
        IPlacementAssessmentConfigService? placementConfigService = null) : IPracticeTestService
    {
        public const string AttemptTypePlacement = "placement";
        public const string QuestionTypeKanjiHandwriting = "KanjiHandwriting";
        public const string QuestionTypeSpeakingPrompt = "SpeakingPrompt";
        // Published option IDs are positive. This choice is only emitted for Placement.
        private const int NotStudiedOptionId = 0;
        private const string NotStudiedResponseJson = "{\"kind\":\"not_studied\"}";
        public const string StatusInProgress = "inProgress";
        public const string StatusCompleted = "completed";

        public const string ErrorBankNotReady = "PLACEMENT_BANK_NOT_READY";
        public const string ErrorAttemptNotFound = "PLACEMENT_ATTEMPT_NOT_FOUND";
        public const string ErrorAttemptExpired = "PLACEMENT_ATTEMPT_EXPIRED";
        public const string ErrorAttemptReplaced = "PLACEMENT_ATTEMPT_REPLACED";
        public const string ErrorAnswerInvalid = "PLACEMENT_ANSWER_INVALID";
        public const string ErrorAttemptNotReady = "PLACEMENT_ATTEMPT_NOT_READY";
        public const string ErrorAttemptNotCompleted = "PLACEMENT_ATTEMPT_NOT_COMPLETED";
        public const string ErrorPlacementDetailUnavailable = "PLACEMENT_DETAIL_UNAVAILABLE";

        private const int PlacementTimeLimitMinutes = 30;
        private const int PlacementVocabularyQuestions = 10;
        private const int PlacementKanjiQuestions = 6;
        private const int PlacementGrammarQuestions = 10;
        private const int PlacementReadingPassages = 2;
        private const int PlacementReadingQuestionsPerPassage = 3;
        private const int PlacementListeningQuestions = 6;
        private const int UnlimitedPlacementAttempts = 9999;
        private const string NotFoundAttemptMessage = "Không tìm thấy lượt làm bài đánh giá năng lực.";

        private static readonly JsonSerializerOptions SnapshotJsonOptions = new(JsonSerializerDefaults.Web);
        private static readonly ConcurrentDictionary<int, SemaphoreSlim> UserStartLocks = new();
        private static readonly ConcurrentDictionary<int, SemaphoreSlim> AttemptSubmitLocks = new();

        public Func<DateTime> UtcNowProvider { get; init; } = static () => DateTime.UtcNow;

        public Task<ApiResponse<PlacementTestStatusResponse>> GetStatusAsync(
            CancellationToken cancellationToken = default)
            => GetStatusAsync(null, null, cancellationToken);

        public async Task<ApiResponse<PlacementTestStatusResponse>> GetStatusAsync(
            int? assessmentLevelId,
            string? assessmentMode,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var user = await unitOfWork.UserAccounts.GetWithLearningGoalAsync(userId, cancellationToken);
                if (user is null)
                {
                    return ApiResponse<PlacementTestStatusResponse>.NotFound("Không tìm thấy người dùng.");
                }

                var serverNow = EnsureUtc(UtcNowProvider());
                var placementAttempts = await LoadUserPlacementAttemptsAsync(userId, cancellationToken);

                var goalId = GetAdaptiveGoalId(user);
                var hasConfirmedGoal = goalId.HasValue && user.DailyStudyMinutes > 0 && user.DailyStudyMinutes <= 1440;

                string? goalLevelName = user.TargetCertificateLevel?.Code;
                if (user.TargetCertificateLevelId.HasValue && string.IsNullOrWhiteSpace(goalLevelName))
                {
                    var targetLevel = await unitOfWork.CertificateLevels.GetByIdAsync(
                        user.TargetCertificateLevelId.Value,
                        cancellationToken);
                    goalLevelName = targetLevel?.Code;
                }

                // Resolve assessment scope independently of Learning Goal.
                int? scopeLevelId = null;
                string? scopeLevelCode = null;
                const string effectiveMode = "TARGETED";

                if (assessmentLevelId is int requestedLevelId)
                {
                    var requestedLevel = await unitOfWork.CertificateLevels.GetByIdAsync(
                        requestedLevelId, cancellationToken);
                    if (requestedLevel is null || requestedLevel.IsDeleted || !IsSupportedAssessmentLevelCode(requestedLevel.Code))
                        return ApiResponse<PlacementTestStatusResponse>.Fail(
                            "Cấp độ đánh giá không hợp lệ. Hệ thống hiện hỗ trợ JLPT (N5–N2), Kanken (10-kyu–5-kyu) và JSST (LV1-3–LV9-10).",
                            HttpStatusCode.BadRequest, errorCode: "STUDY_LEVEL_UNSUPPORTED");
                    scopeLevelId = requestedLevel.Id;
                    scopeLevelCode = NormalizeLevelCode(requestedLevel.Code);
                }
                else if (goalId is int existingGoalId)
                {
                    scopeLevelId = existingGoalId;
                    scopeLevelCode = NormalizeLevelCode(goalLevelName);
                }

                var activeEntry = FindCanonicalActiveAttempt(placementAttempts, serverNow, scopeLevelId)
                    ?? FindCanonicalActiveAttempt(placementAttempts, serverNow, preferredScopeId: null, anyScope: true);
                var activeAttempt = activeEntry?.Attempt;
                var activeSnapshot = activeEntry?.Snapshot;

                var compatibility = EvaluatePlacementCompatibility(placementAttempts, goalId, goalLevelName);
                var displayAttempt = compatibility.CompatibleAttempt ?? compatibility.LatestAttempt;
                var displayResult = compatibility.CompatibleResult ?? compatibility.LatestResult;

                var allowance = await GetAttemptAllowanceAsync(userId, scopeLevelId, serverNow, cancellationToken);
                var scopeAttempts = await GetScopeCompletedAttemptsAsync(userId, scopeLevelId, cancellationToken);
                var availableLevelIds = await GetAvailableAssessmentLevelIdsAsync(cancellationToken);
                var effectiveConfig = await ResolvePlacementConfigAsync(scopeLevelId, cancellationToken);

                int? assessedLevelId = displayResult is { AssessedJlptLevelId: > 0 }
                    ? displayResult.AssessedJlptLevelId
                    : user.AssessedCertificateLevelId;
                string? assessedLevelName = !string.IsNullOrWhiteSpace(displayResult?.AssessedJlptLevelName)
                    ? displayResult!.AssessedJlptLevelName
                    : user.AssessedCertificateLevel?.Code;
                int? recommendedLevelId = displayResult?.RecommendedTargetJlptLevelId;
                string? recommendedLevelName = displayResult?.RecommendedTargetJlptLevelName;

                int? latestAssessmentLevelId = displayResult?.AssessmentTargetLevelId;
                string? latestAssessmentLevelName = displayResult?.ScreeningLevelName
                    ?? (displayResult?.AssessmentTargetLevelId is int aid
                        ? displayResult.LevelBreakdowns.FirstOrDefault(b => b.JlptLevelId == aid)?.JlptLevelName
                        : null);

                int? activeScopeLevelId = activeSnapshot?.AssessmentTargetLevelId;
                string? activeScopeLevelName = activeScopeLevelId is int activeLvlId
                    ? activeSnapshot?.CatalogLevels.FirstOrDefault(l => l.JlptLevelId == activeLvlId)?.JlptLevelName
                    : null;

                var hasValidCompleted = compatibility.Status == "COMPATIBLE"
                    || (!hasConfirmedGoal && compatibility.HasAnyCompletedPlacement);

                string? cannotStartReason = null;
                if (activeAttempt is not null)
                    cannotStartReason = "ACTIVE_ATTEMPT_EXISTS";
                else if (allowance.PendingSubmissionAttemptId.HasValue)
                    cannotStartReason = "PENDING_SUBMISSION";

                var canStart = cannotStartReason is null;
                var isReadyForLearningPath = hasConfirmedGoal && compatibility.Status == "COMPATIBLE";

                var decision = hasValidCompleted
                    ? "COMPLETED"
                    : hasConfirmedGoal && user.PlacementDecision == PlacementDecision.Skipped
                        ? "SKIPPED"
                        : "NOT_TAKEN";

                return ApiResponse<PlacementTestStatusResponse>.Success(new PlacementTestStatusResponse
                {
                    AttemptType = AttemptTypePlacement,
                    PlacementDecision = decision,
                    HasActiveAttempt = activeAttempt is not null,
                    AttemptAllowance = allowance,
                    CompletedAttempts = scopeAttempts,
                    QuotaInitialized = true,
                    CanStartNewAttempt = canStart,
                    CannotStartReason = cannotStartReason,
                    AssessmentMode = effectiveMode,
                    IsGoalConfirmed = hasConfirmedGoal,
                    LatestAssessmentLevelId = latestAssessmentLevelId,
                    LatestAssessmentLevelName = latestAssessmentLevelName,
                    LatestAssessmentIsComprehensive = displayResult?.IsComprehensiveAssessment ?? false,
                    PlacementCompatibilityStatus = compatibility.Status,
                    PlacementCompatibilityReason = compatibility.Reason,
                    AvailableAssessmentLevelIds = availableLevelIds,
                    ActiveAttemptId = activeAttempt?.Id,
                    ActiveAttemptAssessmentLevelId = activeScopeLevelId,
                    ActiveAttemptAssessmentLevelName = activeScopeLevelName,
                    ActiveAttemptIsComprehensive = activeSnapshot?.IsComprehensiveAssessment ?? false,
                    ActiveAttemptExpiresAt = activeAttempt?.ExpiresAt is { } exp ? EnsureUtc(exp) : null,
                    HasCompletedPlacementTest = displayResult is not null,
                    LatestCompletedAttemptId = displayAttempt?.Id,
                    LatestAttemptId = displayAttempt?.Id ?? placementAttempts.FirstOrDefault()?.Id,
                    LatestSubmittedAt = displayAttempt?.SubmittedAt is { } sub ? EnsureUtc(sub) : null,
                    LatestScorePercent = displayAttempt?.TotalScore,
                    AssessedJlptLevelId = assessedLevelId,
                    AssessedJlptLevelName = assessedLevelName,
                    RecommendedTargetJlptLevelId = recommendedLevelId,
                    RecommendedTargetJlptLevelName = recommendedLevelName,
                    TargetJlptLevelId = hasConfirmedGoal ? user.TargetCertificateLevelId : null,
                    TargetJlptLevelName = hasConfirmedGoal ? goalLevelName : null,
                    // Report the selected assessment level, which can differ from the learning goal.
                    PlannedAssessmentLevelCodes = hasConfirmedGoal && IsSupportedAssessmentLevelCode(scopeLevelCode)
                        ? [scopeLevelCode!]
                        : [],
                    PlannedSkillCodes = hasConfirmedGoal
                        ? effectiveConfig.Skills
                            .Where(s => s.IncludeInAssessment)
                            .OrderBy(s => s.AssessmentOrder)
                            .ThenBy(s => s.LanguageSkillId)
                            .Select(s => s.NormalizedSkillCode)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList()
                        : [],
                    DailyStudyMinutes = user.DailyStudyMinutes,
                    TargetExamDate = user.TargetExamDate,
                    IsReadyForLearningPath = isReadyForLearningPath,
                });
            }
            catch (Exception)
            {
                return ApiResponse<PlacementTestStatusResponse>.Fail(
                    "Không thể tải trạng thái bài kiểm tra đánh giá năng lực.",
                    HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<PlacementTestStatusResponse>> SkipPlacementAsync(
            CancellationToken cancellationToken = default)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var user = await unitOfWork.UserAccounts.GetWithLearningGoalAsync(userId, cancellationToken);
                if (user is null)
                    return ApiResponse<PlacementTestStatusResponse>.NotFound("Không tìm thấy người dùng.");

                var targetId = GetAdaptiveGoalId(user);
                if (!targetId.HasValue || user.DailyStudyMinutes <= 0)
                    return ApiResponse<PlacementTestStatusResponse>.Fail(
                        "Vui lòng thiết lập mục tiêu JLPT (N5–N2) trước khi chọn bỏ qua bài đánh giá năng lực.",
                        HttpStatusCode.BadRequest, errorCode: "LEARNING_GOAL_REQUIRED");

                // Chỉ giữ COMPLETED nếu thực sự có kết quả đánh giá hợp lệ và tương thích với mục tiêu hiện tại.
                var attempts = await LoadUserPlacementAttemptsAsync(userId, cancellationToken);
                var goalCode = user.TargetCertificateLevel?.Code
                    ?? (await unitOfWork.CertificateLevels.GetByIdAsync(targetId.Value, cancellationToken))?.Code;
                var compatibility = EvaluatePlacementCompatibility(attempts, targetId, goalCode);
                if (compatibility.Status != "COMPATIBLE" && user.PlacementDecision != PlacementDecision.Skipped)
                {
                    // Sequential flow: a new roadmap needs a real assessment result, so skipping is no longer
                    // accepted. Learners who skipped earlier keep their existing roadmap (see LearnerSetupStateService).
                    return ApiResponse<PlacementTestStatusResponse>.Fail(
                        "Hãy hoàn thành bài đánh giá năng lực để tạo lộ trình học phù hợp với bạn.",
                        HttpStatusCode.Conflict, errorCode: "PLACEMENT_SKIP_DISABLED");
                }
                return await GetStatusAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return ApiResponse<PlacementTestStatusResponse>.Fail(
                    "Không thể lưu lựa chọn bỏ qua bài đánh giá.", HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<PlacementAttemptSnapshotResponse?>> GetActiveAttemptAsync(
            CancellationToken cancellationToken = default)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var serverNow = EnsureUtc(UtcNowProvider());
                var active = await TryFindCanonicalActiveAttemptAsync(userId, serverNow, cancellationToken);
                if (active is null)
                {
                    return ApiResponse<PlacementAttemptSnapshotResponse?>.Success(null);
                }

                var snapshotResponse = BuildSnapshotResponse(
                    active.Value.Attempt,
                    active.Value.Snapshot,
                    serverNow,
                    isResumed: true);
                return ApiResponse<PlacementAttemptSnapshotResponse?>.Success(snapshotResponse);
            }
            catch (Exception)
            {
                return ApiResponse<PlacementAttemptSnapshotResponse?>.Fail(
                    "Không thể tải lượt làm bài đánh giá năng lực đang diễn ra.",
                    HttpStatusCode.InternalServerError);
            }
        }

        public async Task<ApiResponse<PlacementAnswersSavedResponse>> SavePlacementAnswersAsync(
            int attemptId,
            SubmitPlacementTestRequest request,
            CancellationToken cancellationToken = default)
        {
            var userId = 0;
            SemaphoreSlim? attemptLock = null;
            try
            {
                userId = claimService.GetUserClaim().Id;
                attemptLock = AttemptSubmitLocks.GetOrAdd(attemptId, _ => new SemaphoreSlim(1, 1));
                await attemptLock.WaitAsync(cancellationToken);

                ApiResponse<PlacementAnswersSavedResponse>? response = null;
                await unitOfWork.ExecuteInTransactionAsync(async transactionCancellationToken =>
                {
                    await LockUserForPlacementStartAsync(userId, transactionCancellationToken);
                    var attempt = await LoadPlacementAttemptForSubmissionAsync(attemptId, transactionCancellationToken);
                    var now = EnsureUtc(UtcNowProvider());
                    if (attempt is null || attempt.UserId != userId ||
                        (attempt.IsDeleted && !CanSubmitEarlyClosedAttempt(attempt, now)))
                    {
                        response = ApiResponse<PlacementAnswersSavedResponse>.NotFound(
                            NotFoundAttemptMessage, errorCode: ErrorAttemptNotFound, retryable: false);
                        return;
                    }
                    if (attempt.IsCompleted)
                    {
                        response = ApiResponse<PlacementAnswersSavedResponse>.Fail(
                            "Lượt làm bài đã được nộp.", HttpStatusCode.Conflict,
                            errorCode: ErrorAttemptNotReady, retryable: false);
                        return;
                    }
                    if (request?.Answers is null || request.Answers.Count == 0 || request.Answers.Any(a => a is null))
                    {
                        response = ApiResponse<PlacementAnswersSavedResponse>.Fail(
                            "Chưa có lựa chọn hợp lệ để lưu.", HttpStatusCode.BadRequest,
                            errorCode: ErrorAnswerInvalid, retryable: false);
                        return;
                    }
                    if (!TryDeserializeSnapshot(attempt.QuestionSnapshotJson, out var snapshotDoc) ||
                        !HasValidSnapshotQuestions(snapshotDoc.Questions))
                    {
                        response = ApiResponse<PlacementAnswersSavedResponse>.Fail(
                            "Lượt làm bài không có snapshot câu hỏi hợp lệ.", HttpStatusCode.Conflict,
                            errorCode: ErrorAttemptNotReady, retryable: false);
                        return;
                    }

                    var expiresAt = EnsureUtc(attempt.ExpiresAt ?? snapshotDoc.ExpiresAt);
                    if (await IsClassQuizLockedAsync(snapshotDoc, transactionCancellationToken))
                    {
                        response = ApiResponse<PlacementAnswersSavedResponse>.Fail(
                            ClassRecordLock.Message, HttpStatusCode.Conflict, errorCode: ClassRecordLock.ErrorCode, retryable: false);
                        return;
                    }
                    if (now >= expiresAt)
                    {
                        response = ApiResponse<PlacementAnswersSavedResponse>.Fail(
                            "Lượt làm bài đã hết thời gian.", HttpStatusCode.Conflict,
                            errorCode: ErrorAttemptExpired, retryable: false);
                        return;
                    }

                    var duplicates = request.Answers.GroupBy(a => a.QuestionId).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                    if (duplicates.Count > 0)
                    {
                        response = ApiResponse<PlacementAnswersSavedResponse>.Fail(
                            $"Không được gửi lặp câu hỏi: {string.Join(", ", duplicates)}.", HttpStatusCode.BadRequest,
                            errorCode: ErrorAnswerInvalid, retryable: false);
                        return;
                    }

                    var questionsById = snapshotDoc.Questions.ToDictionary(q => q.QuestionId);
                    foreach (var answer in request.Answers)
                    {
                        if (!questionsById.TryGetValue(answer.QuestionId, out var question) ||
                            !IsValidPlacementSelection(question, answer))
                        {
                            response = ApiResponse<PlacementAnswersSavedResponse>.Fail(
                                $"Câu hỏi hoặc lựa chọn không thuộc lượt làm bài (QuestionId: {answer.QuestionId}).",
                                HttpStatusCode.BadRequest, errorCode: ErrorAnswerInvalid, retryable: false);
                            return;
                        }
                    }

                    foreach (var answer in request.Answers)
                        ApplyPlacementSelection(questionsById[answer.QuestionId], answer);

                    var answerRows = await LoadAttemptAnswerRowsAsync(attemptId, transactionCancellationToken);
                    var answersByQuestionId = answerRows.ToDictionary(a => a.MockQuestionId);
                    foreach (var answer in request.Answers)
                    {
                        if (answersByQuestionId.TryGetValue(answer.QuestionId, out var row))
                            SetPersistedPlacementSelection(row, questionsById[answer.QuestionId]);
                    }

                    attempt.QuestionSnapshotJson = JsonSerializer.Serialize(snapshotDoc, SnapshotJsonOptions);
                    attempt.ModifiedDate = now;
                    unitOfWork.MockTestAttempts.Update(attempt);
                    await unitOfWork.SaveChangesAsync(transactionCancellationToken);
                    response = ApiResponse<PlacementAnswersSavedResponse>.Success(new PlacementAnswersSavedResponse
                    {
                        AttemptId = attempt.Id,
                        SavedAt = now,
                        SavedQuestionCount = request.Answers.Count,
                    });
                }, cancellationToken);
                return response!;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                return ApiResponse<PlacementAnswersSavedResponse>.Fail(
                    "Không thể lưu lựa chọn bài đánh giá năng lực.", HttpStatusCode.InternalServerError);
            }
            finally
            {
                attemptLock?.Release();
            }
        }

        public Task<ApiResponse<PlacementAttemptSnapshotResponse>> StartPlacementTestAsync(
            CancellationToken cancellationToken = default)
            => StartPlacementTestInternalAsync(null, cancellationToken);

        public Task<ApiResponse<PlacementAttemptSnapshotResponse>> StartPlacementTestAsync(
            StartPlacementTestRequest? request,
            CancellationToken cancellationToken = default)
            => StartPlacementTestInternalAsync(request, cancellationToken);

        private async Task<ApiResponse<PlacementAttemptSnapshotResponse>> StartPlacementTestInternalAsync(
            StartPlacementTestRequest? request,
            CancellationToken cancellationToken)
        {
            var retakeTargetAssessment = request?.RetakeTargetAssessment == true;
            var restartExisting = request?.RestartExisting == true;
            var userId = 0;
            SemaphoreSlim? userLock = null;
            try
            {
                userId = claimService.GetUserClaim().Id;
                userLock = UserStartLocks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
                await userLock.WaitAsync(cancellationToken);

                var serverNow = EnsureUtc(UtcNowProvider());
                var goal = unitOfWork.UserAccounts is null ? null :
                    await unitOfWork.UserAccounts.GetWithLearningGoalAsync(userId, cancellationToken);
                if (goal is null && unitOfWork.UserAccounts is not null)
                    return ApiResponse<PlacementAttemptSnapshotResponse>.NotFound("Không tìm thấy người dùng.");

                var confirmedGoalId = GetAdaptiveGoalId(goal);
                if (confirmedGoalId is null && unitOfWork.UserAccounts is not null)
                {
                    // Sequential flow: no new attempt before a confirmed goal. An attempt already in progress
                    // (started earlier) can still be resumed so no answers are lost.
                    var existingAttempts = await LoadUserPlacementAttemptsAsync(userId, cancellationToken);
                    var resumable = FindCanonicalActiveAttempt(existingAttempts, serverNow, null, anyScope: true);
                    if (resumable is not null && !restartExisting)
                        return ApiResponse<PlacementAttemptSnapshotResponse>.Success(
                            BuildSnapshotResponse(resumable.Value.Attempt, resumable.Value.Snapshot, serverNow, isResumed: true),
                            HttpStatusCode.OK);
                    return ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                        "Vui lòng đặt mục tiêu chứng chỉ trước khi làm bài đánh giá năng lực.",
                        HttpStatusCode.BadRequest, errorCode: "LEARNING_GOAL_REQUIRED");
                }
                var allLevelsRaw = (await unitOfWork.CertificateLevels.GetAllAsync(cancellationToken))
                    .Where(l => !l.IsDeleted && l.Id > 0 && !string.IsNullOrWhiteSpace(l.Code))
                    .ToList();

                // An explicit level selects that level's question bank; otherwise use the confirmed goal.
                int? scopeLevelId = null;
                string? scopeCode = null;
                const bool isComprehensive = false;
                CertificateLevel? explicitLevel = null;

                if (request?.AssessmentLevelId is int requestedAssessmentLevelId)
                {
                    explicitLevel = allLevelsRaw.FirstOrDefault(l =>
                        l.Id == requestedAssessmentLevelId && IsSupportedAssessmentLevelCode(NormalizeLevelCode(l.Code)));
                    if (explicitLevel is null)
                        return ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                            "Cấp độ đánh giá không hợp lệ. Hệ thống hiện hỗ trợ JLPT (N5–N2), Kanken (10-kyu–5-kyu) và JSST (LV1-3–LV9-10).",
                            HttpStatusCode.BadRequest, errorCode: "STUDY_LEVEL_UNSUPPORTED");
                    scopeLevelId = explicitLevel.Id;
                    scopeCode = NormalizeLevelCode(explicitLevel.Code);
                }
                else if (request?.MockTestId is > 0)
                {
                    var selectedTest = await unitOfWork.MockTests.Query().AsNoTracking()
                        .Where(test => test.Id == request.MockTestId && !test.IsDeleted)
                        .Select(test => new { test.CertificateLevelId })
                        .FirstOrDefaultAsync(cancellationToken);
                    if (selectedTest is null)
                        return ApiResponse<PlacementAttemptSnapshotResponse>.NotFound("Không tìm thấy bài đánh giá đã chọn.");
                    explicitLevel = allLevelsRaw.FirstOrDefault(l =>
                        l.Id == selectedTest.CertificateLevelId && IsSupportedAssessmentLevelCode(NormalizeLevelCode(l.Code)));
                    if (explicitLevel is null)
                        return ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                            "Cấp độ của đề đánh giá này chưa được hỗ trợ.", HttpStatusCode.BadRequest, errorCode: "STUDY_LEVEL_UNSUPPORTED");
                    scopeLevelId = explicitLevel.Id;
                    scopeCode = NormalizeLevelCode(explicitLevel.Code);
                }
                else if (confirmedGoalId is int existingGoalId)
                {
                    scopeLevelId = existingGoalId;
                    scopeCode = NormalizeLevelCode(goal?.TargetCertificateLevel?.Code);
                    explicitLevel = goal?.TargetCertificateLevel ?? allLevelsRaw.FirstOrDefault(l => l.Id == existingGoalId);
                }

                var attempts = await LoadUserPlacementAttemptsAsync(userId, cancellationToken);
                var preExistingActive = FindCanonicalActiveAttempt(attempts, serverNow, scopeLevelId)
                    ?? (!restartExisting ? FindCanonicalActiveAttempt(attempts, serverNow, null, anyScope: true) : null);
                if (preExistingActive is not null && !restartExisting)
                {
                    return ApiResponse<PlacementAttemptSnapshotResponse>.Success(
                        BuildSnapshotResponse(
                            preExistingActive.Value.Attempt,
                            preExistingActive.Value.Snapshot,
                            serverNow,
                            isResumed: true),
                        HttpStatusCode.OK);
                }

                var allowance = await GetAttemptAllowanceAsync(userId, scopeLevelId, serverNow, cancellationToken);
                var latestForScope = GetLatestResultForScope(attempts, scopeLevelId);
                var unavailable = CheckStartAllowance(allowance, latestForScope, retakeTargetAssessment);
                if (unavailable is not null) return unavailable;

                var previousQuestionIds = latestForScope is not null && TryDeserializeSnapshot(
                    attempts.FirstOrDefault(attempt => attempt.Id == latestForScope.AttemptId)?.QuestionSnapshotJson,
                    out var previousSnapshot)
                    ? previousSnapshot.Questions.Select(question => question.QuestionId).ToHashSet()
                    : [];

                var certificateFamilyId = explicitLevel?.CertificateTypeId ?? goal?.TargetCertificateLevel?.CertificateTypeId;
                var built = await BuildAssessmentSnapshotAsync(
                    scopeLevelId, scopeCode, isComprehensive, certificateFamilyId,
                    allLevelsRaw, previousQuestionIds, cancellationToken);
                if (built.Failure is not null) return built.Failure;
                var snapshotDoc = built.Snapshot!;
                var selectedQuestionIds = built.QuestionIds;
                var startedAt = snapshotDoc.StartedAt;
                var expiresAt = snapshotDoc.ExpiresAt;

                var snapshotJson = JsonSerializer.Serialize(snapshotDoc, SnapshotJsonOptions);

                ApiResponse<PlacementAttemptSnapshotResponse>? response = null;
                try
                {
                    await unitOfWork.ExecuteInTransactionAsync(async transactionCancellationToken =>
                    {
                        await LockUserForPlacementStartAsync(userId, transactionCancellationToken);

                        var nowInTx = EnsureUtc(UtcNowProvider());
                        var allPlacementAttempts = await LoadUserPlacementAttemptsAsync(
                            userId,
                            transactionCancellationToken);

                        var activeAfterLock = FindCanonicalActiveAttempt(allPlacementAttempts, nowInTx, scopeLevelId)
                            ?? (!restartExisting ? FindCanonicalActiveAttempt(allPlacementAttempts, nowInTx, null, anyScope: true) : null);
                        if (activeAfterLock is not null && !restartExisting)
                        {
                            response = ApiResponse<PlacementAttemptSnapshotResponse>.Success(
                                BuildSnapshotResponse(
                                    activeAfterLock.Value.Attempt,
                                    activeAfterLock.Value.Snapshot,
                                    nowInTx,
                                    isResumed: true),
                                HttpStatusCode.OK);
                            return;
                        }

                        var currentAllowance = await GetAttemptAllowanceAsync(userId, scopeLevelId, nowInTx, transactionCancellationToken);
                        var currentResult = GetLatestResultForScope(allPlacementAttempts, scopeLevelId);
                        response = CheckStartAllowance(currentAllowance, currentResult, retakeTargetAssessment);
                        if (response is not null) return;

                        if (currentAllowance.Started != allowance.Started || currentResult?.AttemptId != latestForScope?.AttemptId)
                        {
                            response = ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                                "Trạng thái bài đánh giá vừa thay đổi. Vui lòng bắt đầu lại.",
                                HttpStatusCode.Conflict, errorCode: "PLACEMENT_STAGE_CHANGED", retryable: true);
                            return;
                        }

                        var staleOpenAttempts = allPlacementAttempts
                            .Where(a => !a.IsCompleted && !a.IsDeleted)
                            .ToList();
                        if (staleOpenAttempts.Count > 0)
                        {
                            foreach (var stale in staleOpenAttempts)
                            {
                                if (TryDeserializeSnapshot(stale.QuestionSnapshotJson, out var staleDoc))
                                {
                                    staleDoc.IsReplaced = staleDoc.ParentAssessmentAttemptId.HasValue || staleDoc.IsComprehensiveAssessment;
                                    staleDoc.IsSupersededExpired = !staleDoc.IsReplaced;
                                    stale.QuestionSnapshotJson = JsonSerializer.Serialize(staleDoc, SnapshotJsonOptions);
                                }
                                stale.IsDeleted = true;
                                stale.ModifiedDate = nowInTx;
                                unitOfWork.MockTestAttempts.Update(stale);
                            }

                            await unitOfWork.SaveChangesAsync(transactionCancellationToken);
                        }

                        var attempt = new MockTestAttempt
                        {
                            UserId = userId,
                            AttemptKind = AttemptKind.Placement,
                            StartedAt = startedAt,
                            ExpiresAt = expiresAt,
                            SubmittedAt = null,
                            TotalScore = null,
                            IsCompleted = false,
                            QuestionSnapshotJson = snapshotJson,
                        };

                        await unitOfWork.MockTestAttempts.AddAsync(attempt, transactionCancellationToken);
                        await unitOfWork.SaveChangesAsync(transactionCancellationToken);

                        var answerRows = selectedQuestionIds.Select(questionId => new MockTestAnswer
                        {
                            MockTestAttemptId = attempt.Id,
                            MockQuestionId = questionId,
                            SelectedOptionId = null,
                            IsCorrect = false,
                        });
                        await unitOfWork.MockTestAnswers.AddRangeAsync(answerRows, transactionCancellationToken);
                        await unitOfWork.SaveChangesAsync(transactionCancellationToken);

                        response = ApiResponse<PlacementAttemptSnapshotResponse>.Created(
                            BuildSnapshotResponse(attempt, snapshotDoc, startedAt, isResumed: false));
                    }, cancellationToken);
                }
                catch (DbUpdateException)
                {
                    var recoveredNow = EnsureUtc(UtcNowProvider());
                    var canonicalActive = await TryFindCanonicalActiveAttemptAsync(
                        userId,
                        recoveredNow,
                        cancellationToken);
                    if (canonicalActive is not null)
                    {
                        return ApiResponse<PlacementAttemptSnapshotResponse>.Success(
                            BuildSnapshotResponse(
                                canonicalActive.Value.Attempt,
                                canonicalActive.Value.Snapshot,
                                recoveredNow,
                                isResumed: true),
                            HttpStatusCode.OK);
                    }

                    return ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                        "Không thể đồng bộ lượt làm bài với máy chủ. Vui lòng thử lại.",
                        HttpStatusCode.Conflict,
                        errorCode: ErrorAttemptNotReady,
                        retryable: true);
                }

                return response!;
            }
            catch (Exception)
            {
                return ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                    "Không thể bắt đầu bài kiểm tra đánh giá năng lực.",
                    HttpStatusCode.InternalServerError);
            }
            finally
            {
                userLock?.Release();
            }
        }

        /// <summary>
        /// Shared question selection for the competency assessment engine (Placement and CourseFinal):
        /// same per-skill structure, target-level scope, audio/passage validity rules,
        /// and preference for questions the learner has not seen before.
        /// </summary>
        private async Task<(PlacementAttemptSnapshotDocument? Snapshot, List<int> QuestionIds, ApiResponse<PlacementAttemptSnapshotResponse>? Failure)>
            BuildAssessmentSnapshotAsync(
                int? scopeLevelId,
                string? scopeCode,
                bool isComprehensive,
                int? certificateFamilyId,
                List<CertificateLevel> allLevelsRaw,
                HashSet<int> previousQuestionIds,
                CancellationToken cancellationToken)
        {
            var tests = await LoadPlacementTestBankAsync(cancellationToken);
            var approvedTestIds = (await ContentAuthoring.MockContentReviewState.ApprovedExamIds(unitOfWork)
                .ToListAsync(cancellationToken)).ToHashSet();
            var allLevels = allLevelsRaw
                .Where(l => !certificateFamilyId.HasValue || l.CertificateTypeId == certificateFamilyId.Value)
                .ToList();

            var supportedCatalogLevels = allLevels
                .Select(l => (LevelId: l.Id, LevelCode: NormalizeLevelCode(l.Code), Rank: GetLevelRank(l.Code)))
                .Where(l => IsSupportedLevel(l.LevelCode))
                .GroupBy(l => l.LevelCode)
                .Select(g => g.OrderBy(x => x.LevelId).First())
                .OrderBy(l => l.Rank)
                .ToDictionary(l => l.LevelCode);

            var levelById = allLevels
                .Select(l => (LevelId: l.Id, LevelCode: NormalizeLevelCode(l.Code), Rank: GetLevelRank(l.Code)))
                .Where(l => IsSupportedLevel(l.LevelCode))
                .ToDictionary(l => l.LevelId);
            var eligibleCandidates = new List<(
                MockTest Test,
                MockTestSection Section,
                MockQuestion Question,
                List<MockQuestionOption> ValidOptions,
                int? CorrectOptionId,
                string[]? OrderingTokens,
                string[]? OrderingAnswerKey,
                int LevelId,
                string LevelCode,
                int LevelRank)>();

            var seenQuestionIds = new HashSet<int>();
            var effectiveAssessmentConfig = await ResolvePlacementConfigAsync(scopeLevelId, cancellationToken);
            var includedSkillRules = effectiveAssessmentConfig.Skills
                .Where(s => s.IncludeInAssessment)
                .OrderBy(s => s.AssessmentOrder)
                .ThenBy(s => s.LanguageSkillId)
                .ToList();

            foreach (var test in (tests ?? []).Where(t => t is not null && !t.IsDeleted && t.Id > 0 && t.CertificateLevelId > 0
                && t.ExamKind == ExamKind.Placement
                && !t.IsArchivedVersion
                && (!t.IsManagedWorkflow || approvedTestIds.Contains(t.Id))).OrderBy(t => t.Id))
            {
                if (test.CertificateLevel is { IsDeleted: true })
                {
                    continue;
                }

                string? resolvedCode = null;
                int resolvedLevelId = test.CertificateLevelId;

                if (test.CertificateLevel is { IsDeleted: false, Id: > 0 } navLevel &&
                    !string.IsNullOrWhiteSpace(navLevel.Code))
                {
                    resolvedCode = NormalizeLevelCode(navLevel.Code);
                    resolvedLevelId = navLevel.Id;
                }
                else if (levelById.TryGetValue(test.CertificateLevelId, out var catLevel))
                {
                    resolvedCode = catLevel.LevelCode;
                    resolvedLevelId = catLevel.LevelId;
                }

                if (resolvedCode is null || !IsSupportedLevel(resolvedCode) || resolvedLevelId <= 0 ||
                    (scopeLevelId.HasValue && resolvedLevelId != scopeLevelId.Value))
                {
                    continue;
                }

                var levelRank = GetLevelRank(resolvedCode);
                if (!supportedCatalogLevels.ContainsKey(resolvedCode))
                {
                    supportedCatalogLevels[resolvedCode] = (resolvedLevelId, resolvedCode, levelRank);
                }

                var orderedSections = (test.Sections ?? [])
                    .Where(s => s is not null && !s.IsDeleted && s.Id > 0)
                    .OrderBy(s => s.SortOrder)
                    .ThenBy(s => s.Id);

                foreach (var section in orderedSections)
                {
                    var matchedRule = MatchSkillRule(includedSkillRules, section.LanguageSkillId, section.LanguageSkill?.Name, section.LanguageSkill?.Code);
                    if (matchedRule is null) continue;
                    var classifiedSkill = JlptSkillAssessmentPolicy.Classify(section.LanguageSkill?.Name, section.LanguageSkill?.Code);
                    var orderedQuestions = (section.Questions ?? [])
                        .Where(q => q is not null && !q.IsDeleted && q.Id > 0)
                        .OrderBy(q => q.SortOrder)
                        .ThenBy(q => q.Id);

                    foreach (var question in orderedQuestions)
                    {
                        if (!HasUsablePrompt(question) || !seenQuestionIds.Add(question.Id))
                        {
                            continue;
                        }
                        if (classifiedSkill == JlptStudySkill.Listening &&
                            string.IsNullOrWhiteSpace(ResolveQuestionAudioUrl(question)) &&
                            !HasTtsAudioScript(question.InteractionDataJson))
                            continue;
                        if (matchedRule.IsPassageBased &&
                            (question.PassageId is not > 0 || question.Passage is null || question.Passage.IsDeleted ||
                             string.IsNullOrWhiteSpace(question.Passage.PassageText)))
                            continue;

                        if (SentenceOrdering.IsType(question.QuestionType))
                        {
                            if (classifiedSkill == JlptStudySkill.Grammar &&
                                SentenceOrdering.TryRead(question.InteractionDataJson, question.AnswerKeyJson, out var tokens, out var answerKey))
                            {
                                eligibleCandidates.Add((test, section, question, [], null, tokens, answerKey,
                                    resolvedLevelId, resolvedCode, levelRank));
                            }
                            continue;
                        }

                        if (IsInteractivePlacementQuestionType(question.QuestionType))
                        {
                            if (HasValidInteractiveData(question.QuestionType, question.InteractionDataJson, question.AnswerKeyJson))
                            {
                                eligibleCandidates.Add((test, section, question, [], null, null, null,
                                    resolvedLevelId, resolvedCode, levelRank));
                            }
                            continue;
                        }

                        var validOptions = (question.Options ?? [])
                            .Where(o => o is not null &&
                                        !o.IsDeleted &&
                                        o.Id > 0 &&
                                        (!string.IsNullOrWhiteSpace(o.OptionText) || !string.IsNullOrWhiteSpace(o.ImageUrl)))
                            .OrderBy(o => o.SortOrder)
                            .ThenBy(o => o.Id)
                            .ToList();

                        if (validOptions.Count < 2)
                        {
                            continue;
                        }

                        if (validOptions.Select(o => o.Id).Distinct().Count() != validOptions.Count)
                        {
                            continue;
                        }

                        var correctOptions = validOptions.Where(o => o.IsCorrect).ToList();
                        if (correctOptions.Count != 1)
                        {
                            continue;
                        }

                        eligibleCandidates.Add((
                            Test: test,
                            Section: section,
                            Question: question,
                            ValidOptions: validOptions,
                            CorrectOptionId: correctOptions[0].Id,
                            OrderingTokens: null,
                            OrderingAnswerKey: null,
                            LevelId: resolvedLevelId,
                            LevelCode: resolvedCode,
                            LevelRank: levelRank));
                    }
                }
            }

            if (scopeCode is null)
                return (null, [], ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                    "Vui lòng đặt mục tiêu chứng chỉ trước khi làm bài đánh giá năng lực.",
                    HttpStatusCode.BadRequest, errorCode: "LEARNING_GOAL_REQUIRED"));

            var activeAssessmentRules = includedSkillRules;

            if (activeAssessmentRules.Count == 0)
                return (null, [], ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                    "Cấu hình bài đánh giá năng lực chưa bật kỹ năng nào.",
                    HttpStatusCode.Conflict, errorCode: ErrorBankNotReady, retryable: false));

            var selectionLevels = new[] { scopeCode };
            var selectedQuestions = eligibleCandidates.GetRange(0, 0);
            var selectedReadingPassageIds = new HashSet<int>();
            foreach (var rule in activeAssessmentRules)
            {
                foreach (var levelCode in selectionLevels)
                {
                    var candidates = eligibleCandidates.Where(candidate =>
                        candidate.LevelCode == levelCode &&
                        IsCandidateMatchingRule(rule, candidate.Section.LanguageSkillId, candidate.Section.LanguageSkill?.Name, candidate.Section.LanguageSkill?.Code)).ToList();

                    if (rule.IsPassageBased && rule.PassageCount is > 0 && rule.QuestionsPerPassage is > 0)
                    {
                        var passageCount = rule.PassageCount.Value;
                        var questionsPerPassage = rule.QuestionsPerPassage.Value;
                        var passages = candidates
                            .GroupBy(candidate => candidate.Question.PassageId!.Value)
                            .Where(group => !selectedReadingPassageIds.Contains(group.Key) &&
                                            group.Count() >= questionsPerPassage)
                            .ToList();
                        SecureShuffle(passages);
                        passages = passages
                            .OrderBy(group => group.Count(candidate => previousQuestionIds.Contains(candidate.Question.Id)))
                            .Take(passageCount)
                            .ToList();
                        if (passages.Count < passageCount)
                        {
                            if (rule.IsOptional)
                            {
                                if (passages.Count == 0 || passages.Count * questionsPerPassage < rule.MinimumQuestionsRequired)
                                    continue;
                            }
                            else
                            {
                                return (null, [], ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                                    $"Ngân hàng Placement {levelCode} cần {passageCount} đoạn đọc khác nhau cho kỹ năng {rule.DisplayLabel}, mỗi đoạn có ít nhất {questionsPerPassage} câu hợp lệ.",
                                    HttpStatusCode.Conflict, errorCode: ErrorBankNotReady, retryable: false));
                            }
                        }

                        foreach (var passage in passages)
                        {
                            selectedReadingPassageIds.Add(passage.Key);
                            var passageQuestions = passage.ToList();
                            SecureShuffle(passageQuestions);
                            selectedQuestions.AddRange(passageQuestions
                                .OrderBy(candidate => previousQuestionIds.Contains(candidate.Question.Id))
                                .Take(questionsPerPassage));
                        }
                        continue;
                    }

                    var required = Math.Max(1, rule.QuestionCount / selectionLevels.Length);
                    if (rule.IsOptional)
                    {
                        var minRequired = Math.Max(1, rule.MinimumQuestionsRequired);
                        if (candidates.Count < minRequired)
                            continue;
                        required = Math.Min(required, candidates.Count);
                    }
                    else if (candidates.Count < required)
                    {
                        return (null, [], ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                            $"Ngân hàng Placement {levelCode} cần ít nhất {required} câu {rule.DisplayLabel} hợp lệ; hiện có {candidates.Count}.",
                            HttpStatusCode.Conflict, errorCode: ErrorBankNotReady, retryable: false));
                    }

                    SecureShuffle(candidates);
                    var picked = candidates
                        .OrderBy(candidate => previousQuestionIds.Contains(candidate.Question.Id))
                        .Take(required)
                        .ToList();
                    // Keep questions that share the same PassageId (e.g. Listening audio groups) consecutive
                    // so the exam UI renders them together under one shared passage/audio block.
                    var firstPassageIndex = new Dictionary<int, int>();
                    for (var idx = 0; idx < picked.Count; idx++)
                    {
                        if (picked[idx].Question.PassageId is int pid)
                            firstPassageIndex.TryAdd(pid, idx);
                    }
                    selectedQuestions.AddRange(picked
                        .Select((item, idx) => (Item: item, GroupIndex: item.Question.PassageId is int pid ? firstPassageIndex[pid] : idx, OriginalIndex: idx))
                        .OrderBy(x => x.GroupIndex)
                        .ThenBy(x => x.Item.Question.PassageId.HasValue ? x.Item.Question.SortOrder : x.OriginalIndex)
                        .ThenBy(x => x.OriginalIndex)
                        .Select(x => x.Item));
                }
            }

            if (selectedQuestions.Count == 0)
                return (null, [], ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                    $"Ngân hàng Placement {scopeCode} chưa có đủ câu hỏi hợp lệ theo cấu hình hiện tại.",
                    HttpStatusCode.Conflict, errorCode: ErrorBankNotReady, retryable: false));

            var timeLimitMinutes = effectiveAssessmentConfig.TimeLimitMinutes > 0
                ? effectiveAssessmentConfig.TimeLimitMinutes
                : PlacementTimeLimitMinutes;
            var chartConfigSnapshot = BuildChartConfig(effectiveAssessmentConfig);

            var startedAt = EnsureUtc(UtcNowProvider());
            var expiresAt = EnsureUtc(startedAt.AddMinutes(timeLimitMinutes));

            var snapshotDoc = new PlacementAttemptSnapshotDocument
            {
                SchemaVersion = 2,
                AppliedConfigId = effectiveAssessmentConfig.ConfigId,
                ChartConfig = chartConfigSnapshot,
                SkillThresholds = selectedQuestions
                    .Select(question => question.LevelId)
                    .Distinct()
                    .SelectMany(levelId => includedSkillRules.Select(rule => new PlacementSkillThresholdSnapshot
                    {
                        JlptLevelId = levelId,
                        SkillCode = rule.NormalizedSkillCode,
                        SkillName = rule.LanguageSkillName,
                        MinimumScorePercent = rule.MinimumScorePercent,
                        MinimumQuestionsRequired = rule.MinimumQuestionsRequired,
                        IsOptional = rule.IsOptional,
                    }))
                    .ToList(),
                AssessmentTargetLevelId = scopeLevelId,
                IsComprehensiveAssessment = isComprehensive || !scopeLevelId.HasValue,
                IsShortenedAssessment = false,
                TimeLimitMinutes = timeLimitMinutes,
                StartedAt = startedAt,
                ExpiresAt = expiresAt,
                CatalogLevels = supportedCatalogLevels.Values
                    .OrderBy(l => l.Rank)
                    .Select(l => new PlacementSnapshotLevelCatalogItem
                    {
                        JlptLevelId = l.LevelId,
                        JlptLevelName = l.LevelCode,
                        Rank = l.Rank,
                    })
                    .ToList(),
                Questions = selectedQuestions.Select((item, index) => new PlacementSnapshotQuestionItem
                {
                    QuestionId = item.Question.Id,
                    MockTestId = item.Test.Id,
                    MockTestSectionId = item.Section.Id,
                    SectionTitle = item.Section.Title ?? string.Empty,
                    CertificateSectionCode = item.Section.CertificateSection?.Code,
                    SectionOrder = item.Section.SortOrder,
                    LanguageSkillName = item.Section.LanguageSkill?.Name ?? string.Empty,
                    LanguageSkillCode = item.Section.LanguageSkill?.Code,
                    JlptLevelId = item.LevelId,
                    JlptLevelName = item.LevelCode,
                    Order = index + 1,
                    Content = item.Question.QuestionText ?? string.Empty,
                    AudioUrl = ResolveQuestionAudioUrl(item.Question),
                    ImageUrl = item.Question.ImageUrl,
                    PassageId = item.Question.PassageId,
                    PassageTitle = item.Question.Passage?.Title,
                    PassageText = JlptSkillAssessmentPolicy.Classify(item.Section.LanguageSkill?.Name) == JlptStudySkill.Reading
                        ? item.Question.Passage?.PassageText : null,
                    PassageInstructions = JlptSkillAssessmentPolicy.Classify(item.Section.LanguageSkill?.Name) == JlptStudySkill.Reading
                        ? item.Question.Passage?.Instructions : null,
                    PassageImageUrl = JlptSkillAssessmentPolicy.Classify(item.Section.LanguageSkill?.Name) == JlptStudySkill.Reading
                        ? item.Question.Passage?.ImageUrl : null,
                    CorrectOptionId = item.CorrectOptionId,
                    QuestionType = string.IsNullOrWhiteSpace(item.Question.QuestionType) ? "SingleChoice" : item.Question.QuestionType,
                    InteractionDataJson = item.Question.InteractionDataJson,
                    AnswerKeyJson = item.Question.AnswerKeyJson,
                    OrderingTokens = item.OrderingTokens,
                    OrderingAnswerKey = item.OrderingAnswerKey,
                    SelectedOptionId = null,
                    IsCorrect = false,
                    Options = item.ValidOptions.Select(opt => new PlacementSnapshotOptionItem
                    {
                        OptionId = opt.Id,
                        Content = opt.OptionText,
                        ImageUrl = opt.ImageUrl,
                        Order = opt.SortOrder,
                        IsCorrect = opt.IsCorrect,
                    }).ToList(),
                }).ToList(),
            };

            return (snapshotDoc, selectedQuestions.Select(item => item.Question.Id).ToList(), null);
        }

        public async Task<ApiResponse<PlacementTestResultResponse>> SubmitPlacementTestAsync(
            int attemptId,
            SubmitPlacementTestRequest request,
            CancellationToken cancellationToken = default)
        {
            var userId = 0;
            SemaphoreSlim? attemptLock = null;
            try
            {
                userId = claimService.GetUserClaim().Id;
                attemptLock = AttemptSubmitLocks.GetOrAdd(attemptId, _ => new SemaphoreSlim(1, 1));
                await attemptLock.WaitAsync(cancellationToken);

                ApiResponse<PlacementTestResultResponse>? response = null;
                try
                {
                    await unitOfWork.ExecuteInTransactionAsync(async transactionCancellationToken =>
                    {
                        await LockUserForPlacementStartAsync(userId, transactionCancellationToken);
                        var attempt = await LoadPlacementAttemptForSubmissionAsync(
                            attemptId,
                            transactionCancellationToken);

                        if (attempt is null ||
                            !IsAssessmentEngineKind(attempt.AttemptKind) ||
                            attempt.UserId != userId)
                        {
                            response = ApiResponse<PlacementTestResultResponse>.NotFound(
                                NotFoundAttemptMessage,
                                errorCode: ErrorAttemptNotFound,
                                retryable: false);
                            return;
                        }

                        var serverNow = EnsureUtc(UtcNowProvider());
                        // Starting another goal releases the single active slot. A full attempt
                        // closed this way can still be submitted before its original deadline.
                        var recoverEarlyClosure = CanSubmitEarlyClosedAttempt(attempt, serverNow);
                        if (attempt.IsDeleted && !recoverEarlyClosure)
                        {
                            if (TryDeserializeSnapshot(attempt.QuestionSnapshotJson, out var closedSnapshot) &&
                                closedSnapshot.IsReplaced)
                            {
                                response = ApiResponse<PlacementTestResultResponse>.Fail(
                                    "Lượt mini đã được thay bằng bài đánh giá mới. Hãy mở lượt đang làm.",
                                    HttpStatusCode.Conflict, errorCode: ErrorAttemptReplaced, retryable: false);
                                return;
                            }
                            if (IsSupersededExpiredAttempt(attempt))
                            {
                                response = ApiResponse<PlacementTestResultResponse>.Fail(
                                    "Lượt làm bài đã hết thời gian.",
                                    HttpStatusCode.Conflict,
                                    errorCode: ErrorAttemptExpired,
                                    retryable: false);
                                return;
                            }

                            response = ApiResponse<PlacementTestResultResponse>.NotFound(
                                NotFoundAttemptMessage,
                                errorCode: ErrorAttemptNotFound,
                                retryable: false);
                            return;
                        }

                        if (attempt.IsCompleted)
                        {
                            var canonicalCompleted = await ResolveCompletedPlacementResultAsync(
                                attempt,
                                transactionCancellationToken);
                            if (canonicalCompleted is null)
                            {
                                var legacyResult = await TryGetLegacyPlacementResultAsync(attempt, transactionCancellationToken);
                                if (legacyResult is not null)
                                {
                                    response = legacyResult;
                                    return;
                                }

                                response = ApiResponse<PlacementTestResultResponse>.Fail(
                                    "Lượt làm bài này chưa có đủ dữ liệu chi tiết theo từng kỹ năng.",
                                    HttpStatusCode.Conflict,
                                    errorCode: ErrorPlacementDetailUnavailable,
                                    retryable: false);
                                return;
                            }

                            await PopulatePlacementResultDetailsAsync(canonicalCompleted, userId, attempt.QuestionSnapshotJson, transactionCancellationToken);
                            response = ApiResponse<PlacementTestResultResponse>.Success(
                                canonicalCompleted,
                                HttpStatusCode.OK);
                            return;
                        }

                        if (!TryDeserializeSnapshot(attempt.QuestionSnapshotJson, out var snapshotDoc) ||
                            !HasValidSnapshotQuestions(snapshotDoc.Questions))
                        {
                            response = ApiResponse<PlacementTestResultResponse>.Fail(
                                "Lượt làm bài không có snapshot câu hỏi hợp lệ. Vui lòng bắt đầu lại.",
                                HttpStatusCode.Conflict,
                                errorCode: ErrorAttemptNotReady,
                                retryable: false);
                            return;
                        }

                        var expiresAt = EnsureUtc(attempt.ExpiresAt ?? snapshotDoc.ExpiresAt);
                        // A class quiz of a completed class is closed from the answers saved before the lock (nothing new accepted).
                        var isExpired = serverNow >= expiresAt || await IsClassQuizLockedAsync(snapshotDoc, transactionCancellationToken);

                        if (request?.Answers is null)
                        {
                            response = ApiResponse<PlacementTestResultResponse>.Fail(
                                "Danh sách câu trả lời không hợp lệ.",
                                HttpStatusCode.BadRequest,
                                errorCode: ErrorAnswerInvalid,
                                retryable: false);
                            return;
                        }

                        if (request.Answers.Any(answer => answer is null))
                        {
                            response = ApiResponse<PlacementTestResultResponse>.Fail(
                                "Danh sách câu trả lời có phần tử không hợp lệ.",
                                HttpStatusCode.BadRequest,
                                errorCode: ErrorAnswerInvalid,
                                retryable: false);
                            return;
                        }

                        var duplicateQuestionIds = request.Answers
                            .GroupBy(answer => answer.QuestionId)
                            .Where(group => group.Count() > 1)
                            .Select(group => group.Key)
                            .OrderBy(id => id)
                            .ToList();
                        if (duplicateQuestionIds.Count > 0)
                        {
                            response = ApiResponse<PlacementTestResultResponse>.Fail(
                                $"Không được gửi lặp câu hỏi: {string.Join(", ", duplicateQuestionIds)}.",
                                HttpStatusCode.BadRequest,
                                errorCode: ErrorAnswerInvalid,
                                retryable: false);
                            return;
                        }

                        var snapshotQuestionsById = snapshotDoc.Questions.ToDictionary(q => q.QuestionId);
                        var invalidQuestionIds = request.Answers
                            .Select(answer => answer.QuestionId)
                            .Where(questionId => !snapshotQuestionsById.ContainsKey(questionId))
                            .OrderBy(questionId => questionId)
                            .ToList();
                        if (invalidQuestionIds.Count > 0)
                        {
                            response = ApiResponse<PlacementTestResultResponse>.Fail(
                                $"Câu hỏi không thuộc lượt làm bài: {string.Join(", ", invalidQuestionIds)}.",
                                HttpStatusCode.BadRequest,
                                errorCode: ErrorAnswerInvalid,
                                retryable: false);
                            return;
                        }

                        foreach (var submittedAnswer in request.Answers)
                        {
                            var frozenQuestion = snapshotQuestionsById[submittedAnswer.QuestionId];
                            if (!IsValidPlacementSelection(frozenQuestion, submittedAnswer))
                            {
                                response = ApiResponse<PlacementTestResultResponse>.Fail(
                                    $"Lựa chọn không thuộc câu hỏi {submittedAnswer.QuestionId}.",
                                    HttpStatusCode.BadRequest,
                                    errorCode: ErrorAnswerInvalid,
                                    retryable: false);
                                return;
                            }
                        }

                        if (!isExpired)
                        {
                            foreach (var submittedAnswer in request.Answers)
                                ApplyPlacementSelection(snapshotQuestionsById[submittedAnswer.QuestionId], submittedAnswer);
                        }

                        var graded = await GradeAndCompleteAttemptAsync(
                            attempt, snapshotDoc, serverNow, expiresAt, isExpired, recoverEarlyClosure, transactionCancellationToken);
                        var canonicalResult = graded.Result;
                        var evaluation = (AssessedLevelId: graded.AssessedLevelId, Unused: 0);
                        var isCourseFinal = attempt.AttemptKind == AttemptKind.CourseAssessment;

                        // Assessment updates estimated proficiency level (AssessedCertificateLevelId) and PlacementDecision
                        // strictly without mutating TargetCertificateLevelId or StartingCertificateLevelId.
                        var learner = await unitOfWork.UserAccounts.GetByIdForUpdateAsync(
                            userId, transactionCancellationToken);
                        // An end-of-course assessment is a class milestone: it never changes the learner's global level or Placement decision.
                        if (learner is not null && !isCourseFinal && !snapshotDoc.ParentAssessmentAttemptId.HasValue)
                        {
                            if (evaluation.AssessedLevelId > 0)
                                learner.AssessedCertificateLevelId = evaluation.AssessedLevelId;

                            if (!learner.TargetCertificateLevelId.HasValue)
                            {
                                learner.PlacementDecision = PlacementDecision.Completed;
                            }
                            else
                            {
                                var learnerTargetCode = learner.TargetCertificateLevel?.Code
                                    ?? (await unitOfWork.CertificateLevels.GetByIdAsync(
                                        learner.TargetCertificateLevelId.Value, transactionCancellationToken))?.Code;
                                if (IsAttemptCompatibleWithTarget(canonicalResult, learner.TargetCertificateLevelId, learnerTargetCode))
                                {
                                    learner.PlacementDecision = PlacementDecision.Completed;
                                }
                            }
                            unitOfWork.UserAccounts.Update(learner);
                        }

                        await unitOfWork.SaveChangesAsync(transactionCancellationToken);

                        await PopulatePlacementResultDetailsAsync(canonicalResult, userId, attempt.QuestionSnapshotJson, transactionCancellationToken);
                        response = ApiResponse<PlacementTestResultResponse>.Success(
                            canonicalResult,
                            HttpStatusCode.OK);
                    }, cancellationToken);
                }
                catch (DbUpdateException)
                {
                    var latestAttempt = await LoadPlacementAttemptByIdAsync(attemptId, cancellationToken);
                    if (latestAttempt is not null &&
                        !latestAttempt.IsDeleted &&
                        IsAssessmentEngineKind(latestAttempt.AttemptKind) &&
                        latestAttempt.UserId == userId &&
                        latestAttempt.IsCompleted)
                    {
                        var canonicalCompleted = await ResolveCompletedPlacementResultAsync(latestAttempt, cancellationToken);
                        if (canonicalCompleted is not null)
                        {
                            await PopulatePlacementResultDetailsAsync(canonicalCompleted, userId, latestAttempt.QuestionSnapshotJson, cancellationToken);
                            return ApiResponse<PlacementTestResultResponse>.Success(
                                canonicalCompleted,
                                HttpStatusCode.OK);
                        }

                        var legacyResult = await TryGetLegacyPlacementResultAsync(latestAttempt, cancellationToken);
                        if (legacyResult is not null)
                            return legacyResult;

                        return ApiResponse<PlacementTestResultResponse>.Fail(
                            "Lượt làm bài này chưa có đủ dữ liệu chi tiết theo từng kỹ năng.",
                            HttpStatusCode.Conflict,
                            errorCode: ErrorPlacementDetailUnavailable,
                            retryable: false);
                    }

                    return ApiResponse<PlacementTestResultResponse>.Fail(
                        "Không thể đồng bộ kết quả với máy chủ. Vui lòng thử lại.",
                        HttpStatusCode.Conflict,
                        errorCode: ErrorAttemptNotReady,
                        retryable: true);
                }

                return response!;
            }
            catch (Exception)
            {
                return ApiResponse<PlacementTestResultResponse>.Fail(
                    "Không thể chấm điểm bài kiểm tra đánh giá năng lực.",
                    HttpStatusCode.InternalServerError);
            }
            finally
            {
                attemptLock?.Release();
            }
        }

        /// <summary>
        /// Engine scoring core shared by learner submission and server-side finalisation of expired attempts:
        /// marks every frozen question, persists answer/section rows and the canonical result on the attempt.
        /// Class quiz attempts also complete their assignment. The caller saves the unit of work.
        /// </summary>
        private async Task<(PlacementTestResultResponse Result, int AssessedLevelId)> GradeAndCompleteAttemptAsync(
            MockTestAttempt attempt,
            PlacementAttemptSnapshotDocument snapshotDoc,
            DateTime serverNow,
            DateTime expiresAt,
            bool isExpired,
            bool recoverEarlyClosure,
            CancellationToken cancellationToken)
        {
            foreach (var question in snapshotDoc.Questions)
                question.IsCorrect = question.OrderingAnswerKey is { } answerKey
                    ? question.OrderingResponse is { } sequence && sequence.SequenceEqual(answerKey)
                    : IsInteractivePlacementQuestionType(question.QuestionType)
                        ? GradeInteractiveQuestion(question)
                        : question.CorrectOptionId.HasValue && question.SelectedOptionId == question.CorrectOptionId;

            var existingAnswerRows = await LoadAttemptAnswerRowsAsync(
                attempt.Id,
                cancellationToken);
            if (existingAnswerRows.Count > 0)
            {
                var answerRowsByQuestionId = existingAnswerRows.ToDictionary(a => a.MockQuestionId);
                foreach (var frozenQuestion in snapshotDoc.Questions)
                {
                    if (answerRowsByQuestionId.TryGetValue(frozenQuestion.QuestionId, out var answerRow))
                    {
                        SetPersistedPlacementSelection(answerRow, frozenQuestion);
                        answerRow.IsCorrect = frozenQuestion.IsCorrect;
                    }
                }
            }

            var sectionResults = BuildSectionResultsFromSnapshot(attempt.Id, snapshotDoc.Questions);
            var existingSectionResults = await unitOfWork.MockTestSectionResults.GetByAttemptIdAsync(
                attempt.Id,
                cancellationToken);
            if (existingSectionResults.Count == 0 && sectionResults.Entities.Count > 0)
            {
                await unitOfWork.MockTestSectionResults.AddRangeAsync(
                    sectionResults.Entities,
                    cancellationToken);
            }

            var evaluation = EvaluateLevelsFromSnapshot(
                snapshotDoc.Questions,
                snapshotDoc.CatalogLevels,
                snapshotDoc.SkillThresholds);

            var isTargetAssessment = snapshotDoc.AssessmentTargetLevelId.HasValue &&
                !snapshotDoc.ParentAssessmentAttemptId.HasValue && !snapshotDoc.IsComprehensiveAssessment;
            var targetLevel = evaluation.LevelBreakdowns
                .FirstOrDefault(level => level.JlptLevelId == snapshotDoc.AssessmentTargetLevelId);
            var isCourseFinal = attempt.AttemptKind == AttemptKind.CourseAssessment;
            var canonicalResult = new PlacementTestResultResponse
            {
                AttemptId = attempt.Id,
                AttemptType = isCourseFinal ? AttemptTypeCourseFinal : AttemptTypePlacement,
                Status = StatusCompleted,
                StartedAt = EnsureUtc(attempt.StartedAt),
                DurationSeconds = Math.Max(0, (int)(
                    (isExpired ? expiresAt : serverNow) - EnsureUtc(attempt.StartedAt)).TotalSeconds),
                SubmittedAt = serverNow,
                AssessmentTargetLevelId = snapshotDoc.AssessmentTargetLevelId,
                IsComprehensiveAssessment = snapshotDoc.IsComprehensiveAssessment,
                IsShortenedAssessment = snapshotDoc.IsShortenedAssessment,
                ParentAssessmentAttemptId = snapshotDoc.ParentAssessmentAttemptId,
                TotalScore = sectionResults.OverallScore,
                CorrectCount = snapshotDoc.Questions.Count(q => q.IsCorrect),
                NotStudiedCount = snapshotDoc.Questions.Count(q => q.SelectedOptionId == NotStudiedOptionId),
                TotalQuestions = snapshotDoc.Questions.Count,
                AssessedJlptLevelId = evaluation.AssessedLevelId,
                AssessedJlptLevelName = evaluation.AssessedLevelName,
                RecommendedTargetJlptLevelId = targetLevel?.JlptLevelId ?? evaluation.RecommendedTargetLevelId,
                RecommendedTargetJlptLevelName = targetLevel?.JlptLevelName ?? evaluation.RecommendedTargetLevelName,
                WrongQuestionIds = snapshotDoc.Questions
                    .Where(q => !q.IsCorrect)
                    .Select(q => q.QuestionId)
                    .OrderBy(id => id)
                    .ToList(),
                LevelBreakdowns = evaluation.LevelBreakdowns,
                Sections = sectionResults.Responses,
                ChartConfig = snapshotDoc.ChartConfig,
            };
            ApplyEvaluationCounts(canonicalResult, snapshotDoc.Questions);

            snapshotDoc.CompletedResult = canonicalResult;
            if (recoverEarlyClosure)
            {
                attempt.IsDeleted = false;
            }
            attempt.SubmittedAt = serverNow;
            attempt.IsCompleted = true;
            attempt.TotalScore = sectionResults.OverallScore;
            attempt.QuestionSnapshotJson = JsonSerializer.Serialize(snapshotDoc, SnapshotJsonOptions);
            unitOfWork.MockTestAttempts.Update(attempt);
            await CompleteClassQuizAssignmentAsync(attempt, snapshotDoc, serverNow, cancellationToken);
            return (canonicalResult, evaluation.AssessedLevelId);
        }

        public async Task<ApiResponse<PlacementTestResultResponse>> GetPlacementTestResultAsync(
            int attemptId,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var attempt = await LoadPlacementAttemptByIdAsync(attemptId, cancellationToken);
                if (attempt is null ||
                    attempt.IsDeleted ||
                    !IsAssessmentEngineKind(attempt.AttemptKind) ||
                    attempt.UserId != userId)
                {
                    return ApiResponse<PlacementTestResultResponse>.NotFound(
                        NotFoundAttemptMessage,
                        errorCode: ErrorAttemptNotFound,
                        retryable: false);
                }

                if (!attempt.IsCompleted)
                {
                    if (attempt.ExpiresAt is { } expiresAt && EnsureUtc(expiresAt) <= EnsureUtc(UtcNowProvider()))
                        return ApiResponse<PlacementTestResultResponse>.Fail(
                            "Lượt làm bài đã hết thời gian và cần được nộp.",
                            HttpStatusCode.Conflict, errorCode: ErrorAttemptExpired, retryable: false);

                    return ApiResponse<PlacementTestResultResponse>.Fail(
                        "Lượt làm bài này chưa được nộp/chấm điểm.",
                        HttpStatusCode.Conflict,
                        errorCode: ErrorAttemptNotCompleted,
                        retryable: false);
                }

                var canonicalResult = await ResolveCompletedPlacementResultAsync(attempt, cancellationToken);
                if (canonicalResult is null)
                {
                    var legacyResult = await TryGetLegacyPlacementResultAsync(attempt, cancellationToken);
                    if (legacyResult is not null)
                        return legacyResult;

                    return ApiResponse<PlacementTestResultResponse>.Fail(
                        "Lượt làm bài này chưa có đủ dữ liệu chi tiết theo từng kỹ năng.",
                        HttpStatusCode.Conflict,
                        errorCode: ErrorPlacementDetailUnavailable,
                        retryable: false);
                }

                await PopulatePlacementResultDetailsAsync(canonicalResult, userId, attempt.QuestionSnapshotJson, cancellationToken);
                return ApiResponse<PlacementTestResultResponse>.Success(canonicalResult);
            }
            catch (Exception)
            {
                return ApiResponse<PlacementTestResultResponse>.Fail(
                    "Không thể tải kết quả bài kiểm tra đánh giá năng lực.",
                    HttpStatusCode.InternalServerError);
            }
        }

        private async Task<ApiResponse<PlacementTestResultResponse>?> TryGetLegacyPlacementResultAsync(
            MockTestAttempt attempt,
            CancellationToken cancellationToken)
        {
            // Legacy placement attempts stored scored answer rows instead of a JSON result snapshot.
            // Never use live question data to replace a malformed canonical snapshot.
            if (!attempt.IsCompleted || !attempt.IsPlacementAssessment ||
                !string.IsNullOrWhiteSpace(attempt.QuestionSnapshotJson) ||
                legacyMockTestService is null)
                return null;

            var legacyResult = await legacyMockTestService.GetPlacementTestResultAsync(
                attempt.Id, cancellationToken);
            return legacyResult.IsSuccess ? legacyResult : null;
        }

        internal static IReadOnlyDictionary<string, double>? TryExtractSkillBreakdownFromSnapshot(string? snapshotJson)
        {
            var completedResult = TryGetCompletedResultFromSnapshot(snapshotJson);
            if (completedResult?.Sections is not { Count: > 0 } sections)
            {
                return null;
            }

            var dict = sections
                .Where(s => !string.IsNullOrWhiteSpace(s.SectionTitle))
                .GroupBy(s => s.SectionTitle)
                .ToDictionary(g => g.Key, g => g.Average(x => x.ScorePercent));
            return dict.Count > 0 ? dict : null;
        }

        private async Task LockUserForPlacementStartAsync(
            int userId,
            CancellationToken cancellationToken)
        {
            if (unitOfWork.UserAccounts is null)
            {
                return;
            }

            try
            {
                await unitOfWork.UserAccounts.GetByIdForUpdateAsync(userId, cancellationToken);
            }
            catch (InvalidOperationException)
            {
            }
        }

        internal sealed record PlacementCompatibilitySummary(
            string Status,
            string? Reason,
            bool HasAnyCompletedPlacement,
            MockTestAttempt? LatestAttempt,
            PlacementTestResultResponse? LatestResult,
            MockTestAttempt? CompatibleAttempt,
            PlacementTestResultResponse? CompatibleResult,
            string? CoveredLevelName);

        internal static bool IsAttemptCompatibleWithTarget(
            PlacementTestResultResponse? result,
            int? targetLevelId,
            string? targetLevelCode)
        {
            if (result is null || result.IsMiniAssessment)
                return false;

            if (!targetLevelId.HasValue || string.IsNullOrWhiteSpace(targetLevelCode))
                return false;

            if (result.AssessmentTargetLevelId == targetLevelId.Value)
                return true;

            var normalizedTarget = NormalizeLevelCode(targetLevelCode);
            var targetFamily = GetCertificateFamily(normalizedTarget);
            var targetRank = GetLevelRank(normalizedTarget);
            if (targetRank <= 0 || targetRank >= 99)
                return false;

            if (result.AssessmentTargetLevelId.HasValue && !result.IsComprehensiveAssessment)
            {
                var scopeCode = result.LevelBreakdowns
                    .FirstOrDefault(b => b.JlptLevelId == result.AssessmentTargetLevelId.Value)?.JlptLevelName
                    ?? result.ScreeningLevelName;
                var normalizedScope = NormalizeLevelCode(scopeCode);
                if (!string.Equals(GetCertificateFamily(normalizedScope), targetFamily, StringComparison.Ordinal))
                    return false;
                // Only JLPT allows higher-level placement to satisfy a lower-level goal; Kanken & JSST require exact scope.
                if (!string.Equals(targetFamily, "JLPT", StringComparison.Ordinal))
                    return string.Equals(normalizedScope, normalizedTarget, StringComparison.Ordinal);
                var scopeRank = GetLevelRank(normalizedScope);
                return scopeRank >= targetRank;
            }

            if (!string.Equals(targetFamily, "JLPT", StringComparison.Ordinal))
                return false;

            var maxTestedRank = result.LevelBreakdowns
                .Where(b => b.TotalCount > 0 && string.Equals(GetCertificateFamily(b.JlptLevelName), targetFamily, StringComparison.Ordinal))
                .Select(b => GetLevelRank(NormalizeLevelCode(b.JlptLevelName)))
                .DefaultIfEmpty(0)
                .Max();
            return maxTestedRank >= targetRank;
        }

        internal static PlacementCompatibilitySummary EvaluatePlacementCompatibility(
            IEnumerable<MockTestAttempt> attempts,
            int? targetLevelId,
            string? targetLevelCode)
        {
            var completed = attempts
                .Where(a => a.IsCompleted && a.TotalScore.HasValue)
                .Select(a => (Attempt: a, Recovered: RecoverResultFromCompletedAttempt(a)))
                .Where(item => item.Recovered is { IsMiniAssessment: false })
                .OrderByDescending(item => item.Attempt.SubmittedAt ?? item.Attempt.StartedAt)
                .ThenByDescending(item => item.Attempt.Id)
                .ToList();

            if (completed.Count == 0)
            {
                return new PlacementCompatibilitySummary(
                    "NONE", null, false, null, null, null, null, null);
            }

            var latest = completed[0];
            if (!targetLevelId.HasValue || string.IsNullOrWhiteSpace(targetLevelCode))
            {
                var maxCovered = ResolveMaxCoveredLevelName(latest.Recovered!);
                return new PlacementCompatibilitySummary(
                    "GOAL_NOT_SET",
                    null,
                    true,
                    latest.Attempt,
                    latest.Recovered,
                    null,
                    null,
                    maxCovered);
            }

            var normalizedTarget = NormalizeLevelCode(targetLevelCode);
            var exactOrCompatible = completed
                .Where(item => IsAttemptCompatibleWithTarget(item.Recovered, targetLevelId, normalizedTarget))
                .OrderByDescending(item => item.Recovered!.AssessmentTargetLevelId == targetLevelId.Value)
                .ThenByDescending(item => item.Attempt.SubmittedAt ?? item.Attempt.StartedAt)
                .ThenByDescending(item => item.Attempt.Id)
                .FirstOrDefault();

            if (exactOrCompatible.Attempt is not null)
            {
                return new PlacementCompatibilitySummary(
                    "COMPATIBLE",
                    null,
                    true,
                    latest.Attempt,
                    latest.Recovered,
                    exactOrCompatible.Attempt,
                    exactOrCompatible.Recovered,
                    ResolveMaxCoveredLevelName(exactOrCompatible.Recovered!));
            }

            var coveredName = ResolveMaxCoveredLevelName(latest.Recovered!) ?? "N5";
            var targetFamilyLabel = GetCertificateFamily(normalizedTarget);
            var reason = $"Kết quả đánh giá gần nhất mới kiểm tra đến phạm vi {coveredName}, chưa đủ dữ liệu năng lực cho mục tiêu {targetFamilyLabel} {normalizedTarget}. Hãy làm bài đánh giá cho {normalizedTarget}.";
            return new PlacementCompatibilitySummary(
                "INSUFFICIENT_FOR_TARGET",
                reason,
                true,
                latest.Attempt,
                latest.Recovered,
                null,
                null,
                coveredName);
        }

        private static string? ResolveMaxCoveredLevelName(PlacementTestResultResponse result)
        {
            if (result.AssessmentTargetLevelId.HasValue && !result.IsComprehensiveAssessment)
            {
                var scopeCode = result.LevelBreakdowns
                    .FirstOrDefault(b => b.JlptLevelId == result.AssessmentTargetLevelId.Value)?.JlptLevelName
                    ?? result.ScreeningLevelName;
                if (!string.IsNullOrWhiteSpace(scopeCode))
                    return NormalizeLevelCode(scopeCode);
            }

            return result.LevelBreakdowns
                .Where(b => b.TotalCount > 0 && IsSupportedLevel(b.JlptLevelName))
                .OrderByDescending(b => GetLevelRank(b.JlptLevelName))
                .Select(b => NormalizeLevelCode(b.JlptLevelName))
                .FirstOrDefault();
        }

        private async Task<(MockTestAttempt Attempt, PlacementAttemptSnapshotDocument Snapshot)?>
            TryFindCanonicalActiveAttemptAsync(
                int userId,
                DateTime serverNowUtc,
                CancellationToken cancellationToken)
        {
            var attempts = await LoadUserPlacementAttemptsAsync(userId, cancellationToken);
            var goal = unitOfWork.UserAccounts is null ? null :
                await unitOfWork.UserAccounts.GetWithLearningGoalAsync(userId, cancellationToken);
            var scopeId = GetAdaptiveGoalId(goal);
            return FindCanonicalActiveAttempt(attempts, serverNowUtc, scopeId)
                ?? FindCanonicalActiveAttempt(attempts, serverNowUtc, null, anyScope: true);
        }

        private static int? GetAdaptiveGoalId(UserAccount? user)
            => IsSupportedAssessmentLevelCode(user?.TargetCertificateLevel?.Code)
                ? user?.TargetCertificateLevelId
                : null;

        internal static int? FindActivePlacementAttemptId(
            IEnumerable<MockTestAttempt> placementAttempts,
            DateTime serverNowUtc,
            int? preferredScopeId,
            bool anyScope = true)
            => (FindCanonicalActiveAttempt(placementAttempts, serverNowUtc, preferredScopeId)
                ?? (anyScope ? FindCanonicalActiveAttempt(placementAttempts, serverNowUtc, null, anyScope: true) : null))?.Attempt.Id;

        internal static int? FindPendingSubmissionAttemptId(
            IEnumerable<MockTestAttempt> placementAttempts,
            DateTime serverNowUtc,
            int? preferredScopeId = null)
        {
            foreach (var candidate in placementAttempts
                .Where(a => !a.IsDeleted &&
                            a.AttemptKind == AttemptKind.Placement &&
                            !a.IsCompleted)
                .OrderByDescending(a => a.Id))
            {
                if (!TryDeserializeSnapshot(candidate.QuestionSnapshotJson, out var snapshot) ||
                    snapshot.ParentAssessmentAttemptId.HasValue ||
                    !HasValidSnapshotQuestions(snapshot.Questions))
                {
                    continue;
                }

                if (EnsureUtc(candidate.ExpiresAt ?? snapshot.ExpiresAt) <= serverNowUtc)
                    return candidate.Id;
            }

            return null;
        }

        private static (MockTestAttempt Attempt, PlacementAttemptSnapshotDocument Snapshot)?
            FindCanonicalActiveAttempt(
                IEnumerable<MockTestAttempt> placementAttempts,
                DateTime serverNowUtc,
                int? preferredScopeId,
                bool anyScope = false)
        {
            foreach (var candidate in placementAttempts
                .Where(a => !a.IsDeleted &&
                            a.AttemptKind == AttemptKind.Placement &&
                            !a.IsCompleted &&
                            a.ExpiresAt.HasValue &&
                            EnsureUtc(a.ExpiresAt.Value) > serverNowUtc)
                .OrderByDescending(a => a.StartedAt)
                .ThenByDescending(a => a.Id))
            {
                if (TryDeserializeSnapshot(candidate.QuestionSnapshotJson, out var snapshotDoc) &&
                    !snapshotDoc.ParentAssessmentAttemptId.HasValue &&
                    HasValidSnapshotQuestions(snapshotDoc.Questions) &&
                    (anyScope || snapshotDoc.AssessmentTargetLevelId == preferredScopeId))
                {
                    return (candidate, snapshotDoc);
                }
            }

            return null;
        }

        private async Task<List<MockTestAttempt>> LoadUserPlacementAttemptsAsync(
            int userId,
            CancellationToken cancellationToken)
        {
            var attempts = await unitOfWork.MockTestAttempts.GetPlacementByUserAsync(userId, cancellationToken);
            if (attempts is { Count: > 0 })
            {
                return attempts
                    .Where(a => !a.IsDeleted && a.AttemptKind == AttemptKind.Placement && a.UserId == userId)
                    .OrderByDescending(a => a.StartedAt)
                    .ThenByDescending(a => a.Id)
                    .ToList();
            }

            var fallback = await unitOfWork.MockTestAttempts.FindAsync(
                a => a.UserId == userId && !a.IsDeleted && a.AttemptKind == AttemptKind.Placement,
                cancellationToken);
            return (fallback ?? [])
                .Where(a => !a.IsDeleted && a.AttemptKind == AttemptKind.Placement && a.UserId == userId)
                .OrderByDescending(a => a.StartedAt)
                .ThenByDescending(a => a.Id)
                .ToList();
        }

        private async Task<MockTestAttempt?> LoadPlacementAttemptByIdAsync(
            int attemptId,
            CancellationToken cancellationToken)
        {
            var attempt = await unitOfWork.MockTestAttempts.GetPlacementByIdAsync(attemptId, cancellationToken);
            attempt ??= await unitOfWork.MockTestAttempts.GetByIdAsync(attemptId, cancellationToken);
            if (attempt is null || attempt.IsDeleted || !IsAssessmentEngineKind(attempt.AttemptKind))
            {
                return null;
            }

            return attempt;
        }

        private async Task<MockTestAttempt?> LoadPlacementAttemptForSubmissionAsync(
            int attemptId,
            CancellationToken cancellationToken)
        {
            MockTestAttempt? attempt = null;
            try
            {
                attempt = await unitOfWork.MockTestAttempts.GetPlacementForSubmissionAsync(
                    attemptId,
                    cancellationToken);
            }
            catch (InvalidOperationException)
            {
                attempt = await unitOfWork.MockTestAttempts.GetByIdAsync(attemptId, cancellationToken);
            }

            attempt ??= await unitOfWork.MockTestAttempts.GetByIdAsync(attemptId, cancellationToken);
            if (attempt is null || !IsAssessmentEngineKind(attempt.AttemptKind))
            {
                return null;
            }

            return attempt;
        }

        private static bool IsSupersededExpiredAttempt(MockTestAttempt attempt)
            => attempt.IsDeleted &&
               !attempt.IsCompleted &&
               TryDeserializeSnapshot(attempt.QuestionSnapshotJson, out var snapshotDoc) &&
               snapshotDoc.IsSupersededExpired;

        private static bool CanSubmitEarlyClosedAttempt(MockTestAttempt attempt, DateTime now)
            => IsSupersededExpiredAttempt(attempt) &&
               attempt.ExpiresAt is { } expiry && EnsureUtc(expiry) > now &&
               TryDeserializeSnapshot(attempt.QuestionSnapshotJson, out var snapshot) &&
               !snapshot.ParentAssessmentAttemptId.HasValue;

        private static PlacementTestResultResponse? RecoverResultFromCompletedAttempt(MockTestAttempt attempt)
        {
            var cached = TryGetCompletedResultFromSnapshot(attempt.QuestionSnapshotJson);
            if (cached is null)
            {
                return null;
            }

            cached.AttemptId = attempt.Id;
            cached.AttemptType = AttemptTypePlacement;
            cached.Status = StatusCompleted;
            cached.StartedAt = EnsureUtc(attempt.StartedAt);
            if (attempt.SubmittedAt.HasValue)
            {
                cached.SubmittedAt = EnsureUtc(attempt.SubmittedAt.Value);
                if (cached.DurationSeconds <= 0)
                    cached.DurationSeconds = Math.Max(0, (int)(cached.SubmittedAt.Value - cached.StartedAt).TotalSeconds);
            }

            return cached;
        }

        internal static (MockTestAttempt? Attempt, PlacementTestResultResponse? Recovered) FindLatestCompletedAssessment(
            IEnumerable<MockTestAttempt> attempts, int? targetId, bool requireMatchingGoal = false) =>
            attempts.Where(attempt => attempt.IsCompleted && attempt.TotalScore.HasValue)
                .Select(attempt => (Attempt: (MockTestAttempt?)attempt, Recovered: RecoverResultFromCompletedAttempt(attempt)))
                .Where(item => item.Recovered is { IsMiniAssessment: false } result &&
                    (result.AssessmentTargetLevelId == targetId ||
                     (!requireMatchingGoal && result.AssessmentTargetLevelId is null)))
                .OrderByDescending(item => item.Recovered!.ScreeningLevelName is not null)
                .ThenByDescending(item => item.Attempt!.SubmittedAt ?? item.Attempt.StartedAt)
                .ThenByDescending(item => item.Attempt!.Id)
                .FirstOrDefault();

        /// <summary>
        /// Fills the graded-question scope used by every analysis view: a listening section without audio evidence
        /// (the same rule the skill breakdown uses) is "chưa đánh giá" and leaves the denominator. Stored scores are untouched.
        /// Blank = no answer or the "chưa học" option.
        /// </summary>
        internal static void ApplyEvaluationCounts(PlacementTestResultResponse result, IReadOnlyCollection<PlacementSnapshotQuestionItem>? questions)
        {
            if (questions is { Count: > 0 })
            {
                // A recorded answer is still gradable when an older snapshot lost the
                // question-level audio reference (for example, audio lived on its passage).
                foreach (var section in (result.Sections ?? []).Where(s =>
                             JlptSkillAssessmentPolicy.Classify(s.LanguageSkillName) == JlptStudySkill.Listening))
                {
                    var sectionQuestions = questions.Where(q =>
                        q.MockTestSectionId == section.MockTestSectionId &&
                        (section.JlptLevelId <= 0 || q.JlptLevelId == section.JlptLevelId)).ToList();
                    if (sectionQuestions.Count > 0)
                        section.HasAudioEvidence = sectionQuestions.All(HasAudioOrRecordedResponse);
                }
            }

            var unevaluated = (result.Sections ?? [])
                .Where(s => JlptSkillAssessmentPolicy.Classify(s.LanguageSkillName) == JlptStudySkill.Listening && s.HasAudioEvidence == false)
                .Select(s => (s.MockTestSectionId, s.JlptLevelId))
                .ToHashSet();
            if (questions is { Count: > 0 })
            {
                var evaluated = questions.Where(q => !unevaluated.Contains((q.MockTestSectionId, q.JlptLevelId))).ToList();
                result.EvaluatedQuestionCount = evaluated.Count;
                result.EvaluatedCorrectCount = evaluated.Count(q => q.IsCorrect);
                result.EvaluatedBlankCount = evaluated.Count(q => q.SelectedOptionId is null || q.SelectedOptionId == NotStudiedOptionId);
                result.UnevaluatedQuestionCount = questions.Count - evaluated.Count;
            }
            else if (result.Sections is { Count: > 0 } sections)
            {
                var evaluated = sections.Where(s => !unevaluated.Contains((s.MockTestSectionId, s.JlptLevelId))).ToList();
                result.EvaluatedQuestionCount = evaluated.Sum(s => s.TotalCount);
                result.EvaluatedCorrectCount = evaluated.Sum(s => s.CorrectCount);
                result.EvaluatedBlankCount = null;
                result.UnevaluatedQuestionCount = Math.Max(0, result.TotalQuestions - result.EvaluatedQuestionCount.Value);
            }
        }

        internal static PlacementTestResultResponse? TryGetCompletedResultFromSnapshot(string? snapshotJson)
        {
            if (!TryDeserializeSnapshot(snapshotJson, out var snapshotDoc) ||
                snapshotDoc.CompletedResult is not { } completedResult ||
                !IsValidCompletedResultSnapshot(completedResult))
            {
                return null;
            }
            ApplyEvaluationCounts(completedResult, snapshotDoc.Questions);

            // Older low results stored no recommendation while waiting for a mini assessment.
            if (completedResult.ScreeningLevelName is { } targetLevel)
            {
                completedResult.RecommendedTargetJlptLevelId = completedResult.AssessmentTargetLevelId!.Value;
                completedResult.RecommendedTargetJlptLevelName = targetLevel;
            }
            return completedResult;
        }

        internal static List<SectionResultItem>? TryGetSkillEvidenceFromSnapshot(string? snapshotJson)
        {
            if (!TryDeserializeSnapshot(snapshotJson, out var snapshot) ||
                snapshot.CompletedResult is not { } completed || !IsValidCompletedResultSnapshot(completed) ||
                snapshot.Questions.Count == 0) return null;
            return BuildSectionResultsFromSnapshot(0, snapshot.Questions.Where(q =>
                JlptSkillAssessmentPolicy.Classify(q.LanguageSkillName) != JlptStudySkill.Listening || HasAudioOrRecordedResponse(q)).ToList()).Responses;
        }

        private static bool HasAudioOrRecordedResponse(PlacementSnapshotQuestionItem question)
            => !string.IsNullOrWhiteSpace(question.AudioUrl) ||
               HasTtsAudioScript(question.InteractionDataJson) ||
               question.SelectedOptionId is > 0 ||
               question.OrderingResponse is { Length: > 0 } ||
               !string.IsNullOrWhiteSpace(question.StructuredResponseJson);

        private static bool IsValidCompletedResultSnapshot(PlacementTestResultResponse result)
            => result.TotalQuestions > 0 &&
               result.CorrectCount >= 0 &&
               result.CorrectCount <= result.TotalQuestions &&
               result.TotalScore >= 0 &&
               result.TotalScore <= 100 &&
               ((result.AssessmentTargetLevelId.HasValue && !result.IsMiniAssessment) ||
                (result.AssessedJlptLevelId > 0 && IsSupportedLevel(result.AssessedJlptLevelName))) &&
               (result.ScreeningLevelName is not null ||
                (result.RecommendedTargetJlptLevelId > 0 && IsSupportedLevel(result.RecommendedTargetJlptLevelName))) &&
               result.LevelBreakdowns is { Count: > 0 } &&
               result.Sections is { Count: > 0 };

        private static bool HasValidSnapshotQuestions(List<PlacementSnapshotQuestionItem>? questions)
            => questions is { Count: > 0 } &&
               questions.All(q =>
                   q is not null &&
                   q.QuestionId > 0 &&
                   q.JlptLevelId > 0 &&
                   IsSupportedLevel(q.JlptLevelName));

        private static bool IsValidPlacementSelection(PlacementSnapshotQuestionItem question, AnswerSubmissionItem answer)
        {
            if (answer.SelectedOptionId == NotStudiedOptionId) return answer.Response is null;
            if (IsInteractivePlacementQuestionType(question.QuestionType))
            {
                return answer.SelectedOptionId is null && (answer.Response is null ||
                    answer.Response.Value.ValueKind == JsonValueKind.Object);
            }
            if (question.OrderingTokens is not { } tokens)
                return answer.Response is null && (answer.SelectedOptionId is null ||
                    question.Options.Any(option => option.OptionId == answer.SelectedOptionId.Value));
            return answer.SelectedOptionId is null && (answer.Response is null ||
                (SentenceOrdering.TryReadSequence(answer.Response, out var sequence) &&
                    SentenceOrdering.IsSubsequenceOfChoices(tokens, sequence)));
        }

        private static void ApplyPlacementSelection(PlacementSnapshotQuestionItem question, AnswerSubmissionItem answer)
        {
            question.SelectedOptionId = answer.SelectedOptionId;
            if (IsInteractivePlacementQuestionType(question.QuestionType))
            {
                question.OrderingResponse = null;
                question.StructuredResponseJson = answer.SelectedOptionId == NotStudiedOptionId
                    ? null
                    : answer.Response is { ValueKind: JsonValueKind.Object } obj
                        ? obj.GetRawText()
                        : null;
                return;
            }
            question.StructuredResponseJson = null;
            question.OrderingResponse = answer.Response is not null &&
                SentenceOrdering.TryReadSequence(answer.Response, out var sequence) && sequence.Length > 0
                ? sequence : null;
        }

        private static void SetPersistedPlacementSelection(MockTestAnswer row, PlacementSnapshotQuestionItem question)
        {
            var notStudied = question.SelectedOptionId == NotStudiedOptionId;
            row.SelectedOptionId = notStudied ? null : question.SelectedOptionId;
            row.ResponseJson = notStudied ? NotStudiedResponseJson :
                question.OrderingResponse is { } sequence ? JsonSerializer.Serialize(sequence) :
                !string.IsNullOrWhiteSpace(question.StructuredResponseJson) ? question.StructuredResponseJson :
                null;
        }

        private static PlacementAttemptSnapshotResponse BuildSnapshotResponse(
            MockTestAttempt attempt,
            PlacementAttemptSnapshotDocument snapshotDoc,
            DateTime serverNowUtc,
            bool isResumed)
        {
            var startedAt = EnsureUtc(attempt.StartedAt);
            var expiresAt = EnsureUtc(attempt.ExpiresAt ?? snapshotDoc.ExpiresAt);

            return new StartPlacementTestResponse
            {
                AttemptId = attempt.Id,
                AttemptType = AttemptTypePlacement,
                Status = StatusInProgress,
                IsResumed = isResumed,
                StartedAt = startedAt,
                ExpiresAt = expiresAt,
                ServerNow = EnsureUtc(serverNowUtc),
                TimeLimitMinutes = snapshotDoc.TimeLimitMinutes,
                ParentAssessmentAttemptId = snapshotDoc.ParentAssessmentAttemptId,
                IsComprehensiveAssessment = snapshotDoc.IsComprehensiveAssessment,
                IsShortenedAssessment = snapshotDoc.IsShortenedAssessment,
                TotalQuestions = snapshotDoc.Questions.Count,
                Questions = snapshotDoc.Questions
                    .OrderBy(q => q.Order)
                    .ThenBy(q => q.QuestionId)
                    .Select(q => new PlacementTestQuestionResponse
                    {
                        QuestionId = q.QuestionId,
                        MockTestId = q.MockTestId,
                        MockTestSectionId = q.MockTestSectionId,
                        SectionTitle = q.SectionTitle,
                        SectionOrder = q.SectionOrder,
                        JlptLevelId = q.JlptLevelId,
                        JlptLevelName = q.JlptLevelName,
                        Order = q.Order,
                        Content = q.Content,
                        AudioUrl = q.AudioUrl,
                        ImageUrl = q.ImageUrl,
                        PassageId = q.PassageId,
                        PassageTitle = q.PassageTitle,
                        PassageText = q.PassageText,
                        PassageInstructions = q.PassageInstructions,
                        PassageImageUrl = q.PassageImageUrl,
                        SelectedOptionId = q.SelectedOptionId,
                        QuestionType = q.OrderingTokens is not null
                            ? SentenceOrdering.QuestionType
                            : IsInteractivePlacementQuestionType(q.QuestionType)
                                ? q.QuestionType!
                                : "SingleChoice",
                        InteractionData = q.OrderingTokens is { } tokens
                            ? JsonSerializer.SerializeToElement(new { tokens })
                            : TryParseJsonElement(q.InteractionDataJson),
                        Response = q.OrderingResponse is { } sequence
                            ? JsonSerializer.SerializeToElement(sequence)
                            : TryParseJsonElement(q.StructuredResponseJson),
                        Options = q.Options
                            .OrderBy(o => o.Order)
                            .ThenBy(o => o.OptionId)
                            .Select(o => new PlacementTestOptionResponse
                            {
                                OptionId = o.OptionId,
                                Content = o.Content,
                                ImageUrl = o.ImageUrl,
                                Order = o.Order,
                            })
                            .Append(new PlacementTestOptionResponse
                            {
                                OptionId = NotStudiedOptionId,
                                Content = "Tôi chưa học, tôi không biết",
                                Order = q.Options.Select(o => o.Order).DefaultIfEmpty().Max() + 1,
                            })
                            .ToList(),
                    })
                    .ToList(),
            };
        }

        private static (
            int AssessedLevelId,
            string AssessedLevelName,
            int RecommendedTargetLevelId,
            string RecommendedTargetLevelName,
            List<PlacementLevelBreakdownItem> LevelBreakdowns) EvaluateLevelsFromSnapshot(
            List<PlacementSnapshotQuestionItem> questions,
            List<PlacementSnapshotLevelCatalogItem> catalogLevels,
            IReadOnlyList<PlacementSkillThresholdSnapshot>? skillThresholds = null)
        {
            var breakdowns = questions
                .Where(q => IsSupportedLevel(q.JlptLevelName))
                .GroupBy(q => (
                    LevelId: q.JlptLevelId,
                    LevelCode: NormalizeLevelCode(q.JlptLevelName),
                    Rank: GetLevelRank(q.JlptLevelName)))
                .OrderBy(group => group.Key.Rank)
                .ThenBy(group => group.Key.LevelId)
                .Select(group =>
                {
                    var levelQuestions = group.ToList();
                    var total = levelQuestions.Count;
                    var correct = levelQuestions.Count(q => q.IsCorrect);
                    var score = total == 0 ? 0d : Math.Round(correct * 100d / total, 2);
                    var levelThresholds = (skillThresholds ?? [])
                        .Where(rule => rule.JlptLevelId == group.Key.LevelId)
                        .ToList();
                    return new PlacementLevelBreakdownItem
                    {
                        JlptLevelId = group.Key.LevelId,
                        JlptLevelName = group.Key.LevelCode,
                        CorrectCount = correct,
                        TotalCount = total,
                        ScorePercent = score,
                        MeetsMinimumSkillThresholds = MeetsMinimumSkillThresholds(levelQuestions, levelThresholds),
                    };
                })
                .ToList();

            return EvaluateLevelOutcomeFromBreakdowns(breakdowns, catalogLevels);
        }

        private static bool? MeetsMinimumSkillThresholds(
            IReadOnlyList<PlacementSnapshotQuestionItem> questions,
            IReadOnlyList<PlacementSkillThresholdSnapshot> thresholds)
        {
            var scoresBySkill = questions
                .GroupBy(question => NormalizePlacementSkillCode(question.LanguageSkillCode, question.LanguageSkillName), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => (Correct: group.Count(question => question.IsCorrect), Total: group.Count()),
                    StringComparer.OrdinalIgnoreCase);
            return MeetsMinimumSkillThresholds(scoresBySkill, thresholds);
        }

        private static bool? MeetsMinimumSkillThresholds(
            IReadOnlyDictionary<string, (int Correct, int Total)> scoresBySkill,
            IReadOnlyList<PlacementSkillThresholdSnapshot> thresholds)
        {
            if (thresholds.Count == 0) return null;
            var rulesToCheck = thresholds
                .Where(rule => !rule.IsOptional || scoresBySkill.ContainsKey(rule.SkillCode))
                .ToList();
            if (rulesToCheck.Count == 0) return null;

            return rulesToCheck.All(rule =>
            {
                if (!scoresBySkill.TryGetValue(rule.SkillCode, out var score) ||
                    score.Total < Math.Max(1, rule.MinimumQuestionsRequired))
                {
                    return false;
                }

                return score.Correct * 100d / score.Total >= rule.MinimumScorePercent;
            });
        }

        private static void ApplyMinimumSkillThresholdsFromSections(
            List<PlacementLevelBreakdownItem> breakdowns,
            IReadOnlyList<SectionResultItem> sections,
            IReadOnlyList<PlacementSkillThresholdSnapshot> thresholds)
        {
            foreach (var breakdown in breakdowns)
            {
                var scoresBySkill = sections
                    .Where(section => section.JlptLevelId == breakdown.JlptLevelId)
                    .GroupBy(section => NormalizePlacementSkillCode(section.LanguageSkillCode, section.LanguageSkillName), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => (Correct: group.Sum(section => section.CorrectCount), Total: group.Sum(section => section.TotalCount)),
                        StringComparer.OrdinalIgnoreCase);
                var levelThresholds = thresholds.Where(rule => rule.JlptLevelId == breakdown.JlptLevelId).ToList();
                breakdown.MeetsMinimumSkillThresholds = MeetsMinimumSkillThresholds(scoresBySkill, levelThresholds);
            }
        }

        private async Task<List<PlacementSkillThresholdSnapshot>> ResolveSkillThresholdsAsync(
            IEnumerable<int> levelIds,
            CancellationToken cancellationToken)
        {
            var thresholds = new List<PlacementSkillThresholdSnapshot>();
            foreach (var levelId in levelIds.Where(id => id > 0).Distinct())
            {
                var config = await ResolvePlacementConfigAsync(levelId, cancellationToken);
                thresholds.AddRange(config.Skills
                    .Where(skill => skill.IncludeInAssessment)
                    .Select(skill => new PlacementSkillThresholdSnapshot
                    {
                        JlptLevelId = levelId,
                        SkillCode = skill.NormalizedSkillCode,
                        SkillName = skill.LanguageSkillName,
                        MinimumScorePercent = skill.MinimumScorePercent,
                        MinimumQuestionsRequired = skill.MinimumQuestionsRequired,
                        IsOptional = skill.IsOptional,
                    }));
            }

            return thresholds;
        }

        private static string NormalizePlacementSkillCode(string? code, string? name)
        {
            var classified = JlptSkillAssessmentPolicy.Classify(name, code);
            return classified?.ToString().ToLowerInvariant()
                ?? (!string.IsNullOrWhiteSpace(code) ? code.Trim().ToLowerInvariant() : (name ?? string.Empty).Trim().ToLowerInvariant());
        }

        private static (
            int AssessedLevelId,
            string AssessedLevelName,
            int RecommendedTargetLevelId,
            string RecommendedTargetLevelName,
            List<PlacementLevelBreakdownItem> LevelBreakdowns) EvaluateLevelOutcomeFromBreakdowns(
            List<PlacementLevelBreakdownItem> breakdowns,
            List<PlacementSnapshotLevelCatalogItem>? catalogLevels)
        {
            var isJlptFamily = breakdowns.Any(b => string.Equals(GetCertificateFamily(b.JlptLevelName), "JLPT", StringComparison.Ordinal))
                || (breakdowns.Count == 0 && (catalogLevels ?? []).Any(l => string.Equals(GetCertificateFamily(l.JlptLevelName), "JLPT", StringComparison.Ordinal)));
            var maxEligibleRank = isJlptFamily ? 4 : 10;

            var knownLevels = (catalogLevels ?? [])
                .Select(l => (LevelId: l.JlptLevelId, LevelCode: NormalizeLevelCode(l.JlptLevelName), Rank: GetLevelRank(l.JlptLevelName)))
                .Concat(breakdowns.Select(b => (LevelId: b.JlptLevelId, LevelCode: NormalizeLevelCode(b.JlptLevelName), Rank: GetLevelRank(b.JlptLevelName))))
                .Where(x => x.Rank >= 1 && x.Rank <= maxEligibleRank)
                .GroupBy(x => x.LevelCode)
                .Select(g => g.First())
                .OrderBy(x => x.Rank)
                .ToList();

            if (knownLevels.Count == 0)
            {
                knownLevels.Add((LevelId: 1, LevelCode: "N5", Rank: 1));
            }

            (int LevelId, string LevelCode, int Rank) assessed;
            var hasSkillThresholds = breakdowns.Any(b => b.MeetsMinimumSkillThresholds.HasValue);
            if (hasSkillThresholds)
            {
                var passedLevels = breakdowns
                    .Where(b => b.MeetsMinimumSkillThresholds == true)
                    .OrderBy(b => GetLevelRank(b.JlptLevelName))
                    .ToList();
                if (passedLevels.Count > 0)
                {
                    var highestPassed = passedLevels[^1];
                    assessed = (
                        highestPassed.JlptLevelId,
                        highestPassed.JlptLevelName,
                        GetLevelRank(highestPassed.JlptLevelName));
                }
                else if (breakdowns.Count == 1)
                {
                    var tested = breakdowns[0];
                    var lowerLevel = knownLevels
                        .Where(level => level.Rank < GetLevelRank(tested.JlptLevelName))
                        .OrderBy(level => level.Rank)
                        .LastOrDefault();
                    assessed = lowerLevel.LevelCode is not null
                        ? lowerLevel
                        : (tested.JlptLevelId, tested.JlptLevelName, GetLevelRank(tested.JlptLevelName));
                }
                else
                {
                    var lowest = breakdowns.OrderBy(b => GetLevelRank(b.JlptLevelName)).First();
                    assessed = (
                        lowest.JlptLevelId,
                        lowest.JlptLevelName,
                        GetLevelRank(lowest.JlptLevelName));
                }
            }
            else if (breakdowns.Count > 0)
            {
                var lowest = breakdowns.OrderBy(b => GetLevelRank(b.JlptLevelName)).First();
                assessed = (lowest.JlptLevelId, lowest.JlptLevelName, GetLevelRank(lowest.JlptLevelName));
            }
            else
            {
                assessed = knownLevels[0];
            }

            var assessedBreakdown = breakdowns.FirstOrDefault(b => b.JlptLevelName == assessed.LevelCode);

            (int LevelId, string LevelCode, int Rank) recommended = assessed;
            if (assessedBreakdown?.MeetsMinimumSkillThresholds == true)
            {
                var nextLevel = knownLevels
                    .Where(l => l.Rank > assessed.Rank && l.Rank <= maxEligibleRank)
                    .OrderBy(l => l.Rank)
                    .FirstOrDefault();
                if (nextLevel.LevelCode is not null)
                {
                    recommended = nextLevel;
                }
            }

            return (
                assessed.LevelId,
                assessed.LevelCode,
                recommended.LevelId,
                recommended.LevelCode,
                breakdowns);
        }

        /// <summary>
        /// Safely reconstructs completed Placement results when legacy attempts lack `CompletedResult` in QuestionSnapshotJson,
        /// strictly from existing frozen snapshot questions, persisted MockTestSectionResults, or persisted MockTestAnswers.
        /// Never mutates historical scores or fabricates missing question data.
        /// </summary>
        private async Task<PlacementTestResultResponse?> ResolveCompletedPlacementResultAsync(
            MockTestAttempt attempt,
            CancellationToken cancellationToken)
        {
            var canonical = RecoverResultFromCompletedAttempt(attempt);
            if (canonical is not null)
            {
                return canonical;
            }

            var startedUtc = EnsureUtc(attempt.StartedAt);
            var submittedUtc = attempt.SubmittedAt.HasValue ? EnsureUtc(attempt.SubmittedAt.Value) : (DateTime?)null;
            var durationSec = submittedUtc.HasValue
                ? Math.Max(0, (int)(submittedUtc.Value - startedUtc).TotalSeconds)
                : 0;

            var answers = await LoadAttemptAnswersForLegacyRecoveryAsync(attempt.Id, cancellationToken);
            var answersByQuestionId = answers.ToDictionary(a => a.MockQuestionId);

            // Tier 1: Frozen snapshot questions exist (without CompletedResult)
            if (TryDeserializeSnapshot(attempt.QuestionSnapshotJson, out var snapshotDoc) &&
                HasValidSnapshotQuestions(snapshotDoc.Questions))
            {
                foreach (var q in snapshotDoc.Questions)
                {
                    if (answersByQuestionId.TryGetValue(q.QuestionId, out var persisted))
                    {
                        q.IsCorrect = persisted.IsCorrect;
                        if (persisted.SelectedOptionId.HasValue) q.SelectedOptionId = persisted.SelectedOptionId;
                    }
                }

                var sectionResults = BuildSectionResultsFromSnapshot(attempt.Id, snapshotDoc.Questions);
                var effectiveScore = attempt.TotalScore ?? sectionResults.OverallScore;
                if (snapshotDoc.SkillThresholds is null || snapshotDoc.SkillThresholds.Count == 0)
                {
                    snapshotDoc.SkillThresholds = await ResolveSkillThresholdsAsync(
                        snapshotDoc.Questions.Select(question => question.JlptLevelId),
                        cancellationToken);
                }

                var evaluation = EvaluateLevelsFromSnapshot(
                    snapshotDoc.Questions,
                    snapshotDoc.CatalogLevels,
                    snapshotDoc.SkillThresholds);
                var targetBreakdown = evaluation.LevelBreakdowns
                    .FirstOrDefault(level => level.JlptLevelId == snapshotDoc.AssessmentTargetLevelId);

                var tierOne = new PlacementTestResultResponse
                {
                    AttemptId = attempt.Id,
                    AttemptType = AttemptTypePlacement,
                    Status = StatusCompleted,
                    StartedAt = startedUtc,
                    DurationSeconds = durationSec,
                    SubmittedAt = submittedUtc,
                    AssessmentTargetLevelId = snapshotDoc.AssessmentTargetLevelId,
                    IsComprehensiveAssessment = snapshotDoc.IsComprehensiveAssessment,
                    IsShortenedAssessment = snapshotDoc.IsShortenedAssessment,
                    ParentAssessmentAttemptId = snapshotDoc.ParentAssessmentAttemptId,
                    TotalScore = effectiveScore,
                    CorrectCount = snapshotDoc.Questions.Count(q => q.IsCorrect),
                    NotStudiedCount = snapshotDoc.Questions.Count(q => q.SelectedOptionId == NotStudiedOptionId),
                    TotalQuestions = snapshotDoc.Questions.Count,
                    AssessedJlptLevelId = evaluation.AssessedLevelId,
                    AssessedJlptLevelName = evaluation.AssessedLevelName,
                    RecommendedTargetJlptLevelId = targetBreakdown?.JlptLevelId ?? evaluation.RecommendedTargetLevelId,
                    RecommendedTargetJlptLevelName = targetBreakdown?.JlptLevelName ?? evaluation.RecommendedTargetLevelName,
                    WrongQuestionIds = snapshotDoc.Questions
                        .Where(q => !q.IsCorrect)
                        .Select(q => q.QuestionId)
                        .OrderBy(id => id)
                        .ToList(),
                    LevelBreakdowns = evaluation.LevelBreakdowns,
                    Sections = sectionResults.Responses,
                    IsLegacyRecovered = true,
                    HasCompleteSkillData = sectionResults.Responses.Count > 0,
                };
                ApplyEvaluationCounts(tierOne, snapshotDoc.Questions);
                return tierOne;
            }

            // Tier 2: Reconstruct strictly from persisted MockTestSectionResults & MockTestAnswers
            var persistedSections = await unitOfWork.MockTestSectionResults.Query()
                .Where(result => !result.IsDeleted && result.MockTestAttemptId == attempt.Id)
                .OrderBy(result => result.MockTestSection.SortOrder)
                .Select(result => new
                {
                    result.MockTestSectionId,
                    result.CorrectCount,
                    result.TotalCount,
                    result.ScorePercent,
                    SectionTitle = result.MockTestSection.Title,
                    SectionSortOrder = result.MockTestSection.SortOrder,
                    CertificateSectionCode = result.MockTestSection.CertificateSection.Code,
                    LanguageSkillName = result.MockTestSection.LanguageSkill.Name,
                    LanguageSkillCode = result.MockTestSection.LanguageSkill.Code,
                    CertificateLevelId = result.MockTestSection.MockTest.CertificateLevelId,
                    CertificateLevelCode = result.MockTestSection.MockTest.CertificateLevel.Code,
                })
                .ToListAsync(cancellationToken);
            if (persistedSections.Count == 0 && answers.Count == 0)
            {
                return null;
            }

            var catalogLevels = (await unitOfWork.CertificateLevels.GetAllAsync(cancellationToken))
                .Where(l => !l.IsDeleted && IsSupportedLevel(l.Code))
                .Select(l => new PlacementSnapshotLevelCatalogItem
                {
                    JlptLevelId = l.Id,
                    JlptLevelName = NormalizeLevelCode(l.Code),
                    Rank = GetLevelRank(l.Code),
                })
                .OrderBy(l => l.Rank)
                .ToList();

            var audioMissingSections = answers
                .Where(a => JlptSkillAssessmentPolicy.Classify(a.MockQuestion?.MockTestSection?.LanguageSkill?.Name) == JlptStudySkill.Listening
                    && string.IsNullOrWhiteSpace(a.MockQuestion?.AudioUrl)
                    && a.SelectedOptionId is not > 0
                    && string.IsNullOrWhiteSpace(a.ResponseJson))
                .Select(a => a.MockQuestion!.MockTestSectionId)
                .ToHashSet();

            var sections = persistedSections.Count > 0
                ? persistedSections
                    .OrderBy(r => r.SectionSortOrder)
                    .ThenBy(r => r.MockTestSectionId)
                    .Select(r =>
                    {
                        var lvlCode = NormalizeLevelCode(r.CertificateLevelCode);
                        var lvlId = r.CertificateLevelId;
                        var skillName = r.LanguageSkillName ?? string.Empty;
                        var hasAudio = JlptSkillAssessmentPolicy.Classify(skillName) != JlptStudySkill.Listening
                            || !audioMissingSections.Contains(r.MockTestSectionId);
                        var pct = r.TotalCount > 0 ? Math.Round(r.CorrectCount * 100d / r.TotalCount, 2) : r.ScorePercent;
                        return new SectionResultItem
                        {
                            MockTestSectionId = r.MockTestSectionId,
                            CertificateSectionCode = r.CertificateSectionCode,
                            SectionTitle = r.SectionTitle ?? skillName,
                            LanguageSkillName = skillName,
                            LanguageSkillCode = r.LanguageSkillCode,
                            JlptLevelId = lvlId,
                            JlptLevelName = IsSupportedLevel(lvlCode) ? lvlCode : string.Empty,
                            HasAudioEvidence = hasAudio,
                            CorrectCount = r.CorrectCount,
                            TotalCount = r.TotalCount,
                            Score = pct,
                            ScorePercent = pct,
                        };
                    })
                    .ToList()
                : answers
                    .Where(a => a.MockQuestion?.MockTestSection is not null)
                    .GroupBy(a => a.MockQuestion.MockTestSectionId)
                    .Select(g =>
                    {
                        var sec = g.First().MockQuestion.MockTestSection;
                        var lvlCode = NormalizeLevelCode(sec.MockTest?.CertificateLevel?.Code);
                        var total = g.Count();
                        var correct = g.Count(a => a.IsCorrect);
                        var pct = total > 0 ? Math.Round(correct * 100d / total, 2) : 0d;
                        var skillName = sec.LanguageSkill?.Name ?? string.Empty;
                        return new SectionResultItem
                        {
                            MockTestSectionId = sec.Id,
                            CertificateSectionCode = sec.CertificateSection?.Code,
                            SectionTitle = sec.Title,
                            LanguageSkillName = skillName,
                            LanguageSkillCode = sec.LanguageSkill?.Code,
                            JlptLevelId = sec.MockTest?.CertificateLevelId ?? 0,
                            JlptLevelName = IsSupportedLevel(lvlCode) ? lvlCode : string.Empty,
                            HasAudioEvidence = JlptSkillAssessmentPolicy.Classify(skillName) != JlptStudySkill.Listening
                                || g.All(a => !string.IsNullOrWhiteSpace(a.MockQuestion.AudioUrl)
                                    || a.SelectedOptionId is > 0
                                    || !string.IsNullOrWhiteSpace(a.ResponseJson)),
                            CorrectCount = correct,
                            TotalCount = total,
                            Score = pct,
                            ScorePercent = pct,
                        };
                    })
                    .ToList();

            var breakdowns = sections
                .Where(s => IsSupportedLevel(s.JlptLevelName))
                .GroupBy(s => (LevelId: s.JlptLevelId, LevelCode: NormalizeLevelCode(s.JlptLevelName), Rank: GetLevelRank(s.JlptLevelName)))
                .OrderBy(g => g.Key.Rank)
                .ThenBy(g => g.Key.LevelId)
                .Select(g =>
                {
                    var total = g.Sum(x => x.TotalCount);
                    var correct = g.Sum(x => x.CorrectCount);
                    return new PlacementLevelBreakdownItem
                    {
                        JlptLevelId = g.Key.LevelId ?? 0,
                        JlptLevelName = g.Key.LevelCode,
                        CorrectCount = correct,
                        TotalCount = total,
                        ScorePercent = total > 0 ? Math.Round(correct * 100d / total, 2) : 0d,
                    };
                })
                .ToList();

            var totalQuestions = answers.Count > 0 ? answers.Count : sections.Sum(s => s.TotalCount);
            var correctCount = answers.Count > 0 ? answers.Count(a => a.IsCorrect) : sections.Sum(s => s.CorrectCount);
            var computedScore = totalQuestions > 0 ? Math.Round(correctCount * 100d / totalQuestions, 2) : 0d;
            var overallScore = attempt.TotalScore ?? computedScore;

            var skillThresholds = await ResolveSkillThresholdsAsync(
                breakdowns.Select(breakdown => breakdown.JlptLevelId), cancellationToken);
            ApplyMinimumSkillThresholdsFromSections(breakdowns, sections, skillThresholds);

            var outcome = EvaluateLevelOutcomeFromBreakdowns(breakdowns, catalogLevels);
            var singleLevelTargetId = breakdowns.Count == 1 && breakdowns[0].JlptLevelId > 0
                ? breakdowns[0].JlptLevelId
                : (int?)null;
            var isComprehensiveLegacy = breakdowns.Count > 1;

            return new PlacementTestResultResponse
            {
                AttemptId = attempt.Id,
                AttemptType = AttemptTypePlacement,
                Status = StatusCompleted,
                StartedAt = startedUtc,
                DurationSeconds = durationSec,
                SubmittedAt = submittedUtc,
                AssessmentTargetLevelId = singleLevelTargetId,
                IsComprehensiveAssessment = isComprehensiveLegacy,
                IsShortenedAssessment = false,
                TotalScore = overallScore,
                CorrectCount = correctCount,
                NotStudiedCount = 0,
                TotalQuestions = totalQuestions,
                AssessedJlptLevelId = outcome.AssessedLevelId,
                AssessedJlptLevelName = outcome.AssessedLevelName,
                RecommendedTargetJlptLevelId = breakdowns.Count == 1
                    ? breakdowns[0].JlptLevelId
                    : outcome.RecommendedTargetLevelId,
                RecommendedTargetJlptLevelName = breakdowns.Count == 1
                    ? breakdowns[0].JlptLevelName
                    : outcome.RecommendedTargetLevelName,
                WrongQuestionIds = answers.Where(a => !a.IsCorrect).Select(a => a.MockQuestionId).OrderBy(x => x).ToList(),
                LevelBreakdowns = outcome.LevelBreakdowns,
                Sections = sections,
                IsLegacyRecovered = true,
                HasCompleteSkillData = sections.Count > 0,
            };
        }

        private async Task<List<MockTestAnswer>> LoadAttemptAnswerRowsAsync(
            int attemptId,
            CancellationToken cancellationToken)
            => await unitOfWork.MockTestAnswers.Query()
                .Where(answer => answer.MockTestAttemptId == attemptId)
                .ToListAsync(cancellationToken);

        /// <summary>
        /// Rebuilds only the legacy recovery graph from explicit columns. The repository Include query
        /// materializes shadow metadata columns that are absent in some deployed databases.
        /// </summary>
        private async Task<List<MockTestAnswer>> LoadAttemptAnswersForLegacyRecoveryAsync(
            int attemptId,
            CancellationToken cancellationToken)
        {
            var answers = await LoadAttemptAnswerRowsAsync(attemptId, cancellationToken);
            if (answers.Count == 0)
            {
                return answers;
            }

            var questionIds = answers.Select(answer => answer.MockQuestionId).Distinct().ToArray();
            var questionRows = await unitOfWork.MockQuestions.Query()
                .Where(question => questionIds.Contains(question.Id))
                .Select(question => new
                {
                    QuestionId = question.Id,
                    question.AudioUrl,
                    PassageAudioUrl = question.Passage == null ? null : question.Passage.AudioUrl,
                    SectionId = question.MockTestSection == null ? (int?)null : question.MockTestSection.Id,
                    SectionTitle = question.MockTestSection == null ? null : question.MockTestSection.Title,
                    SectionSortOrder = question.MockTestSection == null ? (int?)null : question.MockTestSection.SortOrder,
                    CertificateSectionCode = question.MockTestSection == null
                        ? null : question.MockTestSection.CertificateSection.Code,
                    LanguageSkillId = question.MockTestSection == null ? (int?)null : question.MockTestSection.LanguageSkillId,
                    LanguageSkillName = question.MockTestSection == null ? null : question.MockTestSection.LanguageSkill.Name,
                    LanguageSkillCode = question.MockTestSection == null ? null : question.MockTestSection.LanguageSkill.Code,
                    MockTestId = question.MockTestSection == null ? (int?)null : question.MockTestSection.MockTestId,
                    CertificateLevelId = question.MockTestSection == null
                        ? (int?)null
                        : question.MockTestSection.MockTest.CertificateLevelId,
                    CertificateLevelCode = question.MockTestSection == null
                        ? null
                        : question.MockTestSection.MockTest.CertificateLevel.Code,
                })
                .ToListAsync(cancellationToken);

            var rowsByQuestionId = questionRows.ToDictionary(row => row.QuestionId);
            foreach (var answer in answers)
            {
                if (!rowsByQuestionId.TryGetValue(answer.MockQuestionId, out var row))
                {
                    continue;
                }

                MockTestSection? section = null;
                if (row.SectionId.HasValue)
                {
                    var levelId = row.CertificateLevelId ?? 0;
                    var test = new MockTest
                    {
                        Id = row.MockTestId ?? 0,
                        CertificateLevelId = levelId,
                        CertificateLevel = new CertificateLevel
                        {
                            Id = levelId,
                            Code = row.CertificateLevelCode ?? string.Empty,
                        },
                    };
                    var skillId = row.LanguageSkillId ?? 0;
                    section = new MockTestSection
                    {
                        Id = row.SectionId.Value,
                        Title = row.SectionTitle ?? string.Empty,
                        SortOrder = row.SectionSortOrder ?? 0,
                        MockTestId = row.MockTestId ?? 0,
                        MockTest = test,
                        LanguageSkillId = skillId,
                        LanguageSkill = new LanguageSkill
                        {
                            Id = skillId,
                            Name = row.LanguageSkillName ?? string.Empty,
                            Code = row.LanguageSkillCode ?? string.Empty,
                        },
                    };
                }

                answer.MockQuestion = new MockQuestion
                {
                    Id = row.QuestionId,
                    AudioUrl = !string.IsNullOrWhiteSpace(row.AudioUrl) ? row.AudioUrl : row.PassageAudioUrl,
                    MockTestSectionId = row.SectionId,
                    MockTestSection = section,
                };
            }

            return answers;
        }

        private static (List<MockTestSectionResult> Entities, List<SectionResultItem> Responses, double OverallScore)
            BuildSectionResultsFromSnapshot(
                int attemptId,
                List<PlacementSnapshotQuestionItem> questions)
        {
            var grouped = questions
                .GroupBy(q => (
                    q.MockTestSectionId,
                    q.CertificateSectionCode,
                    q.SectionTitle,
                    q.SectionOrder,
                    q.LanguageSkillName,
                    q.LanguageSkillCode,
                    q.JlptLevelId,
                    q.JlptLevelName))
                .OrderBy(g => g.Key.SectionOrder)
                .ThenBy(g => g.Key.MockTestSectionId)
                .Select(g =>
                {
                    var total = g.Count();
                    var correct = g.Count(q => q.IsCorrect);
                    var score = total == 0 ? 0d : Math.Round(correct * 100d / total, 2);
                    return (
                        SectionId: g.Key.MockTestSectionId,
                        CertificateSectionCode: g.Key.CertificateSectionCode,
                        SectionTitle: g.Key.SectionTitle,
                        LanguageSkillName: g.Key.LanguageSkillName,
                        LanguageSkillCode: g.Key.LanguageSkillCode,
                        JlptLevelId: g.Key.JlptLevelId,
                        JlptLevelName: g.Key.JlptLevelName,
                        HasAudioEvidence: g.All(HasAudioOrRecordedResponse),
                        Correct: correct,
                        Total: total,
                        Score: score);
                })
                .ToList();

            var entities = grouped
                .Where(g => g.SectionId > 0)
                .Select(g => new MockTestSectionResult
                {
                    MockTestAttemptId = attemptId,
                    MockTestSectionId = g.SectionId,
                    CorrectCount = g.Correct,
                    TotalCount = g.Total,
                    ScorePercent = g.Score,
                })
                .ToList();

            var responses = grouped.Select(g => new SectionResultItem
            {
                MockTestSectionId = g.SectionId,
                CertificateSectionCode = g.CertificateSectionCode,
                SectionTitle = g.SectionTitle,
                LanguageSkillName = g.LanguageSkillName,
                LanguageSkillCode = g.LanguageSkillCode,
                JlptLevelId = g.JlptLevelId,
                JlptLevelName = g.JlptLevelName,
                HasAudioEvidence = g.HasAudioEvidence,
                CorrectCount = g.Correct,
                TotalCount = g.Total,
                Score = g.Score,
                ScorePercent = g.Score,
            }).ToList();

            var totalCorrect = questions.Count(q => q.IsCorrect);
            var totalCount = questions.Count;
            var overallScore = totalCount == 0 ? 0d : Math.Round(totalCorrect * 100d / totalCount, 2);

            return (entities, responses, overallScore);
        }

        internal static bool TryDeserializeSnapshot(
            string? json,
            out PlacementAttemptSnapshotDocument document)
        {
            document = new PlacementAttemptSnapshotDocument();
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            try
            {
                var parsed = JsonSerializer.Deserialize<PlacementAttemptSnapshotDocument>(json, SnapshotJsonOptions);
                if (parsed is null)
                {
                    return false;
                }

                document = parsed;
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        internal static bool HasUsablePrompt(MockQuestion question)
            => !string.IsNullOrWhiteSpace(question.QuestionText) ||
               !string.IsNullOrWhiteSpace(question.ImageUrl) ||
               !string.IsNullOrWhiteSpace(ResolveQuestionAudioUrl(question));

        internal static string? ResolveQuestionAudioUrl(MockQuestion question)
            => !string.IsNullOrWhiteSpace(question.AudioUrl)
                ? question.AudioUrl
                : question.Passage?.AudioUrl;

        internal static void SecureShuffle<T>(IList<T> items)
        {
            for (var index = items.Count - 1; index > 0; index--)
            {
                var swapIndex = RandomNumberGenerator.GetInt32(index + 1);
                (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
            }
        }

        private static bool IsSupportedLevel(string? levelCode)
        {
            var normalized = NormalizeLevelCode(levelCode);
            return normalized is "N5" or "N4" or "N3" or "N2" or "N1"
                or "10-KYU" or "9-KYU" or "8-KYU" or "7-KYU" or "6-KYU" or "5-KYU"
                or "LV1-3" or "LV4-6" or "LV7-8" or "LV9-10";
        }

        private static bool IsSupportedAssessmentLevelCode(string? levelCode)
        {
            var normalized = NormalizeLevelCode(levelCode);
            return normalized is "N5" or "N4" or "N3" or "N2"
                or "10-KYU" or "9-KYU" or "8-KYU" or "7-KYU" or "6-KYU" or "5-KYU"
                or "LV1-3" or "LV4-6" or "LV7-8" or "LV9-10";
        }

        private static string GetCertificateFamily(string? levelCode)
        {
            var normalized = NormalizeLevelCode(levelCode);
            if (normalized is "10-KYU" or "9-KYU" or "8-KYU" or "7-KYU" or "6-KYU" or "5-KYU")
                return "KANKEN";
            if (normalized is "LV1-3" or "LV4-6" or "LV7-8" or "LV9-10")
                return "JSST";
            return "JLPT";
        }

        private async Task PopulatePlacementResultDetailsAsync(
            PlacementTestResultResponse result, int userId, string? snapshotJson, CancellationToken cancellationToken)
        {
            // Class quiz: per-question correctness stays hidden here; the quiz result API applies the release policy.
            if (TryDeserializeSnapshot(snapshotJson, out var quizSnapshot)
                && string.Equals(quizSnapshot.Purpose, ClassQuizPurpose, StringComparison.Ordinal))
            {
                result.AttemptType = ClassQuizPurpose;
                result.WrongQuestionIds = [];
                return;
            }
            var goal = await unitOfWork.UserAccounts.GetWithLearningGoalAsync(userId, cancellationToken);
            var targetCode = goal?.TargetCertificateLevel?.Code;
            if (string.IsNullOrWhiteSpace(targetCode) && goal?.TargetCertificateLevelId is int goalLevelId)
                targetCode = (await unitOfWork.CertificateLevels.GetByIdAsync(goalLevelId, cancellationToken))?.Code;
            var resultTargetCode = result.LevelBreakdowns.FirstOrDefault(
                level => level.JlptLevelId == result.AssessmentTargetLevelId)?.JlptLevelName;
            var effectiveConfig = await ResolvePlacementConfigAsync(result.AssessmentTargetLevelId, cancellationToken);
            if (TryDeserializeSnapshot(snapshotJson, out var resultSnapshot) &&
                resultSnapshot.ChartConfig is { Skills.Count: > 0 })
            {
                result.ChartConfig = resultSnapshot.ChartConfig;
            }
            else
            {
                result.ChartConfig = BuildChartConfig(effectiveConfig);
            }

            var minSamplesBySkill = effectiveConfig.Skills
                .Where(s => s.IncludeInAssessment && s.MinimumQuestionsRequired > 0)
                .GroupBy(s => s.NormalizedSkillCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().MinimumQuestionsRequired, StringComparer.OrdinalIgnoreCase);
            var minimumScorePercentBySkill = effectiveConfig.Skills
                .Where(s => s.IncludeInAssessment)
                .GroupBy(s => s.NormalizedSkillCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().MinimumScorePercent, StringComparer.OrdinalIgnoreCase);

            var assessmentReferenceCode = NormalizeLevelCode(resultTargetCode ?? targetCode ?? result.AssessedJlptLevelName);
            if (!string.IsNullOrWhiteSpace(assessmentReferenceCode))
            {
                var skillEvidence = TryGetSkillEvidenceFromSnapshot(snapshotJson)
                    ?? (result.Sections is { Count: > 0 } ? result.Sections : null);
                if (JlptCurriculum.Rank(assessmentReferenceCode) > 0)
                {
                    result.SkillAssessments = JlptSkillAssessmentPolicy.Assess(result,
                        assessmentReferenceCode,
                        skillEvidence,
                        minSamplesBySkill,
                        minimumScorePercentBySkill: minimumScorePercentBySkill);
                }
                else
                {
                    result.SkillAssessments = AssessNonJlptCertificateSkills(
                        result,
                        assessmentReferenceCode,
                        effectiveConfig,
                        skillEvidence);
                }
            }

            if (result.IsMiniAssessment)
                return;

            var attempts = await LoadUserPlacementAttemptsAsync(userId, cancellationToken);
            var scopeId = result.AssessmentTargetLevelId;
            if (GetLatestResultForScope(attempts, scopeId)?.AttemptId != result.AttemptId)
                return;

            if (FindCanonicalActiveAttempt(attempts, EnsureUtc(UtcNowProvider()), null, anyScope: true) is not null)
            {
                result.FollowUpUnavailableReason = "TARGET_ASSESSMENT_IN_PROGRESS";
                return;
            }

            var allowance = await GetAttemptAllowanceAsync(userId, scopeId, EnsureUtc(UtcNowProvider()), cancellationToken);
            result.CanRetake = !allowance.PendingSubmissionAttemptId.HasValue;
        }

        // Placement needs a small, detached read model. Selecting scalar columns avoids materializing
        // legacy EF shadow metadata (PublishStatus/PublishedAt/RightsStatus) absent from this schema.
        private async Task<List<MockTest>> LoadPlacementTestBankAsync(CancellationToken cancellationToken)
        {
            var testRows = await unitOfWork.MockTests.Query().AsNoTracking()
                .Where(test => !test.IsDeleted && test.ExamKind == ExamKind.Placement && !test.IsArchivedVersion)
                .OrderBy(test => test.Id)
                .Select(test => new
                {
                    test.Id, test.CertificateLevelId, test.ExamKind, test.IsManagedWorkflow,
                    LevelId = test.CertificateLevel.Id,
                    LevelCode = test.CertificateLevel.Code,
                    LevelIsDeleted = test.CertificateLevel.IsDeleted,
                }).ToListAsync(cancellationToken);
            var tests = testRows.Select(row => new MockTest
            {
                Id = row.Id,
                CertificateLevelId = row.CertificateLevelId,
                ExamKind = row.ExamKind,
                IsManagedWorkflow = row.IsManagedWorkflow,
                CertificateLevel = new CertificateLevel
                {
                    Id = row.LevelId, Code = row.LevelCode, IsDeleted = row.LevelIsDeleted,
                },
                Sections = [],
            }).ToList();
            if (tests.Count == 0) return tests;

            var testById = tests.ToDictionary(test => test.Id);
            var testIds = testById.Keys.ToArray();
            var sectionRows = await unitOfWork.MockTestSections.Query().AsNoTracking()
                .Where(section => testIds.Contains(section.MockTestId) && !section.IsDeleted)
                .Select(section => new
                {
                    section.Id, section.MockTestId, section.Title, section.SortOrder,
                    section.LanguageSkillId,
                    SkillName = section.LanguageSkill.Name,
                    SkillCode = section.LanguageSkill.Code,
                    CertificateSectionCode = section.CertificateSection.Code,
                }).ToListAsync(cancellationToken);
            var sectionById = new Dictionary<int, MockTestSection>();
            foreach (var row in sectionRows)
            {
                var section = new MockTestSection
                {
                    Id = row.Id, MockTestId = row.MockTestId, Title = row.Title,
                    SortOrder = row.SortOrder,
                    LanguageSkillId = row.LanguageSkillId,
                    LanguageSkill = new LanguageSkill { Id = row.LanguageSkillId, Name = row.SkillName, Code = row.SkillCode },
                    CertificateSection = new CertificateSection { Code = row.CertificateSectionCode },
                    Questions = [],
                };
                testById[row.MockTestId].Sections!.Add(section);
                sectionById.Add(row.Id, section);
            }
            if (sectionById.Count == 0) return tests;

            var sectionIds = sectionById.Keys.ToArray();
            var questionRows = await unitOfWork.MockQuestions.Query().AsNoTracking()
                .Where(question => question.MockTestSectionId.HasValue &&
                    sectionIds.Contains(question.MockTestSectionId.Value) && !question.IsDeleted)
                .Select(question => new
                {
                    question.Id, SectionId = question.MockTestSectionId!.Value,
                    question.QuestionText, question.QuestionType, question.InteractionDataJson,
                    question.AnswerKeyJson, question.AudioUrl, question.ImageUrl,
                    question.SortOrder, question.PassageId,
                    PassageTitle = question.Passage == null ? null : question.Passage.Title,
                    PassageText = question.Passage == null ? null : question.Passage.PassageText,
                    PassageInstructions = question.Passage == null ? null : question.Passage.Instructions,
                    PassageAudioUrl = question.Passage == null ? null : question.Passage.AudioUrl,
                    PassageImageUrl = question.Passage == null ? null : question.Passage.ImageUrl,
                    PassageIsDeleted = question.Passage != null && question.Passage.IsDeleted,
                }).ToListAsync(cancellationToken);
            var questionById = new Dictionary<int, MockQuestion>();
            foreach (var row in questionRows)
            {
                var question = new MockQuestion
                {
                    Id = row.Id, MockTestSectionId = row.SectionId,
                    QuestionText = row.QuestionText, QuestionType = row.QuestionType,
                    InteractionDataJson = row.InteractionDataJson, AnswerKeyJson = row.AnswerKeyJson,
                    AudioUrl = row.AudioUrl, ImageUrl = row.ImageUrl, SortOrder = row.SortOrder,
                    PassageId = row.PassageId,
                    Passage = row.PassageId.HasValue ? new ContentPassage
                    {
                        Id = row.PassageId.Value, Title = row.PassageTitle ?? string.Empty,
                        PassageText = row.PassageText, Instructions = row.PassageInstructions,
                        AudioUrl = row.PassageAudioUrl, ImageUrl = row.PassageImageUrl,
                        IsDeleted = row.PassageIsDeleted,
                    } : null,
                    Options = [],
                };
                sectionById[row.SectionId].Questions!.Add(question);
                questionById.Add(row.Id, question);
            }
            if (questionById.Count == 0) return tests;

            var questionIds = questionById.Keys.ToArray();
            var optionRows = await unitOfWork.MockQuestionOptions.Query().AsNoTracking()
                .Where(option => questionIds.Contains(option.MockQuestionId) && !option.IsDeleted)
                .Select(option => new
                {
                    option.Id, option.MockQuestionId, option.OptionText,
                    option.ImageUrl, option.IsCorrect, option.SortOrder,
                }).ToListAsync(cancellationToken);
            foreach (var row in optionRows)
                questionById[row.MockQuestionId].Options!.Add(new MockQuestionOption
                {
                    Id = row.Id, MockQuestionId = row.MockQuestionId,
                    OptionText = row.OptionText, ImageUrl = row.ImageUrl,
                    IsCorrect = row.IsCorrect, SortOrder = row.SortOrder,
                });
            return tests;
        }

        private async Task<List<int>> GetAvailableAssessmentLevelIdsAsync(CancellationToken cancellationToken)
        {
            var levels = (await unitOfWork.CertificateLevels.GetAllAsync(cancellationToken))
                .Where(l => !l.IsDeleted && IsSupportedAssessmentLevelCode(NormalizeLevelCode(l.Code)))
                .ToList();

            // Status only needs question counts per section. Project scalar fields so EF does not
            // materialize the whole MockTest (and query unrelated columns such as PublishStatus).
            var approvedTestIds = ContentAuthoring.MockContentReviewState.ApprovedExamIds(unitOfWork);
            var questions = await unitOfWork.MockQuestions.Query().AsNoTracking()
                .Where(q => !q.IsDeleted && q.MockTestSection != null && !q.MockTestSection.IsDeleted
                    && !q.MockTestSection.MockTest.IsDeleted
                    && q.MockTestSection.MockTest.ExamKind == ExamKind.Placement
                    && !q.MockTestSection.MockTest.IsArchivedVersion
                    && (!q.MockTestSection.MockTest.IsManagedWorkflow ||
                        approvedTestIds.Contains(q.MockTestSection.MockTestId)))
                .Select(q => new
                {
                    SectionId = q.MockTestSection!.Id,
                    LevelId = q.MockTestSection.MockTest.CertificateLevelId,
                    LanguageSkillId = q.MockTestSection.LanguageSkillId,
                    SkillName = q.MockTestSection.LanguageSkill.Name,
                    SkillCode = q.MockTestSection.LanguageSkill.Code,
                    q.QuestionType,
                    q.QuestionText,
                    q.InteractionDataJson,
                    q.AnswerKeyJson,
                    q.ImageUrl,
                    q.AudioUrl,
                    PassageAudioUrl = q.Passage == null ? null : q.Passage.AudioUrl,
                    OptionCount = q.Options!.Count(o => !o.IsDeleted),
                })
                .ToListAsync(cancellationToken);

            var validCountsByLevel = new Dictionary<int, List<(int LanguageSkillId, string SkillName, string? SkillCode, int ValidCount)>>();
            foreach (var section in questions.GroupBy(q => q.SectionId))
            {
                var first = section.First();
                var code = NormalizeLevelCode(levels.FirstOrDefault(l => l.Id == first.LevelId)?.Code);
                if (!IsSupportedLevel(code)) continue;
                var validCount = section.Count(q =>
                    (!string.IsNullOrWhiteSpace(q.QuestionText) ||
                     !string.IsNullOrWhiteSpace(q.ImageUrl) ||
                     !string.IsNullOrWhiteSpace(q.AudioUrl) ||
                     !string.IsNullOrWhiteSpace(q.PassageAudioUrl)) &&
                    (SentenceOrdering.IsType(q.QuestionType) ||
                     (IsInteractivePlacementQuestionType(q.QuestionType) &&
                      !string.IsNullOrWhiteSpace(q.InteractionDataJson) &&
                      !string.IsNullOrWhiteSpace(q.AnswerKeyJson)) ||
                     q.OptionCount >= 2));
                if (validCount <= 0) continue;
                if (!validCountsByLevel.TryGetValue(first.LevelId, out var list))
                {
                    list = [];
                    validCountsByLevel[first.LevelId] = list;
                }
                list.Add((first.LanguageSkillId, first.SkillName, first.SkillCode, validCount));
            }

            var availableIds = new List<int>();
            foreach (var level in levels
                .OrderBy(l => l.CertificateTypeId)
                .ThenBy(l => GetLevelRank(NormalizeLevelCode(l.Code))))
            {
                if (!validCountsByLevel.TryGetValue(level.Id, out var sectionCounts) || sectionCounts.Count == 0)
                    continue;
                var config = await ResolvePlacementConfigAsync(level.Id, cancellationToken);
                var requiredRules = config.Skills.Where(s => s.IncludeInAssessment && !s.IsOptional).ToList();
                var rulesToCheck = requiredRules.Count > 0
                    ? requiredRules
                    : config.Skills.Where(s => s.IncludeInAssessment).ToList();
                if (rulesToCheck.Count == 0) continue;

                var allSatisfied = rulesToCheck.All(rule =>
                {
                    var totalValid = sectionCounts
                        .Where(sc => IsCandidateMatchingRule(rule, sc.LanguageSkillId, sc.SkillName, sc.SkillCode))
                        .Sum(sc => sc.ValidCount);
                    var threshold = Math.Max(1, rule.MinimumQuestionsRequired);
                    return totalValid >= threshold;
                });

                if (allSatisfied)
                    availableIds.Add(level.Id);
            }

            return availableIds.Distinct().ToList();
        }

        /// <summary>
        /// Completed attempts in the same quota scope as <see cref="GetAttemptAllowanceAsync"/> (same snapshot rules), numbered by
        /// start order so "Lần 1/Lần 2" never changes after refresh or a later attempt. Read-only; scores are the stored ones.
        /// </summary>
        private async Task<List<PlacementScopeAttemptResponse>> GetScopeCompletedAttemptsAsync(int userId, int? scopeLevelId,
            CancellationToken cancellationToken)
        {
            var attempts = await unitOfWork.MockTestAttempts.Query().AsNoTracking()
                .Where(attempt => attempt.UserId == userId && attempt.AttemptKind == AttemptKind.Placement)
                .OrderBy(attempt => attempt.Id)
                .Select(attempt => new { attempt.Id, attempt.IsDeleted, attempt.IsCompleted, attempt.SubmittedAt, attempt.TotalScore, attempt.QuestionSnapshotJson })
                .ToListAsync(cancellationToken);
            var result = new List<PlacementScopeAttemptResponse>();
            var number = 0;
            foreach (var attempt in attempts)
            {
                if (!TryDeserializeSnapshot(attempt.QuestionSnapshotJson, out var snapshot) ||
                    snapshot.ParentAssessmentAttemptId.HasValue ||
                    !HasValidSnapshotQuestions(snapshot.Questions) ||
                    snapshot.AssessmentTargetLevelId != scopeLevelId) continue;
                number++;
                if (attempt.IsCompleted && !attempt.IsDeleted)
                    result.Add(new PlacementScopeAttemptResponse(attempt.Id, number,
                        attempt.SubmittedAt is { } sub ? EnsureUtc(sub) : null, attempt.TotalScore));
            }
            return result;
        }

        private async Task<PlacementAttemptAllowance> GetAttemptAllowanceAsync(int userId, int? scopeLevelId,
            DateTime now, CancellationToken cancellationToken)
        {
            // Include replaced attempts so changing goals or modes cannot reset an existing scope's allowance.
            var attempts = await unitOfWork.MockTestAttempts.Query().AsNoTracking()
                .Where(attempt => attempt.UserId == userId && attempt.AttemptKind == AttemptKind.Placement)
                .OrderByDescending(attempt => attempt.Id)
                .Select(attempt => new { attempt.Id, attempt.IsDeleted, attempt.IsCompleted, attempt.ExpiresAt, attempt.QuestionSnapshotJson })
                .ToListAsync(cancellationToken);
            var started = 0;
            int? pendingSubmissionId = null;
            foreach (var attempt in attempts)
            {
                if (!TryDeserializeSnapshot(attempt.QuestionSnapshotJson, out var snapshot) ||
                    snapshot.ParentAssessmentAttemptId.HasValue ||
                    !HasValidSnapshotQuestions(snapshot.Questions)) continue;

                if (pendingSubmissionId is null && !attempt.IsDeleted && !attempt.IsCompleted &&
                    EnsureUtc(attempt.ExpiresAt ?? snapshot.ExpiresAt) <= now)
                    pendingSubmissionId = attempt.Id;

                if (snapshot.AssessmentTargetLevelId == scopeLevelId)
                    started++;
            }

            _ = groupPolicies;
            return new PlacementAttemptAllowance(0, started, UnlimitedPlacementAttempts, pendingSubmissionId);
        }

        private static ApiResponse<PlacementAttemptSnapshotResponse>? CheckStartAllowance(
            PlacementAttemptAllowance allowance, PlacementTestResultResponse? latest, bool retake)
        {
            if (allowance.PendingSubmissionAttemptId.HasValue)
                return ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                    "Hãy nộp lượt đã hết giờ để xem kết quả.", HttpStatusCode.Conflict, "PLACEMENT_PENDING_SUBMISSION");
            if (!retake && latest is not null)
                return ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                    "Hãy mở kết quả đánh giá hiện tại hoặc chọn Đánh giá lại để làm lượt mới.",
                    HttpStatusCode.Conflict, "PLACEMENT_RETAKE_NOT_AVAILABLE");
            return null;
        }

        private static PlacementTestResultResponse? GetLatestResultForScope(IEnumerable<MockTestAttempt> attempts, int? scopeLevelId) =>
            attempts.Where(attempt => attempt.IsCompleted)
                .OrderByDescending(attempt => attempt.SubmittedAt ?? attempt.StartedAt)
                .ThenByDescending(attempt => attempt.Id)
                .Select(RecoverResultFromCompletedAttempt)
                .FirstOrDefault(result => result is { IsMiniAssessment: false } && result.AssessmentTargetLevelId == scopeLevelId);

        private static PlacementTestResultResponse? GetLatestTargetResult(IEnumerable<MockTestAttempt> attempts, int targetId)
            => GetLatestResultForScope(attempts, targetId);

        private static string NormalizeLevelCode(string? rawCode)
        {
            var trimmed = (rawCode ?? string.Empty).Trim().ToUpperInvariant();
            if (trimmed.StartsWith("KANKEN ", StringComparison.Ordinal))
                trimmed = trimmed["KANKEN ".Length..].Trim();
            if (trimmed.StartsWith("JSST ", StringComparison.Ordinal))
                trimmed = trimmed["JSST ".Length..].Trim();

            return trimmed switch
            {
                "N5" or "JLPT N5" => "N5",
                "N4" or "JLPT N4" => "N4",
                "N3" or "JLPT N3" => "N3",
                "N2" or "JLPT N2" => "N2",
                "N1" or "JLPT N1" => "N1",
                "10-KYU" or "10KYU" or "10級" => "10-KYU",
                "9-KYU" or "9KYU" or "9級" => "9-KYU",
                "8-KYU" or "8KYU" or "8級" => "8-KYU",
                "7-KYU" or "7KYU" or "7級" => "7-KYU",
                "6-KYU" or "6KYU" or "6級" => "6-KYU",
                "5-KYU" or "5KYU" or "5級" => "5-KYU",
                "LV1-3" or "LEVEL 1-3" => "LV1-3",
                "LV4-6" or "LEVEL 4-6" => "LV4-6",
                "LV7-8" or "LEVEL 7-8" => "LV7-8",
                "LV9-10" or "LEVEL 9-10" => "LV9-10",
                _ => trimmed,
            };
        }

        private static int GetLevelRank(string? code) => NormalizeLevelCode(code) switch
        {
            "N5" => 1,
            "N4" => 2,
            "N3" => 3,
            "N2" => 4,
            "N1" => 5,
            "10-KYU" => 1,
            "9-KYU" => 2,
            "8-KYU" => 3,
            "7-KYU" => 4,
            "6-KYU" => 5,
            "5-KYU" => 6,
            "LV1-3" => 1,
            "LV4-6" => 2,
            "LV7-8" => 3,
            "LV9-10" => 4,
            _ => 99,
        };

        private static bool IsInteractivePlacementQuestionType(string? questionType)
            => string.Equals(questionType, QuestionTypeKanjiHandwriting, StringComparison.OrdinalIgnoreCase)
               || string.Equals(questionType, QuestionTypeSpeakingPrompt, StringComparison.OrdinalIgnoreCase);

        private static bool HasTtsAudioScript(string? interactionDataJson)
        {
            var element = TryParseJsonElement(interactionDataJson);
            if (element is not { ValueKind: JsonValueKind.Object } obj) return false;
            return obj.TryGetProperty("audioScript", out var scriptProp)
                   && scriptProp.ValueKind == JsonValueKind.String
                   && !string.IsNullOrWhiteSpace(scriptProp.GetString());
        }

        private static bool HasValidInteractiveData(string? questionType, string? interactionDataJson, string? answerKeyJson)
        {
            if (!IsInteractivePlacementQuestionType(questionType)) return false;
            var interaction = TryParseJsonElement(interactionDataJson);
            var answerKey = TryParseJsonElement(answerKeyJson);
            return interaction is { ValueKind: JsonValueKind.Object }
                && answerKey is { ValueKind: JsonValueKind.Object };
        }

        private static JsonElement? TryParseJsonElement(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static bool GradeInteractiveQuestion(PlacementSnapshotQuestionItem question)
        {
            if (question.SelectedOptionId == NotStudiedOptionId) return false;
            var response = TryParseJsonElement(question.StructuredResponseJson);
            var answerKey = TryParseJsonElement(question.AnswerKeyJson);
            if (response is not { ValueKind: JsonValueKind.Object } respObj ||
                answerKey is not { ValueKind: JsonValueKind.Object } keyObj)
            {
                return false;
            }

            if (string.Equals(question.QuestionType, QuestionTypeKanjiHandwriting, StringComparison.OrdinalIgnoreCase))
            {
                var recognized = respObj.TryGetProperty("recognizedChar", out var charProp) && charProp.ValueKind == JsonValueKind.String
                    ? (charProp.GetString() ?? string.Empty).Trim()
                    : string.Empty;
                if (string.IsNullOrWhiteSpace(recognized)) return false;

                var accepted = new HashSet<string>(StringComparer.Ordinal);
                if (keyObj.TryGetProperty("targetChar", out var targetProp) && targetProp.ValueKind == JsonValueKind.String)
                {
                    var target = (targetProp.GetString() ?? string.Empty).Trim();
                    if (!string.IsNullOrWhiteSpace(target)) accepted.Add(target);
                }
                if (keyObj.TryGetProperty("acceptedChars", out var acceptedProp) && acceptedProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in acceptedProp.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            var val = (item.GetString() ?? string.Empty).Trim();
                            if (!string.IsNullOrWhiteSpace(val)) accepted.Add(val);
                        }
                    }
                }
                return accepted.Contains(recognized);
            }

            if (string.Equals(question.QuestionType, QuestionTypeSpeakingPrompt, StringComparison.OrdinalIgnoreCase))
            {
                var transcript = respObj.TryGetProperty("transcript", out var trProp) && trProp.ValueKind == JsonValueKind.String
                    ? trProp.GetString() ?? string.Empty
                    : string.Empty;
                var normalized = NormalizeJapaneseSpeechText(transcript);
                if (string.IsNullOrEmpty(normalized) || !ContainsJapaneseCharacter(normalized))
                    return false;

                var minLength = keyObj.TryGetProperty("minCharLength", out var minLenProp) && minLenProp.TryGetInt32(out var ml)
                    ? Math.Max(2, ml)
                    : 4;
                if (normalized.Length < minLength) return false;

                var expectedKeywords = new List<string>();
                if (keyObj.TryGetProperty("expectedKeywords", out var kwProp) && kwProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in kwProp.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            var normKw = NormalizeJapaneseSpeechText(item.GetString() ?? string.Empty);
                            if (!string.IsNullOrEmpty(normKw)) expectedKeywords.Add(normKw);
                        }
                    }
                }

                if (expectedKeywords.Count == 0) return true;

                var minKeywordMatches = keyObj.TryGetProperty("minKeywordMatches", out var minKwProp) && minKwProp.TryGetInt32(out var mkm)
                    ? Math.Max(1, mkm)
                    : 1;
                var matched = expectedKeywords.Count(kw => normalized.Contains(kw, StringComparison.Ordinal));
                return matched >= minKeywordMatches || normalized.Length >= Math.Max(minLength + 6, 12);
            }

            return false;
        }

        private static string NormalizeJapaneseSpeechText(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var chars = new List<char>(raw.Length);
            foreach (var ch in raw.Trim())
            {
                if (char.IsWhiteSpace(ch) || ch is '。' or '、' or '？' or '！' or '「' or '」' or '・' or ',' or '.' or '?' or '!' or '…' or 'ー' or '-')
                    continue;
                // Convert Katakana (ァ..ヶ) to Hiragana (ぁ..ゖ) for reading-resilient comparison
                if (ch is >= '\u30A1' and <= '\u30F6')
                    chars.Add((char)(ch - 0x60));
                else
                    chars.Add(char.ToLowerInvariant(ch));
            }
            return new string(chars.ToArray());
        }

        private static bool ContainsJapaneseCharacter(string text)
        {
            foreach (var ch in text)
            {
                if ((ch is >= '\u3040' and <= '\u309F') || // Hiragana
                    (ch is >= '\u30A0' and <= '\u30FF') || // Katakana
                    (ch is >= '\u4E00' and <= '\u9FFF'))   // CJK Kanji
                {
                    return true;
                }
            }
            return false;
        }

        internal static List<RikiPath.Application.Responses.LearningPaths.LearningPathSectionAssessmentResponse> AssessNonJlptCertificateSkills(
            PlacementTestResultResponse placement,
            string targetCode,
            EffectivePlacementAssessmentConfig effectiveConfig,
            IReadOnlyList<SectionResultItem>? skillEvidence)
        {
            var sectionsPool = skillEvidence ?? placement.Sections ?? [];
            var skillRules = effectiveConfig.Skills
                .Where(s => s.IncludeInAssessment)
                .OrderBy(s => s.AssessmentOrder)
                .ThenBy(s => s.LanguageSkillId)
                .ToList();

            var results = new List<RikiPath.Application.Responses.LearningPaths.LearningPathSectionAssessmentResponse>();
            foreach (var rule in skillRules)
            {
                var skillCode = rule.NormalizedSkillCode;
                var label = string.IsNullOrWhiteSpace(rule.DisplayLabel) ? rule.LanguageSkillName : rule.DisplayLabel;
                var minSample = Math.Max(1, rule.MinimumQuestionsRequired);
                var passThreshold = Math.Clamp(rule.MinimumScorePercent, 0d, 100d);

                var matchingSections = sectionsPool
                    .Where(s =>
                        string.Equals(NormalizePlacementSkillCode(s.LanguageSkillCode, s.LanguageSkillName), skillCode, StringComparison.OrdinalIgnoreCase) &&
                        s.TotalCount > 0 && s.CorrectCount >= 0 && s.CorrectCount <= s.TotalCount)
                    .ToList();

                var total = matchingSections.Sum(s => s.TotalCount);
                var correct = matchingSections.Sum(s => s.CorrectCount);
                var scorePercent = total > 0 ? Math.Round(correct * 100d / total, 2) : (double?)null;
                var sufficient = total >= minSample;
                var passed = sufficient && scorePercent >= passThreshold;

                var levelBreakdowns = total > 0
                    ? new List<RikiPath.Application.Responses.LearningPaths.LearningPathSkillLevelEvidence>
                    {
                        new()
                        {
                            LevelCode = targetCode,
                            CorrectCount = correct,
                            TotalCount = total,
                            ScorePercent = scorePercent ?? 0d,
                            MinimumScorePercent = passThreshold,
                            MeetsPlanningThreshold = passed,
                        }
                    }
                    : [];

                var comment = (sufficient, passed) switch
                {
                    (false, _) => $"{label}: chưa đủ câu hỏi hợp lệ ở {targetCode} để ước lượng năng lực.",
                    (true, false) => $"{label}: đạt {scorePercent:0.#}% (chưa đạt ngưỡng {passThreshold:0.#}%) ở {targetCode}. Nên luyện tập thêm kỹ năng này.",
                    _ => $"{label}: đạt {scorePercent:0.#}%, đáp ứng tốt mục tiêu {targetCode}.",
                };

                var recommendation = skillCode switch
                {
                    "kanji" => "Luyện nhận diện mặt chữ Hán, âm On/Kun, bộ thủ và từ ghép thường gặp theo cấp độ Kanken.",
                    "writing" => "Luyện viết tay Kanji đúng thứ tự nét, cấu trúc cân đối và ôn viết theo cặp từ vựng trong Thư viện Kanji.",
                    "listening" => "Luyện nghe hội thoại thực tế, nắm từ khóa trọng tâm và phản hồi tự nhiên theo tình huống JSST.",
                    "speaking" => "Luyện nói phản xạ tiếng Nhật hằng ngày/công việc, ghi âm kiểm tra phát âm và câu hoàn chỉnh.",
                    _ => $"Tiếp tục luyện tập chuyên sâu kỹ năng {label} theo chuẩn {targetCode}.",
                };

                results.Add(new RikiPath.Application.Responses.LearningPaths.LearningPathSectionAssessmentResponse
                {
                    SkillCode = skillCode,
                    Skill = label,
                    SectionTitle = label,
                    TargetLevelCode = targetCode,
                    HasData = total > 0,
                    HasSufficientEvidence = sufficient,
                    EstimatedLevelCode = passed ? targetCode : null,
                    HighestTestedLevelCode = total > 0 ? targetCode : null,
                    RecommendedStudyLevelCode = sufficient ? targetCode : null,
                    CorrectCount = correct,
                    TotalCount = total,
                    ScorePercent = scorePercent,
                    LevelBreakdowns = levelBreakdowns,
                    Priority = !sufficient ? "needs_assessment" : !passed ? "high" : "maintenance",
                    Comment = comment,
                    Recommendation = recommendation,
                });
            }

            return results;
        }

        private static DateTime EnsureUtc(DateTime value)
            => BusinessDateHelper.EnsureUtc(value);

        public Task<ApiResponse<PlacementAnswerAckResponse>> SavePlacementAnswerAsync(int attemptId, SavePlacementAnswerRequest request, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        public Task<ApiResponse<StartAttemptResponse>> StartAttemptAsync(int practiceTestId, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        public Task<ApiResponse<AttemptResultResponse>> SubmitAttemptAsync(int attemptId, SubmitAttemptRequest request, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        public Task<ApiResponse<AttemptResultResponse>> GetAttemptResultAsync(int attemptId, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        public Task<ApiResponse<List<TestSummaryResponse>>> GetTestsByLevelAsync(int jlptLevelId, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        public Task<ApiResponse<MockTestDetailResponse>> GetPlacementTestDetailAsync(int certificateLevelId, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        public Task<ApiResponse<DetailedAttemptResultResponse>> GetDetailedResultAsync(int attemptId, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        public Task<ApiResponse<List<QuestionReviewCard>>> GetWrongQuestionsReviewSessionAsync(int? practiceTestId = null, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        private async Task<EffectivePlacementAssessmentConfig> ResolvePlacementConfigAsync(
            int? certificateLevelId,
            CancellationToken cancellationToken)
        {
            if (placementConfigService is not null)
                return await placementConfigService.ResolveEffectiveConfigAsync(certificateLevelId, cancellationToken);

            return new EffectivePlacementAssessmentConfig
            {
                ConfigId = null,
                CertificateLevelId = null,
                TimeLimitMinutes = PlacementTimeLimitMinutes,
                MinSkillsForRadarChart = 3,
                Skills =
                [
                    new EffectivePlacementSkillRule
                    {
                        LanguageSkillId = 1, LanguageSkillName = "Vocabulary", LanguageSkillCode = "VOCABULARY",
                        NormalizedSkillCode = "vocabulary", DisplayLabel = "Từ vựng",
                        IncludeInAssessment = true, QuestionCount = PlacementVocabularyQuestions, IsOptional = false,
                        MinimumQuestionsRequired = PlacementAssessmentModePolicy.MinimumQuestionsPerSkillAndLevel,
                        AssessmentOrder = 1, ShowOnResultChart = true, ShowAsZeroWhenMissing = false, ChartDisplayOrder = 1,
                    },
                    new EffectivePlacementSkillRule
                    {
                        LanguageSkillId = 2, LanguageSkillName = "Kanji", LanguageSkillCode = "KANJI",
                        NormalizedSkillCode = "kanji", DisplayLabel = "Kanji (Hán tự)",
                        IncludeInAssessment = true, QuestionCount = PlacementKanjiQuestions, IsOptional = true,
                        MinimumQuestionsRequired = PlacementAssessmentModePolicy.MinimumQuestionsPerSkillAndLevel,
                        AssessmentOrder = 2, ShowOnResultChart = true, ShowAsZeroWhenMissing = true, ChartDisplayOrder = 2,
                    },
                    new EffectivePlacementSkillRule
                    {
                        LanguageSkillId = 3, LanguageSkillName = "Grammar", LanguageSkillCode = "GRAMMAR",
                        NormalizedSkillCode = "grammar", DisplayLabel = "Ngữ pháp",
                        IncludeInAssessment = true, QuestionCount = PlacementGrammarQuestions, IsOptional = false,
                        MinimumQuestionsRequired = PlacementAssessmentModePolicy.MinimumQuestionsPerSkillAndLevel,
                        AssessmentOrder = 3, ShowOnResultChart = true, ShowAsZeroWhenMissing = false, ChartDisplayOrder = 3,
                    },
                    new EffectivePlacementSkillRule
                    {
                        LanguageSkillId = 5, LanguageSkillName = "Reading", LanguageSkillCode = "READING",
                        NormalizedSkillCode = "reading", DisplayLabel = "Đọc hiểu", IsPassageBased = true,
                        IncludeInAssessment = true, QuestionCount = PlacementReadingPassages * PlacementReadingQuestionsPerPassage,
                        PassageCount = PlacementReadingPassages, QuestionsPerPassage = PlacementReadingQuestionsPerPassage,
                        IsOptional = false, MinimumQuestionsRequired = PlacementAssessmentModePolicy.MinimumQuestionsPerSkillAndLevel,
                        AssessmentOrder = 4, ShowOnResultChart = true, ShowAsZeroWhenMissing = false, ChartDisplayOrder = 4,
                    },
                    new EffectivePlacementSkillRule
                    {
                        LanguageSkillId = 4, LanguageSkillName = "Listening", LanguageSkillCode = "LISTENING",
                        NormalizedSkillCode = "listening", DisplayLabel = "Nghe hiểu",
                        IncludeInAssessment = true, QuestionCount = PlacementListeningQuestions, IsOptional = false,
                        MinimumQuestionsRequired = PlacementAssessmentModePolicy.MinimumQuestionsPerSkillAndLevel,
                        AssessmentOrder = 5, ShowOnResultChart = true, ShowAsZeroWhenMissing = false, ChartDisplayOrder = 5,
                    },
                ],
            };
        }

        private PlacementResultChartConfigResponse BuildChartConfig(EffectivePlacementAssessmentConfig config)
        {
            if (placementConfigService is not null)
                return placementConfigService.BuildChartConfigResponse(config);

            return new PlacementResultChartConfigResponse
            {
                AppliedConfigId = config.ConfigId,
                MinSkillsForRadarChart = config.MinSkillsForRadarChart >= 3 ? config.MinSkillsForRadarChart : 3,
                Skills = config.Skills
                    .Where(s => s.ShowOnResultChart)
                    .OrderBy(s => s.ChartDisplayOrder)
                    .ThenBy(s => s.AssessmentOrder)
                    .Select(s => new PlacementResultChartSkillItemResponse
                    {
                        LanguageSkillId = s.LanguageSkillId,
                        SkillCode = s.NormalizedSkillCode,
                        Label = s.DisplayLabel,
                        DisplayOrder = s.ChartDisplayOrder,
                        ShowAsZeroWhenMissing = s.ShowAsZeroWhenMissing,
                    })
                    .ToList(),
            };
        }

        private static EffectivePlacementSkillRule? MatchSkillRule(
            IReadOnlyList<EffectivePlacementSkillRule> rules,
            int languageSkillId,
            string? skillName,
            string? skillCode)
            => rules.FirstOrDefault(r => IsCandidateMatchingRule(r, languageSkillId, skillName, skillCode));

        private static bool IsCandidateMatchingRule(
            EffectivePlacementSkillRule rule,
            int languageSkillId,
            string? skillName,
            string? skillCode)
        {
            if (languageSkillId > 0 && rule.LanguageSkillId > 0 && languageSkillId == rule.LanguageSkillId)
                return true;

            var classified = JlptSkillAssessmentPolicy.Classify(skillName, skillCode);
            if (classified.HasValue && string.Equals(rule.NormalizedSkillCode, classified.Value.ToString(), StringComparison.OrdinalIgnoreCase))
                return true;

            if (!string.IsNullOrWhiteSpace(skillCode) && !string.IsNullOrWhiteSpace(rule.LanguageSkillCode) &&
                string.Equals(skillCode.Trim(), rule.LanguageSkillCode.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;

            return !string.IsNullOrWhiteSpace(skillName) &&
                string.Equals(skillName.Trim(), rule.LanguageSkillName.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        internal sealed class PlacementAttemptSnapshotDocument
        {
            public int SchemaVersion { get; set; } = 2;
            public int? AppliedConfigId { get; set; }
            public PlacementResultChartConfigResponse? ChartConfig { get; set; }
            public List<PlacementSkillThresholdSnapshot> SkillThresholds { get; set; } = [];
            public bool IsComprehensiveAssessment { get; set; }
            public bool IsShortenedAssessment { get; set; }
            public int? AssessmentTargetLevelId { get; set; }
            public int? ParentAssessmentAttemptId { get; set; }
            public int TimeLimitMinutes { get; set; }
            public DateTime StartedAt { get; set; }
            public DateTime ExpiresAt { get; set; }
            public bool IsSupersededExpired { get; set; }
            public bool IsReplaced { get; set; }
            public List<PlacementSnapshotLevelCatalogItem> CatalogLevels { get; set; } = [];
            public List<PlacementSnapshotQuestionItem> Questions { get; set; } = [];
            public PlacementTestResultResponse? CompletedResult { get; set; }
            /// <summary>"CourseFinal" for an end-of-course assessment; null for the learner's own Placement.</summary>
            public string? Purpose { get; set; }
            /// <summary>Class (StudyCohort) the end-of-course attempt belongs to.</summary>
            public int? CohortId { get; set; }
            /// <summary>Learner enrollment (StudyCourse) the end-of-course attempt belongs to.</summary>
            public int? EnrollmentId { get; set; }
            /// <summary>In-class quiz (Purpose "ClassQuiz") and the learner assignment this attempt belongs to.</summary>
            public int? QuizId { get; set; }
            public int? QuizAssignmentId { get; set; }
        }

        internal sealed class PlacementSnapshotLevelCatalogItem
        {
            public int JlptLevelId { get; set; }
            public string JlptLevelName { get; set; } = string.Empty;
            public int Rank { get; set; }
        }

        internal sealed class PlacementSkillThresholdSnapshot
        {
            public int JlptLevelId { get; set; }
            public string SkillCode { get; set; } = string.Empty;
            public string SkillName { get; set; } = string.Empty;
            public double MinimumScorePercent { get; set; }
            public int MinimumQuestionsRequired { get; set; }
            public bool IsOptional { get; set; }
        }

        internal sealed class PlacementSnapshotQuestionItem
        {
            public int QuestionId { get; set; }
            public int MockTestId { get; set; }
            public int MockTestSectionId { get; set; }
            public string SectionTitle { get; set; } = string.Empty;
            public string? CertificateSectionCode { get; set; }
            public int SectionOrder { get; set; }
            public string LanguageSkillName { get; set; } = string.Empty;
            public string? LanguageSkillCode { get; set; }
            public int JlptLevelId { get; set; }
            public string JlptLevelName { get; set; } = string.Empty;
            public int Order { get; set; }
            public string Content { get; set; } = string.Empty;
            public string? AudioUrl { get; set; }
            public string? ImageUrl { get; set; }
            public int? PassageId { get; set; }
            public string? PassageTitle { get; set; }
            public string? PassageText { get; set; }
            public string? PassageInstructions { get; set; }
            public string? PassageImageUrl { get; set; }
            public int? CorrectOptionId { get; set; }
            public string? QuestionType { get; set; }
            public string? InteractionDataJson { get; set; }
            public string? AnswerKeyJson { get; set; }
            public string? StructuredResponseJson { get; set; }
            /// <summary>Answer explanation (class quiz review only; never sent while the attempt is running).</summary>
            public string? Explanation { get; set; }
            /// <summary>Optional topic/difficulty labels copied from the bank (class quiz only).</summary>
            public string? Topic { get; set; }
            public string[]? OrderingTokens { get; set; }
            public string[]? OrderingAnswerKey { get; set; }
            public string[]? OrderingResponse { get; set; }
            public int? SelectedOptionId { get; set; }
            public bool IsCorrect { get; set; }
            public List<PlacementSnapshotOptionItem> Options { get; set; } = [];
        }

        internal sealed class PlacementSnapshotOptionItem
        {
            public string? ImageUrl { get; set; }
            public int OptionId { get; set; }
            public string Content { get; set; } = string.Empty;
            public int Order { get; set; }
            public bool IsCorrect { get; set; }
        }
    }
}
