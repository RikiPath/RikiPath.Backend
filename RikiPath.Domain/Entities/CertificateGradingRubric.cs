using System.Collections.Generic;

namespace RikiPath.Domain.Entities;

/// <summary>
/// Bộ khung tiêu chí & thang xếp hạng chấm điểm theo Chứng chỉ / Cấp độ do Admin cấu hình.
/// Dùng chung cho cả chấm kết quả Mock Test (thi thử) lẫn AI chấm luyện tập Writing / Speaking.
/// </summary>
public class CertificateGradingRubric : Base
{
    public const string ScopeMockTest = "MockTest";
    public const string ScopePracticeWriting = "PracticeWriting";
    public const string ScopePracticeSpeaking = "PracticeSpeaking";

    public int Id { get; set; }

    public int CertificateTypeId { get; set; }
    public CertificateType CertificateType { get; set; } = null!;

    public int? CertificateLevelId { get; set; }
    public CertificateLevel? CertificateLevel { get; set; }

    public int? LanguageSkillId { get; set; }
    public LanguageSkill? LanguageSkill { get; set; }

    /// <summary>MockTest | PracticeWriting | PracticeSpeaking.</summary>
    public string EvaluationScope { get; set; } = ScopeMockTest;

    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? ReferenceStandard { get; set; }

    /// <summary>Tổng điểm tối đa của bộ tiêu chí (VD: 180 JLPT, 200 Kanken, 100 JSST).</summary>
    public double MaxTotalScore { get; set; } = 100d;

    /// <summary>Ngưỡng tổng điểm đạt (null nếu chứng chỉ chỉ xếp hạng theo Band như JSST LV1–LV10).</summary>
    public double? PassingScore { get; set; }

    /// <summary>Prompt chỉ dẫn chuyên biệt cho chứng chỉ/cấp độ này khi AI chấm (tùy chọn).</summary>
    public string? SystemPromptOverride { get; set; }

    /// <summary>JSON mảng GradingBandConfig định nghĩa thang xếp hạng theo điểm.</summary>
    public string? ScoringBandsJson { get; set; }

    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 1;

    public List<CertificateGradingCriterion>? Criteria { get; set; }
    public List<GradingResult>? GradingResults { get; set; }
}
