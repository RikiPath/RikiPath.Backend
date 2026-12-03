using Microsoft.EntityFrameworkCore;

namespace RikiPath.Application.Services;

/// <summary>
/// Single rule for the learning-record lock of a completed class: once a class (StudyCohort) is "Completed",
/// homework, in-class quizzes, attendance and schedule data become read-only for every role (Admin included).
/// Post-course flows (end-of-course assessment, Mentor review, complaints, retake support) are not learning
/// records and stay open. Use <see cref="IsCompletedUnderLockAsync"/> inside a transaction so a write can never
/// slip in after the class-completion transaction (both take the same class advisory lock).
/// </summary>
public static class ClassRecordLock
{
    public const string ErrorCode = "CLASS_COMPLETED_READ_ONLY";
    public const string Message = "Lớp học đã hoàn thành. Dữ liệu học tập của lớp chỉ còn quyền xem.";

    public static async Task<bool> IsCompletedAsync(IUnitOfWork uow, int? cohortId, CancellationToken ct)
        => cohortId is int id && await uow.StudyCohorts.Query().AsNoTracking()
            .AnyAsync(c => c.Id == id && c.Status == "Completed", ct);

    /// <summary>Takes the class lock (transaction-scoped) and then re-reads the class status.</summary>
    public static async Task<bool> IsCompletedUnderLockAsync(IUnitOfWork uow, int? cohortId, CancellationToken ct)
    {
        if (cohortId is not int id) return false;
        await uow.StudyCourses.LockCohortAsync(id, ct);
        return await IsCompletedAsync(uow, id, ct);
    }

    public static async Task<int?> CohortOfHomeworkAsync(IUnitOfWork uow, int assignmentId, CancellationToken ct)
        => await uow.HomeworkAssignments.Query().AsNoTracking()
            .Where(h => h.Id == assignmentId)
            .Select(h => h.CohortId ?? (h.StudyCourse != null ? h.StudyCourse.CohortId : null))
            .FirstOrDefaultAsync(ct);

    public static async Task<int?> CohortOfEnrollmentAsync(IUnitOfWork uow, int enrollmentId, CancellationToken ct)
        => await uow.StudyCourses.Query().AsNoTracking()
            .Where(c => c.Id == enrollmentId).Select(c => c.CohortId).FirstOrDefaultAsync(ct);

    public static async Task<int?> CohortOfQuizAssignmentAsync(IUnitOfWork uow, int quizAssignmentId, CancellationToken ct)
        => await uow.ClassQuizAssignments.Query().AsNoTracking()
            .Where(a => a.Id == quizAssignmentId).Select(a => (int?)a.Quiz.CohortId).FirstOrDefaultAsync(ct);

    public static async Task<int?> CohortOfQuizAsync(IUnitOfWork uow, int quizId, CancellationToken ct)
        => await uow.ClassQuizzes.Query().AsNoTracking()
            .Where(q => q.Id == quizId).Select(q => (int?)q.CohortId).FirstOrDefaultAsync(ct);
}
