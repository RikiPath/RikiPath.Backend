namespace RikiPath.Domain.Entities;

/// <summary>
/// Một tiêu chí con hoặc phần chấm điểm thuộc CertificateGradingRubric.
/// </summary>
public class CertificateGradingCriterion : Base
{
    public const string SourceObjective = "Objective";
    public const string SourceText = "Text";
    public const string SourceTranscript = "Transcript";
    public const string SourceAudio = "Audio";

    public int Id { get; set; }

    public int RubricId { get; set; }
    public CertificateGradingRubric Rubric { get; set; } = null!;

    public int? CertificateSectionId { get; set; }
    public CertificateSection? CertificateSection { get; set; }

    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>Điểm tối đa của tiêu chí/phần thi (VD: 10 điểm tiêu chí AI, 60 điểm phần JLPT, 40 điểm phần Kanken).</summary>
    public double MaxScore { get; set; } = 10d;

    /// <summary>Điểm liệt / ngưỡng tối thiểu cần đạt của phần thi (nếu có).</summary>
    public double? PassingScore { get; set; }

    /// <summary>Trọng số % khi AI tổng hợp điểm 0–100 cho Writing/Speaking (tổng = 100; 0 cho MockTest chấm theo điểm phần).</summary>
    public int WeightPercent { get; set; }

    /// <summary>Objective | Text | Transcript | Audio.</summary>
    public string EvaluationSource { get; set; } = SourceText;

    public bool IsRequired { get; set; } = true;
    public int SortOrder { get; set; } = 1;
}
