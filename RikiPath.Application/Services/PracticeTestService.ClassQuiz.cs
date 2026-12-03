using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.PlacementTests;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services
{
    /// <summary>
    /// In-class quiz attempts on the shared assessment engine: the frozen quiz version becomes the attempt snapshot,
    /// autosave/submit/result reuse the Placement attempt endpoints, and scoring is the same engine core.
    /// The attempt deadline is the earlier of (start + time limit) and the quiz deadline; the server is authoritative.
    /// </summary>
    public partial class PracticeTestService
    {
        public const string ClassQuizPurpose = "ClassQuiz";
        public const string ErrorQuizNotFound = "CLASS_QUIZ_NOT_FOUND";
        public const string ErrorQuizClosed = "CLASS_QUIZ_CLOSED";
        public const string ErrorQuizCompleted = "CLASS_QUIZ_ALREADY_COMPLETED";

        public async Task<ApiResponse<PlacementAttemptSnapshotResponse>> StartClassQuizAsync(
            int assignmentId,
            CancellationToken cancellationToken = default)
        {
            var userId = claimService.GetUserClaim().Id;
            var userLock = UserStartLocks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
            await userLock.WaitAsync(cancellationToken);
            try
            {
                ApiResponse<PlacementAttemptSnapshotResponse>? response = null;
                await unitOfWork.ExecuteInTransactionAsync(async token =>
                {
                    await LockUserForPlacementStartAsync(userId, token);
                    var now = EnsureUtc(UtcNowProvider());
                    var assignment = await unitOfWork.ClassQuizAssignments.Query()
                        .Include(a => a.Quiz)
                        .Include(a => a.Enrollment)
                        .Include(a => a.Attempt)
                        .FirstOrDefaultAsync(a => a.Id == assignmentId && a.LearnerId == userId, token);
                    if (assignment is null || assignment.Quiz.IsDeleted || assignment.Quiz.Status != "Published"
                        || !CourseCompetencyPolicy.IsEligibleEnrollment(assignment.Enrollment))
                    {
                        response = ApiResponse<PlacementAttemptSnapshotResponse>.NotFound(
                            "Không tìm thấy bài kiểm tra của bạn.", errorCode: ErrorQuizNotFound, retryable: false);
                        return;
                    }
                    if (await ClassRecordLock.IsCompletedUnderLockAsync(unitOfWork, assignment.Quiz.CohortId, token))
                    {
                        if (assignment.Attempt is { IsDeleted: false, IsCompleted: false } open)
                        {
                            await FinalizeAttemptIfExpiredAsync(open, now, token);
                            await unitOfWork.SaveChangesAsync(token);
                        }
                        response = ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                            ClassRecordLock.Message, HttpStatusCode.Conflict, errorCode: ClassRecordLock.ErrorCode, retryable: false);
                        return;
                    }

                    if (assignment.Attempt is { IsDeleted: false } existing)
                    {
                        if (existing.IsCompleted)
                        {
                            response = ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                                "Bạn đã hoàn thành bài kiểm tra này.", HttpStatusCode.Conflict,
                                errorCode: ErrorQuizCompleted, retryable: false);
                            return;
                        }
                        if (existing.ExpiresAt is { } exp && EnsureUtc(exp) > now
                            && TryDeserializeSnapshot(existing.QuestionSnapshotJson, out var running))
                        {
                            var resumed = BuildSnapshotResponse(existing, running, now, isResumed: true);
                            resumed.AttemptType = ClassQuizPurpose;
                            WithoutPlacementOnlyChoices(resumed);
                            response = ApiResponse<PlacementAttemptSnapshotResponse>.Success(resumed);
                            return;
                        }
                        // Time is over: complete it from the answers saved before the deadline.
                        await FinalizeAttemptIfExpiredAsync(existing, now, token);
                        await unitOfWork.SaveChangesAsync(token);
                        response = ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                            "Bài kiểm tra đã hết thời gian và được tự động nộp.", HttpStatusCode.Conflict,
                            errorCode: ErrorQuizCompleted, retryable: false);
                        return;
                    }

                    var dueUtc = EnsureUtc(assignment.Quiz.DueAtUtc);
                    if (now >= dueUtc)
                    {
                        response = ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                            "Bài kiểm tra đã quá hạn.", HttpStatusCode.Conflict, errorCode: ErrorQuizClosed, retryable: false);
                        return;
                    }
                    if (!TryDeserializeSnapshot(assignment.Quiz.QuestionSnapshotJson, out var version) || !HasValidSnapshotQuestions(version.Questions))
                    {
                        response = ApiResponse<PlacementAttemptSnapshotResponse>.Fail(
                            "Đề kiểm tra chưa sẵn sàng.", HttpStatusCode.Conflict, errorCode: ErrorAttemptNotReady, retryable: false);
                        return;
                    }

                    var expiresAt = now.AddMinutes(assignment.Quiz.TimeLimitMinutes);
                    if (expiresAt > dueUtc) expiresAt = dueUtc;
                    version.StartedAt = now;
                    version.ExpiresAt = expiresAt;
                    version.TimeLimitMinutes = assignment.Quiz.TimeLimitMinutes;
                    version.Purpose = ClassQuizPurpose;
                    version.CohortId = assignment.Quiz.CohortId;
                    version.EnrollmentId = assignment.EnrollmentId;
                    version.QuizId = assignment.QuizId;
                    version.QuizAssignmentId = assignment.Id;
                    version.CompletedResult = null;
                    foreach (var q in version.Questions)
                    {
                        q.SelectedOptionId = null;
                        q.OrderingResponse = null;
                        q.IsCorrect = false;
                    }

                    var attempt = new MockTestAttempt
                    {
                        UserId = userId,
                        AttemptKind = AttemptKind.CourseAssessment,
                        StartedAt = now,
                        ExpiresAt = expiresAt,
                        IsCompleted = false,
                        QuestionSnapshotJson = JsonSerializer.Serialize(version, SnapshotJsonOptions),
                    };
                    await unitOfWork.MockTestAttempts.AddAsync(attempt, token);
                    await unitOfWork.SaveChangesAsync(token);

                    // Answer rows only for bank questions (FK); Mentor-authored questions live in the frozen snapshot.
                    var bankIds = version.Questions.Where(q => q.MockTestSectionId > 0).Select(q => q.QuestionId).ToList();
                    if (bankIds.Count > 0)
                    {
                        await unitOfWork.MockTestAnswers.AddRangeAsync(bankIds.Select(id => new MockTestAnswer
                        {
                            MockTestAttemptId = attempt.Id,
                            MockQuestionId = id,
                            IsCorrect = false,
                        }), token);
                    }
                    assignment.AttemptId = attempt.Id;
                    unitOfWork.ClassQuizAssignments.Update(assignment);
                    await unitOfWork.SaveChangesAsync(token);

                    var started = BuildSnapshotResponse(attempt, version, now, isResumed: false);
                    started.AttemptType = ClassQuizPurpose;
                    WithoutPlacementOnlyChoices(started);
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
                    "Không thể bắt đầu bài kiểm tra.", HttpStatusCode.InternalServerError);
            }
            finally
            {
                userLock.Release();
            }
        }

        /// <summary>
        /// Completes, from the answers saved before the deadline, any of the given quiz attempts whose time is over
        /// and that the learner never submitted. Idempotent; used before lists and reports are built.
        /// </summary>
        public async Task FinalizeExpiredClassQuizAttemptsAsync(
            IReadOnlyCollection<int> attemptIds,
            CancellationToken cancellationToken = default)
        {
            if (attemptIds.Count == 0) return;
            var now = EnsureUtc(UtcNowProvider());
            var expiredIds = await unitOfWork.MockTestAttempts.Query().AsNoTracking()
                .Where(a => attemptIds.Contains(a.Id) && !a.IsDeleted && !a.IsCompleted
                    && a.AttemptKind == AttemptKind.CourseAssessment && a.ExpiresAt != null && a.ExpiresAt <= now)
                .Select(a => a.Id)
                .ToListAsync(cancellationToken);
            // Attempts still open when their class was completed are closed too (class learning records are locked).
            var lockedClassIds = await unitOfWork.ClassQuizAssignments.Query().AsNoTracking()
                .Where(a => a.AttemptId != null && attemptIds.Contains(a.AttemptId.Value) && a.CompletedAtUtc == null
                    && a.Quiz.Cohort.Status == "Completed")
                .Select(a => a.AttemptId!.Value)
                .ToListAsync(cancellationToken);
            expiredIds = expiredIds.Union(lockedClassIds).ToList();
            foreach (var id in expiredIds)
            {
                var gate = AttemptSubmitLocks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
                await gate.WaitAsync(cancellationToken);
                try
                {
                    await unitOfWork.ExecuteInTransactionAsync(async token =>
                    {
                        var attempt = await LoadPlacementAttemptForSubmissionAsync(id, token);
                        if (attempt is null) return;
                        await FinalizeAttemptIfExpiredAsync(attempt, EnsureUtc(UtcNowProvider()), token);
                        await unitOfWork.SaveChangesAsync(token);
                    }, cancellationToken);
                }
                finally
                {
                    gate.Release();
                }
            }
        }

        private async Task FinalizeAttemptIfExpiredAsync(MockTestAttempt attempt, DateTime now, CancellationToken token)
        {
            if (attempt.IsCompleted || attempt.IsDeleted) return;
            if (!TryDeserializeSnapshot(attempt.QuestionSnapshotJson, out var snapshot) || !HasValidSnapshotQuestions(snapshot.Questions)) return;
            var expiresAt = EnsureUtc(attempt.ExpiresAt ?? snapshot.ExpiresAt);
            var classLocked = await IsClassQuizLockedAsync(snapshot, token);
            if (now < expiresAt && !classLocked) return;
            // Completed at the deadline, or when the class lock closed it earlier; only answers saved before are graded.
            var closedAt = now < expiresAt ? now : expiresAt;
            await GradeAndCompleteAttemptAsync(attempt, snapshot, closedAt, expiresAt, isExpired: true, recoverEarlyClosure: false, token);
        }

        private async Task<bool> IsClassQuizLockedAsync(PlacementAttemptSnapshotDocument snapshot, CancellationToken token)
            => string.Equals(snapshot.Purpose, ClassQuizPurpose, StringComparison.Ordinal)
               && snapshot.CohortId is int cohortId
               && await ClassRecordLock.IsCompletedAsync(unitOfWork, cohortId, token);

        /// <summary>A quiz is a test, not a placement: drop the Placement-only "not studied yet" choice.</summary>
        private static void WithoutPlacementOnlyChoices(PlacementAttemptSnapshotResponse response)
        {
            foreach (var q in response.Questions)
                q.Options = q.Options.Where(o => o.OptionId != NotStudiedOptionId).ToList();
        }

        /// <summary>Marks the learner's class quiz assignment as completed when its attempt is graded.</summary>
        private async Task CompleteClassQuizAssignmentAsync(
            MockTestAttempt attempt,
            PlacementAttemptSnapshotDocument snapshot,
            DateTime completedAt,
            CancellationToken token)
        {
            if (!string.Equals(snapshot.Purpose, ClassQuizPurpose, StringComparison.Ordinal) || snapshot.QuizAssignmentId is not int assignmentId)
                return;
            var assignment = await unitOfWork.ClassQuizAssignments.Query()
                .FirstOrDefaultAsync(a => a.Id == assignmentId && a.LearnerId == attempt.UserId, token);
            if (assignment is null || assignment.CompletedAtUtc.HasValue) return;
            assignment.AttemptId ??= attempt.Id;
            assignment.CompletedAtUtc = completedAt;
            unitOfWork.ClassQuizAssignments.Update(assignment);
        }
    }
}
