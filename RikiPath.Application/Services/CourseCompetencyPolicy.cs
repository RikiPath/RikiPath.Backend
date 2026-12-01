using RikiPath.Application.Responses.PlacementTests;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

/// <summary>
/// Single source of the Stage 5 business rules shared by the Learner assessment flow and the
/// Mentor/Learner competency profile: who may take the end-of-course assessment, which attempt is the official
/// milestone, and how a pre-course vs end-of-course comparison is scoped so both sides use the same scale.
/// </summary>
internal static class CourseCompetencyPolicy
{
    /// <summary>One official end-of-course attempt per class enrollment (the first completed attempt is the milestone).</summary>
    public const int FinalAttemptLimit = 1;

    /// <summary>Same pass mark the assessment engine uses to recognise a tested JLPT level (60% correct).</summary>
    public const double FinalPassThresholdPercent = 60d;

    /// <summary>A skill change below this many percentage points is reported as "unchanged" (same rule as before).</summary>
    public const double MeaningfulDeltaPoints = 2d;

    public sealed record FinalAttemptState(
        string Availability,
        MockTestAttempt? Active,
        MockTestAttempt? PendingSubmission,
        MockTestAttempt? Official,
        PracticeTestService.PlacementAttemptSnapshotDocument? OfficialSnapshot,
        int AttemptsUsed);

    public static bool IsClassCompleted(StudyCourse course)
        => course.Cohort is not null
            ? string.Equals(course.Cohort.Status, "Completed", StringComparison.OrdinalIgnoreCase)
            : string.Equals(course.Status, "Completed", StringComparison.OrdinalIgnoreCase);

    public static bool IsEligibleEnrollment(StudyCourse course)
        => course.PaymentStatus is "Paid" or "PartiallyRefunded"
            && course.Status is "Active" or "Completed";

    /// <summary>End-of-course attempts that belong to exactly this class enrollment (link stored in the attempt snapshot).</summary>
    public static List<(MockTestAttempt Attempt, PracticeTestService.PlacementAttemptSnapshotDocument Snapshot)> FinalAttemptsFor(
        IEnumerable<MockTestAttempt> attempts, int cohortId, int enrollmentId)
        => attempts
            .Where(a => a.AttemptKind == AttemptKind.CourseAssessment && !a.IsDeleted)
            .Select(a => (Ok: PracticeTestService.TryDeserializeSnapshot(a.QuestionSnapshotJson, out var doc), Attempt: a, Snapshot: doc))
            .Where(x => x.Ok
                && string.Equals(x.Snapshot.Purpose, PracticeTestService.CourseFinalPurpose, StringComparison.Ordinal)
                && x.Snapshot.CohortId == cohortId
                && x.Snapshot.EnrollmentId == enrollmentId)
            .Select(x => (x.Attempt, x.Snapshot))
            .ToList();

    public static FinalAttemptState ResolveFinalState(
        bool classCompleted,
        bool eligibleEnrollment,
        IReadOnlyCollection<(MockTestAttempt Attempt, PracticeTestService.PlacementAttemptSnapshotDocument Snapshot)> forEnrollment,
        DateTime nowUtc)
    {
        var official = forEnrollment
            .Where(x => x.Attempt.IsCompleted && x.Attempt.TotalScore.HasValue && x.Snapshot.CompletedResult is not null)
            .OrderBy(x => x.Attempt.SubmittedAt ?? x.Attempt.StartedAt)
            .ThenBy(x => x.Attempt.Id)
            .FirstOrDefault();
        var open = forEnrollment.Where(x => !x.Attempt.IsCompleted).OrderByDescending(x => x.Attempt.Id).ToList();
        var active = open.FirstOrDefault(x => x.Attempt.ExpiresAt.HasValue
            && BusinessDateHelper.EnsureUtc(x.Attempt.ExpiresAt.Value) > nowUtc).Attempt;
        var pending = open.FirstOrDefault(x => !x.Attempt.ExpiresAt.HasValue
            || BusinessDateHelper.EnsureUtc(x.Attempt.ExpiresAt.Value) <= nowUtc).Attempt;
        var used = forEnrollment.Count;

        string availability;
        if (official.Attempt is not null) availability = CourseFinalAvailability.Completed;
        else if (active is not null) availability = CourseFinalAvailability.InProgress;
        else if (pending is not null) availability = CourseFinalAvailability.PendingSubmission;
        else if (!classCompleted) availability = CourseFinalAvailability.NotOpen;
        else if (!eligibleEnrollment) availability = CourseFinalAvailability.NotEligible;
        else availability = CourseFinalAvailability.Available;

        return new FinalAttemptState(availability, active, pending, official.Attempt, official.Snapshot, used);
    }

