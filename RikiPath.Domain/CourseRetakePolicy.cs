using RikiPath.Domain.Entities;

namespace RikiPath.Domain;

/// <summary>Criterion outcome of the JLPT retake-support check (Backend is the only source of truth).</summary>
public static class RetakeCriterionState
{
    public const string Met = "Met";
    public const string NotMet = "NotMet";
    /// <summary>Not enough recorded data (no homework assigned, attendance not fully marked) — never a "not met".</summary>
    public const string Undetermined = "Undetermined";
}

/// <summary>Overall retake-support status shown to Learner, Mentor and Admin.</summary>
public static class RetakeEligibilityStatus
{
    public const string CourseNotCompleted = "CourseNotCompleted";
    public const string PolicyDisabled = "PolicyDisabled";
    public const string Undetermined = "Undetermined";
    public const string NotMet = "NotMet";
    public const string Eligible = "Eligible";
    public const string RetakeCourse = "RetakeCourse";
}

/// <summary>
/// Single result shape for retake-support eligibility. The first nine members keep their historical meaning so stored
/// <c>EligibilitySnapshot</c> JSON and older readers stay valid; the rest describe the exact policy used.
/// </summary>
public sealed record CourseEligibility(
    int RequiredHomework,
    int PassedOnTimeHomework,
    int CountedSessions,
    int AttendedSessions,
    int AbsentSessions,
    bool HomeworkMet,
    bool AttendanceMet,
    bool CanClaim,
    string[] Reasons,
    string Status,
    string HomeworkState,
    string AttendanceState,
    decimal? HomeworkRatePercent,
    decimal? AttendanceRatePercent,
    int ValidSessions,
    int UnmarkedSessions,
    decimal HomeworkThresholdPercent,
    decimal AttendanceThresholdPercent,
    string ThresholdComparison,
    bool SupportEnabled,
    int? PolicyId,
    int? PolicyVersion,
    bool CourseCompleted,
    DateTime EvaluatedAtUtc);

public static class CourseRetakePolicy
{
    /// <summary>Only comparison used for retake support: the rate must be at least the configured threshold.</summary>
    public const string Comparison = ">=";

    private static readonly HashSet<string> NonRequiredSessionStatuses = new(StringComparer.Ordinal)
    {
        "CancelledByMentor", "CancelledByLearner", "Cancelled", "TransferredOut", "Rescheduled",
    };

    /// <summary>Exact check without rounding: numerator / denominator × 100 ≥ threshold.</summary>
    public static bool MeetsThreshold(int numerator, int denominator, decimal thresholdPercent)
        => denominator > 0 && (decimal)numerator * 100m >= (decimal)denominator * thresholdPercent;

