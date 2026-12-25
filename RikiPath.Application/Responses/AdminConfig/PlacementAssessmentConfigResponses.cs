using System;
using System.Collections.Generic;

namespace RikiPath.Application.Responses.AdminConfig
{
    public sealed class PlacementAssessmentWorkspaceResponse
    {
        public List<PlacementAssessmentConfigResponse> Configs { get; set; } = [];
        public List<PlacementConfigLevelOptionResponse> AvailableLevels { get; set; } = [];
        public List<PlacementConfigSkillOptionResponse> AvailableSkills { get; set; } = [];
    }

    public sealed class PlacementConfigLevelOptionResponse
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string? CertificateTypeName { get; set; }
        public string? Description { get; set; }
        public int SortOrder { get; set; }
    }

    public sealed class PlacementConfigSkillOptionResponse
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Code { get; set; }
        public string NormalizedSkillCode { get; set; } = string.Empty;
        public string DisplayLabel { get; set; } = string.Empty;
        public bool IsPassageBased { get; set; }
    }

    public sealed class PlacementAssessmentConfigResponse
    {
        public int Id { get; set; }
        public int? CertificateLevelId { get; set; }
        public string? CertificateLevelCode { get; set; }
        public bool IsDefault => !CertificateLevelId.HasValue;
        public int TimeLimitMinutes { get; set; }
        public int MinSkillsForRadarChart { get; set; }
        public bool IsActive { get; set; }
        public int AssessmentSkillCount { get; set; }
        public int TotalAssessmentQuestions { get; set; }
        public int RequiredAssessmentQuestions { get; set; }
        public int ChartSkillCount { get; set; }
        public DateTime? CreatedDate { get; set; }
        public DateTime? ModifiedDate { get; set; }
        public List<PlacementAssessmentSkillConfigResponse> Skills { get; set; } = [];
    }

    public sealed class PlacementAssessmentSkillConfigResponse
    {
        public int Id { get; set; }
        public int LanguageSkillId { get; set; }
        public string LanguageSkillName { get; set; } = string.Empty;
        public string? LanguageSkillCode { get; set; }
        public string NormalizedSkillCode { get; set; } = string.Empty;
        public string DisplayLabel { get; set; } = string.Empty;
        public bool IsPassageBased { get; set; }
        public bool IncludeInAssessment { get; set; }
        public int QuestionCount { get; set; }
        public int? PassageCount { get; set; }
        public int? QuestionsPerPassage { get; set; }
        public bool IsOptional { get; set; }
        public int MinimumQuestionsRequired { get; set; }
        public double MinimumScorePercent { get; set; }
        public int AssessmentOrder { get; set; }
        public bool ShowOnResultChart { get; set; }
        public bool ShowAsZeroWhenMissing { get; set; }
        public int ChartDisplayOrder { get; set; }
    }
}
