using Microsoft.EntityFrameworkCore;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

internal static class LessonPracticeProgress
{
    public static IQueryable<PracticeExercise> ReadyExercises(IUnitOfWork unit)
        => unit.PracticeExercises.Query().Where(exercise => !exercise.IsDeleted &&
            exercise.Questions!.Any(question => !question.IsDeleted) &&
            exercise.Questions!.Where(question => !question.IsDeleted).All(question =>
                question.Options!.Count(option => !option.IsDeleted) >= 2 &&
                question.Options!.Count(option => !option.IsDeleted && option.IsCorrect) == 1));

    public static async Task<HashSet<int>> WithReadyExercisesAsync(IUnitOfWork unit,
        IReadOnlyCollection<int> lessonIds, CancellationToken ct)
    {
        if (lessonIds.Count == 0) return [];
        return (await ReadyExercises(unit)
            .Where(exercise => exercise.LessonId.HasValue
                && exercise.Scope == PracticeExerciseScopes.LessonQuickCheck
                && lessonIds.Contains(exercise.LessonId.Value))
            .Select(exercise => exercise.LessonId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
    }

    public static async Task<HashSet<int>> PassedAsync(IUnitOfWork unit, int userId,
        IReadOnlyCollection<int> lessonIds, CancellationToken ct, bool requireReadyExercise = false)
    {
        if (lessonIds.Count == 0) return [];
        var exercises = (requireReadyExercise ? ReadyExercises(unit) : unit.PracticeExercises.Query())
            .Where(exercise => exercise.LessonId.HasValue && exercise.Scope == PracticeExerciseScopes.LessonQuickCheck);
        return (await unit.PracticeExerciseAttempts.Query()
            .Join(exercises, attempt => attempt.PracticeExerciseId,
                exercise => exercise.Id, (attempt, exercise) => new { attempt, exercise })
            .Where(row => !row.attempt.IsDeleted && !row.exercise.IsDeleted &&
                row.attempt.UserId == userId && row.attempt.HomeworkAssignmentId == null && row.attempt.IsCompleted &&
                row.attempt.ScorePercent >= row.exercise.PassingScorePercent &&
                lessonIds.Contains(row.exercise.LessonId!.Value))
            .Select(row => row.exercise.LessonId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
    }

    public static async Task<HashSet<int>> WithExercisesAsync(IUnitOfWork unit,
        IReadOnlyCollection<int> lessonIds, CancellationToken ct)
    {
        if (lessonIds.Count == 0) return [];
        return (await unit.PracticeExercises.Query()
            .Where(row => !row.IsDeleted && row.LessonId.HasValue && lessonIds.Contains(row.LessonId.Value))
            .Select(row => row.LessonId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
    }

    public static async Task<bool> HasStudiedAsync(IUnitOfWork unit, int userId, int lessonId, CancellationToken ct)
    {
        var progress = await unit.LessonProgresses.GetByUserAndLessonAsync(userId, lessonId, ct);
        // A submitted Quick Check (at any score) also counts, for learners who studied before this step was introduced.
        return progress is { IsCompleted: true, IsDeleted: false } ||
            (await AttemptedAsync(unit, userId, [lessonId], ct)).Contains(lessonId);
    }

    /// <summary>
    /// Lessons whose Quick Check the learner has submitted at least once (any score, homework excluded).
    /// Completion and unlocking follow this set; <see cref="PassedAsync"/> only describes mastery.
    /// </summary>
    public static async Task<HashSet<int>> AttemptedAsync(IUnitOfWork unit, int userId,
        IReadOnlyCollection<int> lessonIds, CancellationToken ct)
    {
        if (lessonIds.Count == 0) return [];
        var exercises = unit.PracticeExercises.Query()
            .Where(exercise => exercise.LessonId.HasValue && exercise.Scope == PracticeExerciseScopes.LessonQuickCheck);
        return (await unit.PracticeExerciseAttempts.Query()
            .Join(exercises, attempt => attempt.PracticeExerciseId,
                exercise => exercise.Id, (attempt, exercise) => new { attempt, exercise })
            .Where(row => !row.attempt.IsDeleted && !row.exercise.IsDeleted &&
                row.attempt.UserId == userId && row.attempt.HomeworkAssignmentId == null && row.attempt.IsCompleted &&
                lessonIds.Contains(row.exercise.LessonId!.Value))
            .Select(row => row.exercise.LessonId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
    }

    /// <summary>
    /// A lesson is completed once its Quick Check has been submitted at any score, or — when it has no exercise —
    /// once it has been studied. The score never blocks the next lesson; it only drives review suggestions.
    /// </summary>
    public static async Task<bool> AllClearedAsync(IUnitOfWork unit, int userId,
        IReadOnlyCollection<int> lessonIds, CancellationToken ct)
    {
        var attempted = await AttemptedAsync(unit, userId, lessonIds, ct);
        var remaining = lessonIds.Where(id => !attempted.Contains(id)).ToArray();
        if (remaining.Length == 0) return true;
        if ((await WithExercisesAsync(unit, remaining, ct)).Count > 0) return false;

        var studiedCount = await unit.LessonProgresses.Query()
            .Where(row => !row.IsDeleted && row.UserId == userId && row.IsCompleted && remaining.Contains(row.LessonId))
            .Select(row => row.LessonId).Distinct().CountAsync(ct);
        return studiedCount == remaining.Length;
    }
}
