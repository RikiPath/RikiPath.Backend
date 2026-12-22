using System.Collections.Generic;

namespace RikiPath.Application.Requests.AdminConfig
{
    public sealed class SavePlacementAssessmentConfigRequest
    {
        public int? CertificateLevelId { get; set; }
        public int TimeLimitMinutes { get; set; } = 30;
        public int MinSkillsForRadarChart { get; set; } = 3;
        public bool IsActive { get; set; } = true;
        public List<SavePlacementAssessmentSkillConfigRequest> Skills { get; set; } = [];
    }

    public sealed class SavePlacementAssessmentSkillConfigRequest
    {
        public int LanguageSkillId { get; set; }
        public bool IncludeInAssessment { get; set; } = true;
        public int QuestionCount { get; set; }
        public int? PassageCount { get; set; }
        public int? QuestionsPerPassage { get; set; }
        public bool IsOptional { get; set; }
        public int MinimumQuestionsRequired { get; set; } = 3;
        public double MinimumScorePercent { get; set; } = 60d;
        public int AssessmentOrder { get; set; } = 1;
        public bool ShowOnResultChart { get; set; } = true;
        public bool ShowAsZeroWhenMissing { get; set; }
        public int ChartDisplayOrder { get; set; } = 1;
    }
}