    public static CourseEligibility Evaluate(
        StudyCourse course,
        bool alreadyRetaken,
        MentorGroupPolicy? policy = null,
        IReadOnlyCollection<HomeworkAssignment>? cohortAssignments = null,
        DateTime? nowUtc = null)
    {
        var effectivePolicy = policy ?? course.GroupPolicy;
        var homeworkThreshold = effectivePolicy?.RemediationCompletionThresholdPercent
            ?? (course.MinimumHomeworkPercent > 0m ? course.MinimumHomeworkPercent : MentorGroupPolicy.DefaultRetakeHomeworkThresholdPercent);
        var attendanceThreshold = effectivePolicy?.RemediationAttendanceThresholdPercent
            ?? MentorGroupPolicy.DefaultRetakeAttendanceThresholdPercent;
        var supportEnabled = effectivePolicy?.RetakeSupportEnabled ?? true;

        // Homework: valid on-time submissions / homework assigned to this enrollment (quizzes are separate entities).
        var legacyRequired = course.Homework.Where(x => x.Required).ToList();
        var requiredCount = legacyRequired.Count;
        var passed = legacyRequired.Count(x => x.SubmittedAt.HasValue && x.SubmittedAt <= x.DueAt);
        if (cohortAssignments is { Count: > 0 })
        {
            var scoped = cohortAssignments.Where(a => !a.IsDeleted && a.StudyCourseId == course.Id).ToList();
            requiredCount += scoped.Count;
            passed += scoped.Count(a => a.Submission is { IsDeleted: false } sub
                && (!a.DueAt.HasValue || sub.SubmittedAt <= a.DueAt.Value));
        }

        var homeworkState = requiredCount == 0
            ? RetakeCriterionState.Undetermined
            : MeetsThreshold(passed, requiredCount, homeworkThreshold) ? RetakeCriterionState.Met : RetakeCriterionState.NotMet;

        // Attendance: present / required class sessions; latest attempt per logical session; cancelled or moved slots excluded.
        var logical = course.Sessions
            .GroupBy(x => x.Number)
            .Select(g => g.OrderByDescending(x => x.Attempt).First())
            .Where(s => !NonRequiredSessionStatuses.Contains(s.Status))
            .ToList();
        var validSessions = logical.Count;
        var attended = logical.Count(s => s.Status is "Present" or "Completed");
        var absent = logical.Count(s => s.Status is "Absent" or "ExcusedAbsent");
        var counted = attended + absent;
        var unmarked = validSessions - counted;
        string attendanceState;
        if (validSessions == 0) attendanceState = RetakeCriterionState.Undetermined;
        else if (MeetsThreshold(attended, validSessions, attendanceThreshold)) attendanceState = RetakeCriterionState.Met;
        else if (unmarked > 0) attendanceState = RetakeCriterionState.Undetermined; // Missing marks are never absences.
        else attendanceState = RetakeCriterionState.NotMet;

        var courseCompleted = course.Status == "Completed"
            && course.PaymentStatus is "Paid" or "PartiallyRefunded";
        var homeworkMet = homeworkState == RetakeCriterionState.Met;
        var attendanceMet = attendanceState == RetakeCriterionState.Met;

        var reasons = new List<string>();
        string status;
        if (course.RetakeOfId.HasValue)
        {
            status = RetakeEligibilityStatus.RetakeCourse;
            reasons.Add("Khóa học lại không phát sinh quyền hỗ trợ ôn lại tiếp.");
        }
        else if (!courseCompleted)
        {
            status = RetakeEligibilityStatus.CourseNotCompleted;
            reasons.Add("Khóa học cần được hoàn thành trước khi xét hỗ trợ ôn lại JLPT.");
        }
        else if (!supportEnabled)
        {
            status = RetakeEligibilityStatus.PolicyDisabled;
            reasons.Add("Chính sách lớp học áp dụng cho bạn không bao gồm hỗ trợ ôn lại JLPT.");
        }
        else if (homeworkState == RetakeCriterionState.NotMet || attendanceState == RetakeCriterionState.NotMet)
        {
            status = RetakeEligibilityStatus.NotMet;
            if (homeworkState == RetakeCriterionState.NotMet)
                reasons.Add($"Hoàn thành bài tập chưa đạt ≥ {homeworkThreshold:0.##}%.");
            if (attendanceState == RetakeCriterionState.NotMet)
                reasons.Add($"Chuyên cần chưa đạt ≥ {attendanceThreshold:0.##}%.");
        }
        else if (homeworkState == RetakeCriterionState.Undetermined || attendanceState == RetakeCriterionState.Undetermined)
        {
            status = RetakeEligibilityStatus.Undetermined;
            reasons.Add("Chưa thể xác định điều kiện vì dữ liệu bài tập hoặc điểm danh chưa được ghi nhận đầy đủ.");
        }
        else
        {
            status = RetakeEligibilityStatus.Eligible;
        }

        if (alreadyRetaken)
            reasons.Add("Khóa học đã sử dụng quyền học lại trước đây.");

        return new CourseEligibility(
            requiredCount, passed, counted, attended, absent,
            homeworkMet, attendanceMet,
            status == RetakeEligibilityStatus.Eligible && !alreadyRetaken,
            reasons.ToArray(),
            status, homeworkState, attendanceState,
            requiredCount > 0 ? Math.Round((decimal)passed * 100m / requiredCount, 2) : null,
            validSessions > 0 ? Math.Round((decimal)attended * 100m / validSessions, 2) : null,
            validSessions, unmarked,
            homeworkThreshold, attendanceThreshold, Comparison,
            supportEnabled, effectivePolicy?.Id, effectivePolicy?.Version,
            courseCompleted, nowUtc ?? DateTime.UtcNow);
    }
}
