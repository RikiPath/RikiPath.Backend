using RikiPath.Domain.Entities;

namespace RikiPath.Application.Services;

/// <summary>
/// Single source of truth for "which class session is open" (Session Lifecycle "Đang mở").
/// A session is opened by the system — when enrollment is closed (first session) and when the Mentor ends the
/// previous session (next session) — never by the device clock or a manual "Bắt đầu buổi học" button.
/// Opening only grants Meeting Room access and attendance; it does NOT record that teaching happened:
/// <see cref="StudyCohortSession.ActualStartedAtUtc"/> stays null until the Mentor really connects to the room.
/// Callers must hold the class lock (<c>LockCohortAsync</c>) and load Sessions with Availability.
/// </summary>
public static class ClassSessionOpening
{
    public static bool IsValidRequired(StudyCohortSession s)
        => s.Availability is not null && s.Availability.IsApproved && !s.Availability.IsDeleted
            && s.Availability.RejectedAt == null && s.Status is not ("Cancelled" or "Rescheduled");

    /// <summary>Valid required sessions in teaching order (cancelled / replaced slots excluded).</summary>
    public static List<StudyCohortSession> RequiredInOrder(StudyCohort cohort)
        => cohort.Sessions.Where(IsValidRequired).OrderBy(s => s.Number).ThenBy(s => s.Availability.StartTime).ToList();

    /// <summary>
    /// Opens the next valid required session when the class is open and none is open yet.
    /// At most one open session per class; never skips order; idempotent (returns the already-open session).
    /// Returns null when the class is not open or every required session is finished.
    /// </summary>
    public static StudyCohortSession? OpenNextSession(StudyCohort cohort)
    {
        if (cohort.Status is "Draft" or "Cancelled" or "Completed" || !cohort.EnrollmentClosedAtUtc.HasValue)
            return null;
        var required = RequiredInOrder(cohort);
        var open = required.FirstOrDefault(s => s.Status == "InProgress");
        if (open is not null) return open;
        var next = required.FirstOrDefault(s => s.Status is null or "Scheduled");
        if (next is null) return null;
        // Never skip order: every earlier required session must already be completed.
        if (required.Any(s => s.Number < next.Number && s.Status != "Completed")) return null;
        next.Status = "InProgress";
        if (cohort.Status is "Published" or "Active") cohort.Status = "Teaching";
        return next;
    }
}
