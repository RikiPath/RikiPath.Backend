using System.Text.Json.Serialization;

namespace RikiPath.Application.Responses.Profile
{
    public class UserProfileResponse
    {
        public int UserId { get; set; }
        public string Email { get; set; } = string.Empty;
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public string? PendingEmail { get; set; }
        public string FullName { get; set; } = string.Empty;
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public string? PhoneNumber { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public string? AvatarUrl { get; set; }

        public string Role { get; set; } = string.Empty;
        public bool IsEmailVerified { get; set; }
        public bool IsPhoneVerified { get; set; }
        public bool HasPassword { get; set; }
        public bool GoogleLinked { get; set; }
        public List<string> AuthProviders { get; set; } = [];
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public string? StudyTimePreference { get; set; }
        public int CurrentStreak { get; set; }
        public int LongestStreak { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public int? TargetCertificateTypeId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public string? TargetCertificateTypeName { get; set; }

        public int? TargetJlptLevelId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public string? TargetJlptLevelName { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public int? StartingJlptLevelId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public string? StartingJlptLevelName { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public int? CurrentStudyLevelId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public string? CurrentStudyLevelName { get; set; }

        public string LearningMode { get; set; } = "STANDARD";

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public int? AssessedJlptLevelId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public string? AssessedJlptLevelName { get; set; }

        public string PlacementDecision { get; set; } = "NOT_TAKEN";

        public int? DailyStudyMinutesMin { get; set; }
        public string? DeclaredJlptCertificateCode { get; set; }
        public int? DailyStudyMinutesMax { get; set; }
        public int DailyStudyMinutes { get; set; }

        public int LearningGoalVersion { get; set; }
        public bool HasJlptCertificate { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public int? CertifiedJlptLevelId { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public string? CertifiedJlptLevelName { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public DateTime? TargetExamDate { get; set; }

        public bool EmailNotificationsEnabled { get; set; }
        public bool SystemNotificationsEnabled { get; set; }
        public Dictionary<string, bool> NotificationCategories { get; set; } = new();

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public LearnerSetupStateResponse? SetupState { get; set; }
    }
}
