using System.Collections.Generic;
using RikiPath.Domain;

namespace RikiPath.Application.Responses.AdminConfig;

public sealed class CertificateGradingRubricWorkspaceResponse
{
    public List<CertificateGradingRubricResponse> Rubrics { get; set; } = [];
    public List<RubricCertificateTypeOption> CertificateTypes { get; set; } = [];
    public List<RubricCertificateLevelOption> CertificateLevels { get; set; } = [];
    public List<RubricCertificateSectionOption> CertificateSections { get; set; } = [];
    public List<RubricLanguageSkillOption> LanguageSkills { get; set; } = [];
}

public sealed class CertificateGradingRubricResponse
{
    public int Id { get; set; }
    public int CertificateTypeId { get; set; }
    public string CertificateTypeName { get; set; } = string.Empty;
    public int? CertificateLevelId { get; set; }
    public string? CertificateLevelCode { get; set; }
    public int? LanguageSkillId { get; set; }
    public string? LanguageSkillName { get; set; }
    public string EvaluationScope { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? ReferenceStandard { get; set; }
    public double MaxTotalScore { get; set; }
    public double? PassingScore { get; set; }
    public string? SystemPromptOverride { get; set; }
    public List<GradingBandConfig> ScoringBands { get; set; } = [];
    public bool IsActive { get; set; }
    public int SortOrder { get; set; }
    public int TotalWeightPercent { get; set; }
    public List<CertificateGradingCriterionResponse> Criteria { get; set; } = [];
}

public sealed class CertificateGradingCriterionResponse
{
    public int Id { get; set; }
    public int RubricId { get; set; }
    public int? CertificateSectionId { get; set; }
    public string? CertificateSectionCode { get; set; }
    public string? CertificateSectionName { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public double MaxScore { get; set; }
    public double? PassingScore { get; set; }
    public int WeightPercent { get; set; }
    public string EvaluationSource { get; set; } = string.Empty;
    public bool IsRequired { get; set; }
    public int SortOrder { get; set; }
}

public sealed class RubricCertificateTypeOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
}

public sealed class RubricCertificateLevelOption
{
    public int Id { get; set; }
    public int CertificateTypeId { get; set; }
    public string CertificateTypeName { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string? Description { get; set; }
}

public sealed class RubricCertificateSectionOption
{
    public int Id { get; set; }
    public int CertificateLevelId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int MaxScore { get; set; }
    public int PassingScore { get; set; }
}

public sealed class RubricLanguageSkillOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
}
