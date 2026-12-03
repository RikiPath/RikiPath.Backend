namespace RikiPath.Application.Responses.LearningPaths
{
    /// <summary>
    /// Real server-side state of the learner's latest AI learning-path generation.
    /// Every field reflects work the server has actually done; nothing is simulated.
    /// The state lives in this API process only: a server restart resets it to "idle".
    /// </summary>
    public class LearningPathGenerationStatusResponse
    {
        /// <summary>idle | running | succeeded | failed</summary>
        public string State { get; set; } = LearningPathGenerationStates.Idle;

        /// <summary>generate (first ACTIVE path) | preview (DRAFT for a level change).</summary>
        public string? Kind { get; set; }

        /// <summary>preparing | analyzing | designing | saving — the step the server is executing now.</summary>
        public string? Stage { get; set; }

        /// <summary>Number of 30-day AI batches already accepted.</summary>
        public int? CompletedBatches { get; set; }

        /// <summary>Total number of 30-day AI batches the plan needs (known once the plan length is computed).</summary>
        public int? TotalBatches { get; set; }

        public int? PlanDurationDays { get; set; }

        /// <summary>
        /// True when the work keeps running on the server if the learner leaves the page
        /// (generate). False when closing the request cancels it (preview).
        /// </summary>
        public bool ContinuesWhenClientLeaves { get; set; }

        public DateTime? StartedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? FinishedAt { get; set; }

        /// <summary>Saved path id when State = succeeded.</summary>
        public int? PathId { get; set; }

        public string? ErrorCode { get; set; }
        public string? ErrorMessage { get; set; }

        /// <summary>
        /// True only when the server confirmed no AI credit was consumed by this failed run
        /// (credit was never reserved, or the reservation was refunded). Null when unknown.
        /// </summary>
        public bool? CreditsPreserved { get; set; }
    }

    public static class LearningPathGenerationStates
    {
        public const string Idle = "idle";
        public const string Running = "running";
        public const string Succeeded = "succeeded";
        public const string Failed = "failed";
    }

    public static class LearningPathGenerationStages
    {
        public const string Preparing = "preparing";
        public const string Analyzing = "analyzing";
        public const string Designing = "designing";
        public const string Saving = "saving";
    }
}
