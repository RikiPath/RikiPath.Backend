namespace RikiPath.Application.Responses.MentorMeetings;

/// <summary>
/// Result of "Kết thúc buổi học" (workspace or Meeting Room — one lifecycle source).
/// <see cref="RoomId"/> lets the API close the realtime room for every connected member.
/// <see cref="AlreadyCompleted"/> is true for an idempotent repeat (nothing was changed twice).
/// </summary>
public sealed record ClassSessionEndResult(
    int Id,
    string? Status,
    DateTime? ActualStartedAtUtc,
    DateTime? ActualEndedAtUtc,
    int PendingAttendanceCount,
    int CohortId,
    int SessionNumber,
    Guid RoomId,
    int? NextSessionId,
    int? NextSessionNumber,
    bool CohortCompleted,
    int CompletedSessions,
    int TotalSessions,
    bool AlreadyCompleted);
