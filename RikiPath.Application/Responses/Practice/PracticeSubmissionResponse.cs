using RikiPath.Domain.Enums;
using RikiPath.Application.IClients;
using System.Text.Json.Serialization;

namespace RikiPath.Application.Responses.Practice
{
    /// <summary>Điểm + nhận xét cho MỘT tiêu chí chấm (vd: Ngữ pháp, Từ vựng, Nội dung...).</summary>
    public sealed class GradingCriterionResponse
    {
        public string Name { get; set; } = string.Empty;

        /// <summary>Thang điểm 0-10 cho tiêu chí này.</summary>
        public double Score { get; set; }

        public string Comment { get; set; } = string.Empty;
    }

    /// <summary>Một lỗi cụ thể AI tìm thấy trong bài, kèm câu gốc + đề xuất sửa.</summary>
    public sealed class EssayCorrectionResponse
    {
        public string Original { get; set; } = string.Empty;
        public string Suggestion { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
    }

    /// <summary>Gợi ý cách diễn đạt tự nhiên hơn trong ngữ cảnh giao tiếp tiếng Nhật.</summary>
    public sealed class NaturalExpressionSuggestionResponse
    {
        public string Original { get; set; } = string.Empty;
        public string Natural { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
    }

    public sealed class GradingResultResponse
    {
        /// <summary>Điểm bài viết; không có với Speaking.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? OverallScore { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<GradingCriterionResponse>? Criteria { get; set; } = new();
        public List<string> Strengths { get; set; } = new();
        public List<string> Improvements { get; set; } = new();
        public List<EssayCorrectionResponse> Corrections { get; set; } = new();
        public List<NaturalExpressionSuggestionResponse> NaturalExpressions { get; set; } = new();
        public string? EvaluationMode { get; set; }
        public bool AcousticAnalysisAvailable { get; set; }
        public DateTime GradedAt { get; set; }
        public SpeakingAudioFeedback? SpeakingAudioFeedback { get; set; }
    }

    public sealed class SubmitPracticeResponse
    {
        public int SubmissionId { get; set; }
        public SubmissionType Type { get; set; }
        public DateTime SubmittedAt { get; set; }
        public string? Transcript { get; set; }

        /// <summary>null nếu chưa có kết quả AI; Speaking chỉ có nhận xét, không có điểm.</summary>
        public GradingResultResponse? Grading { get; set; }

        /// <summary>Lý do chưa có Grading (vd: "Loại bài này chưa hỗ trợ chấm tự động." hoặc lỗi AI tạm thời).
        /// Bài vẫn được lưu — học viên có thể gọi Regrade để chấm lại sau.</summary>
        public string? GradingNote { get; set; }
    }

    public sealed class PracticeSubmissionDetailResponse
    {
        public int Id { get; set; }
        public SubmissionType Type { get; set; }
        public string? TextContent { get; set; }
        public string? ImageUrl { get; set; }
        public string? AudioUrl { get; set; }
        public string? Topic { get; set; }
        public string? ReferenceText { get; set; }
        public string CertificateLevelCode { get; set; } = string.Empty;
        public DateTime SubmittedAt { get; set; }
        public GradingResultResponse? Grading { get; set; }
    }

    public sealed class PracticeSubmissionSummaryResponse
    {
        public int Id { get; set; }
        public SubmissionType Type { get; set; }
        public string CertificateLevelCode { get; set; } = string.Empty;
        public DateTime SubmittedAt { get; set; }
        public bool IsGraded { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? OverallScore { get; set; }
    }
}
