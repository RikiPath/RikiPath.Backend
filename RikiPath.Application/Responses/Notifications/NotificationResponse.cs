namespace RikiPath.Application.Responses.Notifications
{
    public class NotificationResponse
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public bool IsRead { get; set; }
        public string? LinkUrl { get; set; }
        public DateTime CreatedAt { get; set; }
        public bool HasDeferredPushRetry { get; set; }
        public int? PushBackoffSeconds { get; set; }
        public string SemanticCategory { get; set; } = "info";
        public bool ActionRequired { get; set; }
        /// <summary>
        /// Explicit lifecycle action state: "pending" | "resolved" | "unavailable" | null (informational).
        /// Strictly independent of IsRead.
        /// </summary>
        public string? ActionStatus { get; set; }
        public string? EntityType { get; set; }
        public int? EntityId { get; set; }
        public string? EntityStatus { get; set; }
        public string? EntityStatusLabel { get; set; }
        public bool? EntityExists { get; set; }
    }
}
