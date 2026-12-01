namespace RikiPath.Application.Responses.MentorKpi;

/// <summary>
/// KPI evaluation status. Met/NotMet are decided on exact numerator/denominator (never on a rounded percent).
/// NoData = nothing to measure yet, NotApplicable = the policy disables the target, PendingConfirmation = unresolved data
/// could still change the result. <see cref="KpiMetricResponse.Provisional"/> marks a period that has not ended.
/// </summary>
public static class KpiStatus
{
    public const string Met = "Met";
    public const string NotMet = "NotMet";
    public const string NoData = "NoData";
    public const string NotApplicable = "NotApplicable";
    public const string PendingConfirmation = "PendingConfirmation";
}

/// <summary>Timesheet status of one class session for its Mentor.</summary>
public static class TimesheetStatus
{
    public const string Upcoming = "Upcoming";
    public const string InProgress = "InProgress";
    public const string Taught = "Taught";
    public const string Pending = "Pending";
    public const string Absent = "Absent";
    public const string Cancelled = "Cancelled";
}

/// <summary>How a taught session was confirmed.</summary>
public static class TimesheetSource
{
    /// <summary>Mentor and ≥1 learner joined the room and the Mentor completed the session (includes the Time Skip flow): scheduled minutes.</summary>
    public const string CompletionFlow = "CompletionFlow";
    /// <summary>Completed session with Mentor presence ≥ policy minimum: min(presence, scheduled).</summary>
    public const string Presence = "Presence";
    /// <summary>Admin reconciliation (latest adjustment wins; history is kept).</summary>
    public const string AdminAdjustment = "AdminAdjustment";
}

public sealed record KpiPolicySnapshotResponse(
    int Id,
    int Version,
    DateOnly EffectiveFromMonth,
    decimal MinimumPresencePercent,
    decimal TeachingCompletionTargetPercent,
    int HomeworkMinimumCount,
    int HomeworkPerSessionCount,
    decimal GradingCompletionTargetPercent,
    int ResponseSlaHours,
    decimal OnTimeResponseTargetPercent,
    decimal AverageRatingTarget,
    decimal PositiveReviewTargetPercent,
    int PositiveRatingMinimum,
    string? Note,
    DateTime CreatedAtUtc,
    string? CreatedByAdminName,
    bool IsCurrent,
    bool CanDelete);

public sealed record KpiMetricResponse(
    string Key,
    decimal? ActualValue,
    decimal? TargetValue,
    decimal? Numerator,
    decimal? Denominator,
    string Status,
    bool Provisional);

public sealed record KpiFilterOptionResponse(int CohortId, string CohortName, string? LevelCode);

public sealed record TeachingSummaryResponse(
    int RequiredSessions,
    int TaughtSessions,
    int PendingSessions,
    int AbsentSessions,
    int CancelledSessions,
    int UpcomingSessions,
    int InProgressSessions,
    int ConfirmedMinutes,
    int ScheduledMinutesOfTaught);

public sealed record HomeworkSummaryResponse(
    int AssignedHomework,
    int RequiredHomework,
    int RecognizedHomework,
    int ClassesWithTarget,
    int ClassesMeetingTarget,
    int ReceivedSubmissions,
    int GradedSubmissions,
    int PendingSubmissions,
    int OverduePendingSubmissions,
    int GradedActivityInPeriod,
    int BacklogFromEarlierPeriods,
    int QuizzesAssigned);

public sealed record ResponseTimePointResponse(
    DateOnly From,
    DateOnly To,
    double? AverageMinutes,
    int Samples,
    int OnTime,
    int SlaHours);

public sealed record ResponseSummaryResponse(
    double? AverageMinutes,
    int Samples,
    int EligibleSla,
    int OnTime,
    int Late,
    int OverdueUnanswered,
    int OpenWithinSla,
    IReadOnlyList<int> SlaHoursInUse,
    IReadOnlyList<ResponseTimePointResponse> Weekly);

public sealed record ReviewItemResponse(int Id, int Rating, string? Comment, string? CohortName, DateTime CreatedAtUtc);

public sealed record RatingSummaryResponse(
    int TotalReviews,
    decimal? AverageRating,
    int PositiveReviews,
    IReadOnlyDictionary<int, int> Distribution,
    IReadOnlyList<ReviewItemResponse> Reviews);

public sealed record KpiClassRowResponse(
    int CohortId,
    string CohortName,
    string? LevelCode,
    int RequiredSessions,
    int TaughtSessions,
    int ConfirmedMinutes,
    int AssignedHomework,
    int RequiredHomework,
    int RecognizedHomework);

public sealed record TimesheetRowResponse(
    int SessionId,
    int CohortId,
    string CohortName,
    string? LevelCode,
    int SessionNumber,
    DateTime ScheduledStartUtc,
    DateTime ScheduledEndUtc,
    int ScheduledMinutes,
    int? PresenceMinutes,
    int ConfirmedMinutes,
    string Status,
    string? Source,
    string? ReasonCode,
    DateTime? ActualStartedAtUtc,
    DateTime? ActualEndedAtUtc,
    bool LearnerJoined,
    bool CanReconcile,
    IReadOnlyList<TimesheetAdjustmentResponse> Adjustments);

public sealed record TimesheetAdjustmentResponse(
    long Id,
    string PreviousStatus,
    string NewStatus,
    int PreviousConfirmedMinutes,
    int NewConfirmedMinutes,
    string Reason,
    string? Evidence,
    string? AdminName,
    DateTime CreatedAtUtc);

public sealed record MentorKpiDashboardResponse(
    int MentorId,
    string MentorName,
    string? MentorAvatarUrl,
    string Month,
    DateTime PeriodStartUtc,
    DateTime PeriodEndUtc,
    bool PeriodEnded,
    DateTime AsOfUtc,
    string? LevelCode,
    int? CohortId,
    KpiPolicySnapshotResponse Policy,
    IReadOnlyList<string> LevelOptions,
    IReadOnlyList<KpiFilterOptionResponse> ClassOptions,
    IReadOnlyList<string> ActiveLevels,
    TeachingSummaryResponse Teaching,
    HomeworkSummaryResponse Homework,
    ResponseSummaryResponse Response,
    RatingSummaryResponse Rating,
    IReadOnlyList<KpiMetricResponse> Metrics,
    IReadOnlyList<KpiClassRowResponse> Classes,
    IReadOnlyList<TimesheetRowResponse> Timesheet);

public sealed record KpiMentorRowResponse(
    int MentorId,
    string MentorName,
    string? AvatarUrl,
    IReadOnlyList<string> ActiveLevels,
    int RequiredSessions,
    int TaughtSessions,
    int PendingSessions,
    int ConfirmedMinutes,
    int TotalReviews,
    decimal? AverageRating,
    KpiMetricResponse GradingCompletion,
    KpiMetricResponse OnTimeResponse,
    KpiMetricResponse HomeworkTarget,
    bool HasActivity);

public sealed record KpiOverviewResponse(
    string Month,
    bool PeriodEnded,
    DateTime AsOfUtc,
    string? LevelCode,
    KpiPolicySnapshotResponse Policy,
    IReadOnlyList<string> LevelOptions,
    IReadOnlyList<KpiMetricResponse> Metrics,
    int ActiveMentors,
    int TaughtSessions,
    int ConfirmedMinutes,
    int TotalReviews,
    decimal? AverageRating,
    IReadOnlyList<KpiMentorRowResponse> Mentors);
