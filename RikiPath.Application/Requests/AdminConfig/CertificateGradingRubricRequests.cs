using System.Collections.Generic;
using RikiPath.Domain;

namespace RikiPath.Application.Requests.AdminConfig;

public sealed class SaveCertificateGradingRubricRequest
{
    public int CertificateTypeId { get; set; }
    public int? CertificateLevelId { get; set; }
    public int? LanguageSkillId { get; set; }
    public string EvaluationScope { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? ReferenceStandard { get; set; }
    public double MaxTotalScore { get; set; } = 100d;
    public double? PassingScore { get; set; }
    public string? SystemPromptOverride { get; set; }
    public List<GradingBandConfig> ScoringBands { get; set; } = [];
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 1;
    public List<SaveCertificateGradingCriterionRequest> Criteria { get; set; } = [];
}

public sealed class SaveCertificateGradingCriterionRequest
{
    public int? Id { get; set; }
    public int? CertificateSectionId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public double MaxScore { get; set; } = 10d;
    public double? PassingScore { get; set; }
    public int WeightPercent { get; set; }
    public string EvaluationSource { get; set; } = "Text";
    public bool IsRequired { get; set; } = true;
    public int SortOrder { get; set; } = 1;
}
