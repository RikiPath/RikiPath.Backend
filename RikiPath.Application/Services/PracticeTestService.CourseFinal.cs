using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.PlacementTests;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services
{
    /// <summary>
    /// End-of-course competency assessment (Stage 5). Reuses the Placement assessment engine end to end:
    /// the same question selection policy, snapshot, autosave, timer, scoring and result model. The attempt is
    /// stored as <see cref="AttemptKind.CourseAssessment"/> and linked to one class enrollment through its snapshot,
    /// so it never changes the learner's global Placement history, level or learning-path decision.
    /// </summary>
    public partial class PracticeTestService
    {
        public const string AttemptTypeCourseFinal = "courseFinal";
        public const string CourseFinalPurpose = "CourseFinal";
        public const string CourseBaselinePurpose = "CourseBaseline";
        public const string ErrorCourseFinalNotOpen = "COURSE_FINAL_NOT_OPEN";
        public const string ErrorCourseFinalNotEligible = "COURSE_FINAL_NOT_ELIGIBLE";
        public const string ErrorCourseFinalCompleted = "COURSE_FINAL_ALREADY_COMPLETED";
        public const string ErrorCourseFinalPendingSubmission = "COURSE_FINAL_PENDING_SUBMISSION";
        public const string ErrorCourseFinalLevelUnsupported = "COURSE_FINAL_LEVEL_UNSUPPORTED";

        internal static bool IsAssessmentEngineKind(AttemptKind kind)
            => kind is AttemptKind.Placement or AttemptKind.CourseAssessment;

        private static int PlannedAssessmentQuestionCount =>
            PlacementVocabularyQuestions + PlacementGrammarQuestions
            + PlacementReadingPassages * PlacementReadingQuestionsPerPassage + PlacementListeningQuestions;

        public async Task<ApiResponse<CourseFinalAssessmentStatusResponse>> GetCourseFinalAssessmentAsync(
            int enrollmentId,
            CancellationToken cancellationToken = default)
        {
            var userId = claimService.GetUserClaim().Id;
            var course = await LoadCourseForFinalAsync(enrollmentId, cancellationToken);
            if (course is null || course.LearnerId != userId || course.Cohort is null)
                return ApiResponse<CourseFinalAssessmentStatusResponse>.NotFound("Không tìm thấy lớp học của bạn.");

            var now = EnsureUtc(UtcNowProvider());
            var attempts = await LoadCourseFinalAttemptsAsync(userId, cancellationToken);
            var forEnrollment = CourseCompetencyPolicy.FinalAttemptsFor(attempts, course.Cohort.Id, course.Id);
            var state = CourseCompetencyPolicy.ResolveFinalState(
                CourseCompetencyPolicy.IsClassCompleted(course),
                CourseCompetencyPolicy.IsEligibleEnrollment(course),
                forEnrollment,
                now);
            var levelCode = NormalizeLevelCode(!string.IsNullOrWhiteSpace(course.Cohort.Level)
                ? course.Cohort.Level
                : course.CertificateLevel?.Code);
            int? levelId = course.CertificateLevelId;
            if (!levelId.HasValue && !string.IsNullOrWhiteSpace(levelCode))
            {
                var allLevels = await unitOfWork.CertificateLevels.GetAllAsync(cancellationToken);
                levelId = allLevels.FirstOrDefault(l => !l.IsDeleted && NormalizeLevelCode(l.Code) == levelCode)?.Id;
            }
            var effectiveConfig = await ResolvePlacementConfigAsync(levelId, cancellationToken);
            return ApiResponse<CourseFinalAssessmentStatusResponse>.Success(BuildCourseFinalStatus(course, state, effectiveConfig));
        }

        public async Task<ApiResponse<PlacementAttemptSnapshotResponse>> StartCourseFinalAssessmentAsync(
            int enrollmentId,
            CancellationToken cancellationToken = default)
        {
            var userId = claimService.GetUserClaim().Id;
            var userLock = UserStartLocks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
            await userLock.WaitAsync(cancellationToken);
            try
            {
                var course = await LoadCourseForFinalAsync(enrollmentId, cancellationToken);
                if (course is null || course.LearnerId != userId || course.Cohort is null)
                    return ApiResponse<PlacementAttemptSnapshotResponse>.NotFound("Không tìm thấy lớp học của bạn.");

                var now = EnsureUtc(UtcNowProvider());
                var guard = await CheckCourseFinalStartAsync(course, userId, now, cancellationToken);
                if (guard.Resume is not null) return guard.Resume;
                if (guard.Failure is not null) return guard.Failure;

                var allLevelsRaw = (await unitOfWork.CertificateLevels.GetAllAsync(cancellationToken))
                    .Where(l => !l.IsDeleted && l.Id > 0 && !string.IsNullOrWhiteSpace(l.Code))
                    .ToList();

                var scopeCode = NormalizeLevelCode(!string.IsNullOrWhiteSpace(course.Cohort.Level)
                    ? course.Cohort.Level
                    : course.CertificateLevel?.Code);
                var level = allLevelsRaw.FirstOrDefault(l => NormalizeLevelCode(l.Code) == scopeCode)
                    ?? course.CertificateLevel;
                if (level is null || !JlptCurriculum.IsSupportedStudyLevel(scopeCode))
                    return ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                        "Cấp độ của lớp học chưa được hỗ trợ đánh giá cuối khóa.",
                        HttpStatusCode.Conflict, errorCode: ErrorCourseFinalLevelUnsupported, retryable: false);

                // Prefer questions the learner has not answered in any earlier assessment (incl. the pre-course baseline).
                var seenQuestionIds = (await LoadUserPlacementAttemptsAsync(userId, cancellationToken))
                    .Concat(await LoadCourseFinalAttemptsAsync(userId, cancellationToken))
                    .SelectMany(a => TryDeserializeSnapshot(a.QuestionSnapshotJson, out var doc)
                        ? doc.Questions.Select(q => q.QuestionId)
                        : [])
                    .ToHashSet();

                var built = await BuildAssessmentSnapshotAsync(
                    level.Id, scopeCode, false,
                    level.CertificateTypeId, allLevelsRaw, seenQuestionIds, cancellationToken);
                if (built.Failure is not null) return built.Failure;

                var snapshotDoc = built.Snapshot!;
                snapshotDoc.Purpose = CourseFinalPurpose;
                snapshotDoc.CohortId = course.Cohort.Id;
                snapshotDoc.EnrollmentId = course.Id;
                var snapshotJson = JsonSerializer.Serialize(snapshotDoc, SnapshotJsonOptions);

                ApiResponse<PlacementAttemptSnapshotResponse>? response = null;
                await unitOfWork.ExecuteInTransactionAsync(async token =>
                {
                    await LockUserForPlacementStartAsync(userId, token);
                    var nowInTx = EnsureUtc(UtcNowProvider());
                    var recheck = await CheckCourseFinalStartAsync(course, userId, nowInTx, token);
                    if (recheck.Resume is not null || recheck.Failure is not null)
                    {
                        response = recheck.Resume ?? recheck.Failure;
                        return;
                    }

                    var attempt = new MockTestAttempt
                    {
                        UserId = userId,
                        AttemptKind = AttemptKind.CourseAssessment,
                        StartedAt = snapshotDoc.StartedAt,
                        ExpiresAt = snapshotDoc.ExpiresAt,
                        IsCompleted = false,
                        QuestionSnapshotJson = snapshotJson,
                    };
                    await unitOfWork.MockTestAttempts.AddAsync(attempt, token);
                    await unitOfWork.SaveChangesAsync(token);

                    await unitOfWork.MockTestAnswers.AddRangeAsync(built.QuestionIds.Select(questionId => new MockTestAnswer
                    {
                        MockTestAttemptId = attempt.Id,
                        MockQuestionId = questionId,
                        SelectedOptionId = null,
                        IsCorrect = false,
                    }), token);
                    await unitOfWork.SaveChangesAsync(token);

                    var started = BuildSnapshotResponse(attempt, snapshotDoc, snapshotDoc.StartedAt, isResumed: false);
                    started.AttemptType = AttemptTypeCourseFinal;
                    response = ApiResponse<PlacementAttemptSnapshotResponse>.Created(started);
                }, cancellationToken);
                return response!;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                    "Không thể bắt đầu bài đánh giá cuối khóa.", HttpStatusCode.InternalServerError);
            }
            finally
            {
                userLock.Release();
            }
        }

        private async Task<(ApiResponse<PlacementAttemptSnapshotResponse>? Resume, ApiResponse<PlacementAttemptSnapshotResponse>? Failure)>
            CheckCourseFinalStartAsync(StudyCourse course, int userId, DateTime now, CancellationToken cancellationToken)
        {
            var attempts = await LoadCourseFinalAttemptsAsync(userId, cancellationToken);
            var forEnrollment = CourseCompetencyPolicy.FinalAttemptsFor(attempts, course.Cohort!.Id, course.Id);
            var state = CourseCompetencyPolicy.ResolveFinalState(
                CourseCompetencyPolicy.IsClassCompleted(course),
                CourseCompetencyPolicy.IsEligibleEnrollment(course),
                forEnrollment,
                now);

            switch (state.Availability)
            {
                case CourseFinalAvailability.InProgress:
                    var active = forEnrollment.First(x => x.Attempt.Id == state.Active!.Id);
                    var resumed = BuildSnapshotResponse(active.Attempt, active.Snapshot, now, isResumed: true);
                    resumed.AttemptType = AttemptTypeCourseFinal;
                    return (ApiResponse<PlacementAttemptSnapshotResponse>.Success(resumed), null);
                case CourseFinalAvailability.Completed:
                    return (null, ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                        "Bạn đã hoàn thành bài đánh giá cuối khóa của lớp này.",
                        HttpStatusCode.Conflict, errorCode: ErrorCourseFinalCompleted, retryable: false));
                case CourseFinalAvailability.PendingSubmission:
                    return (null, ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                        "Bài đánh giá cuối khóa đã hết giờ. Hãy nộp bài để xem kết quả.",
                        HttpStatusCode.Conflict, errorCode: ErrorCourseFinalPendingSubmission, retryable: false));
                case CourseFinalAvailability.NotOpen:
                    return (null, ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                        "Bạn có thể thực hiện bài đánh giá cuối khóa sau khi lớp học hoàn thành.",
                        HttpStatusCode.Conflict, errorCode: ErrorCourseFinalNotOpen, retryable: false));
                case CourseFinalAvailability.NotEligible:
                    return (null, ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                        "Ghi danh của bạn không còn hiệu lực để thực hiện bài đánh giá cuối khóa.",
                        HttpStatusCode.Forbidden, errorCode: ErrorCourseFinalNotEligible, retryable: false));
            }

            if (state.AttemptsUsed >= CourseCompetencyPolicy.FinalAttemptLimit)
                return (null, ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                    "Bạn đã sử dụng lượt đánh giá cuối khóa của lớp này.",
                    HttpStatusCode.Conflict, errorCode: ErrorCourseFinalCompleted, retryable: false));
            return (null, null);
        }

        private CourseFinalAssessmentStatusResponse BuildCourseFinalStatus(
            StudyCourse course,
            CourseCompetencyPolicy.FinalAttemptState state,
            EffectivePlacementAssessmentConfig effectiveConfig)
        {
            var levelCode = NormalizeLevelCode(!string.IsNullOrWhiteSpace(course.Cohort?.Level)
                ? course.Cohort!.Level
                : course.CertificateLevel?.Code);
            var canStart = state.Availability is CourseFinalAvailability.Available or CourseFinalAvailability.InProgress
                && (state.Availability == CourseFinalAvailability.InProgress
                    || state.AttemptsUsed < CourseCompetencyPolicy.FinalAttemptLimit);
            var includedSkills = effectiveConfig.Skills
                .Where(s => s.IncludeInAssessment)
                .OrderBy(s => s.AssessmentOrder)
                .ThenBy(s => s.LanguageSkillId)
                .ToList();
            var plannedQuestionCount = includedSkills.Count > 0
                ? includedSkills.Sum(s => s.QuestionCount)
                : PlannedAssessmentQuestionCount;
            var plannedSkillCodes = includedSkills.Count > 0
                ? includedSkills.Select(s => s.NormalizedSkillCode).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                : JlptSkillAssessmentPolicy.RequiredJlptExamSkills.Select(s => s.ToString().ToLowerInvariant()).ToList();

            return new CourseFinalAssessmentStatusResponse
            {
                EnrollmentId = course.Id,
                CohortId = course.Cohort?.Id ?? 0,
                CohortName = course.Cohort?.Name ?? course.Name,
                LevelCode = string.IsNullOrWhiteSpace(levelCode) ? null : levelCode,
                IsClassCompleted = CourseCompetencyPolicy.IsClassCompleted(course),
                Availability = state.Availability,
                CanStart = canStart,
                CannotStartReason = canStart ? null : state.Availability,
                AttemptLimit = CourseCompetencyPolicy.FinalAttemptLimit,
                AttemptsUsed = state.AttemptsUsed,
                ActiveAttemptId = state.Active?.Id,
                ActiveAttemptExpiresAt = state.Active?.ExpiresAt is { } exp ? EnsureUtc(exp) : null,
                PendingSubmissionAttemptId = state.PendingSubmission?.Id,
                CompletedAttemptId = state.Official?.Id,
                CompletedAtUtc = state.Official?.SubmittedAt is { } sub ? EnsureUtc(sub) : null,
                PlannedLevelCodes = new[] { levelCode }
                    .Where(code => !string.IsNullOrWhiteSpace(code) && JlptCurriculum.IsSupportedStudyLevel(code))
                    .Select(code => code!)
                    .Distinct()
                    .ToList(),
                PlannedSkillCodes = plannedSkillCodes,
                PlannedQuestionCount = plannedQuestionCount,
                TimeLimitMinutes = effectiveConfig.TimeLimitMinutes > 0 ? effectiveConfig.TimeLimitMinutes : PlacementTimeLimitMinutes,
            };
        }

        private async Task<StudyCourse?> LoadCourseForFinalAsync(int enrollmentId, CancellationToken cancellationToken)
            => await unitOfWork.StudyCourses.Query().AsNoTracking()
                .Include(c => c.CertificateLevel)
                .Include(c => c.Cohort)
                .FirstOrDefaultAsync(c => c.Id == enrollmentId, cancellationToken);

        private async Task<List<MockTestAttempt>> LoadCourseFinalAttemptsAsync(int userId, CancellationToken cancellationToken)
            => await unitOfWork.MockTestAttempts.Query().AsNoTracking()
                .Where(a => a.UserId == userId && !a.IsDeleted && a.AttemptKind == AttemptKind.CourseAssessment)
                .OrderByDescending(a => a.Id)
                .ToListAsync(cancellationToken);
    }
}
