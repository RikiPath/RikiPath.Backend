namespace RikiPath.Application.Responses.PlacementTests
{
    /// <summary>
    /// Learner-facing state of the end-of-course competency assessment for one class enrollment.
    /// Availability: NotOpen (class still running) | NotEligible | Available | InProgress | PendingSubmission | Completed.
    /// </summary>
    public sealed class CourseFinalAssessmentStatusResponse
    {
        public int EnrollmentId { get; set; }
        public int CohortId { get; set; }
        public string CohortName { get; set; } = string.Empty;
        public string? LevelCode { get; set; }
        public bool IsClassCompleted { get; set; }
        public string Availability { get; set; } = CourseFinalAvailability.NotOpen;
        public bool CanStart { get; set; }
        public string? CannotStartReason { get; set; }
        public int AttemptLimit { get; set; }
        public int AttemptsUsed { get; set; }
        public int? ActiveAttemptId { get; set; }
        public DateTime? ActiveAttemptExpiresAt { get; set; }
        public int? PendingSubmissionAttemptId { get; set; }
        public int? CompletedAttemptId { get; set; }
        public DateTime? CompletedAtUtc { get; set; }
        public List<string> PlannedLevelCodes { get; set; } = [];
        public List<string> PlannedSkillCodes { get; set; } = [];
        public int PlannedQuestionCount { get; set; }
        public int TimeLimitMinutes { get; set; }
    }

    public static class CourseFinalAvailability
    {
        public const string NotOpen = "NotOpen";
        public const string NotEligible = "NotEligible";
        public const string Available = "Available";
        public const string InProgress = "InProgress";
        public const string PendingSubmission = "PendingSubmission";
        public const string Completed = "Completed";
    }
}