    /// <summary>
    /// A pre-course result pinned to this class enrollment (CourseAssessment attempt with Purpose "CourseBaseline"),
    /// completed before the class started. When present it is the class baseline and takes precedence over the
    /// learner's global Placement history.
    /// </summary>
    public static MockTestAttempt? PinnedBaseline(
        IEnumerable<MockTestAttempt> attempts, int cohortId, int enrollmentId, DateTime? cutoffUtc)
        => attempts
            .Where(a => a.AttemptKind == AttemptKind.CourseAssessment && !a.IsDeleted && a.IsCompleted && a.TotalScore.HasValue)
            .Where(a => cutoffUtc is null || BusinessDateHelper.EnsureUtc(a.SubmittedAt ?? a.StartedAt) < cutoffUtc.Value)
            .Select(a => (Ok: PracticeTestService.TryDeserializeSnapshot(a.QuestionSnapshotJson, out var doc), Attempt: a, Snapshot: doc))
            .Where(x => x.Ok
                && string.Equals(x.Snapshot.Purpose, PracticeTestService.CourseBaselinePurpose, StringComparison.Ordinal)
                && x.Snapshot.CohortId == cohortId
                && x.Snapshot.EnrollmentId == enrollmentId)
            .OrderByDescending(x => x.Attempt.SubmittedAt ?? x.Attempt.StartedAt)
            .ThenByDescending(x => x.Attempt.Id)
            .Select(x => x.Attempt)
            .FirstOrDefault();

    public static string NormalizeLevel(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    public static HashSet<string> TestedLevels(PracticeTestService.PlacementAttemptSnapshotDocument snapshot)
        => snapshot.Questions
            .Select(q => NormalizeLevel(q.JlptLevelName))
            .Where(code => JlptCurriculum.Rank(code) > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Correct / total per assessed JLPT skill, restricted to the given JLPT levels. Listening questions without
    /// audio are excluded (never scored). Skills with no question in scope are absent — never reported as 0%.
    /// </summary>
    public static Dictionary<string, (int Correct, int Total)> ScopedSkills(
        PracticeTestService.PlacementAttemptSnapshotDocument snapshot,
        IReadOnlySet<string>? levels)
    {
        var result = new Dictionary<string, (int Correct, int Total)>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in snapshot.Questions)
        {
            if (levels is not null && !levels.Contains(NormalizeLevel(q.JlptLevelName))) continue;
            var skill = JlptSkillAssessmentPolicy.Classify(
                string.IsNullOrWhiteSpace(q.LanguageSkillName) ? q.SectionTitle : q.LanguageSkillName);
            if (skill is null) continue;
            if (skill == JlptStudySkill.Listening && string.IsNullOrWhiteSpace(q.AudioUrl)) continue;
            var key = skill.Value.ToString().ToLowerInvariant();
            var current = result.GetValueOrDefault(key);
            result[key] = (current.Correct + (q.IsCorrect ? 1 : 0), current.Total + 1);
        }
        return result;
    }

    public static double Percent(int correct, int total) => total > 0 ? Math.Round(correct * 100d / total, 1, MidpointRounding.AwayFromZero) : 0d;
}
