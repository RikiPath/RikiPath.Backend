namespace RikiPath.Domain.Entities;

// Each row is one admin offer to teach a class. Earlier decisions remain available for audit.
public sealed class StudyCohortMentorInvitation
{
    public const string Pending = "Pending";
    public const string Accepted = "Accepted";
    public const string Declined = "Declined";
    public const string ChangeRequested = "ChangeRequested";
    public const string Replaced = "Replaced";
    public const string Cancelled = "Cancelled";

    public int Id { get; set; }
    public int CohortId { get; set; }
    public StudyCohort Cohort { get; set; } = null!;
    public int MentorId { get; set; }
    public UserAccount Mentor { get; set; } = null!;
    public int? AssignedByAdminId { get; set; }
    public UserAccount? AssignedByAdmin { get; set; }
    public string Status { get; set; } = Pending;
    public string? DeclineReason { get; set; }
    public string? ChangeReason { get; set; }
    public string? AssignmentReason { get; set; }
    public int? FromSessionNumber { get; set; }
    public int CohortRevisionAtInvite { get; set; }
    public Guid IdempotencyKey { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? RespondedAtUtc { get; set; }
    public int Revision { get; set; } = 1;
}
