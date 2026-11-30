namespace RikiPath.Domain.Entities;

// Private teaching feedback. Never participates in star ratings or complaint decisions.
public sealed class CohortLearningFeedback
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public StudyCourse Course { get; set; } = null!;
    public int LearnerId { get; set; }
    public UserAccount Learner { get; set; } = null!;
    public int MentorId { get; set; }
    public UserAccount Mentor { get; set; } = null!;
    public int? CourseSessionId { get; set; }
    public StudyCourseSession? CourseSession { get; set; }
    public string Topic { get; set; } = "Other";
    public string Message { get; set; } = "";
    public string? EvidenceUrl { get; set; }
    public string? Response { get; set; }
    public int? RespondedById { get; set; }
    public DateTime? RespondedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public Guid IdempotencyKey { get; set; }
    public int Revision { get; set; } = 1;
}
