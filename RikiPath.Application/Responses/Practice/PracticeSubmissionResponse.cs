using RikiPath.Domain.Enums;
using RikiPath.Application.IClients;
using System.Text.Json.Serialization;

namespace RikiPath.Application.Responses.Practice
{
    /// <summary>Điểm + nhận xét cho MỘT tiêu chí chấm (vd: Ngữ pháp, Từ vựng, Nội dung, Phát âm...).</summary>
    public sealed class GradingCriterionResponse
    {
        public string Name { get; set; } = string.Empty;

        /// <summary>Điểm đạt được cho tiêu chí này (theo thang điểm do Admin cấu hình).</summary>
        public double Score { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? MaxScore { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? WeightPercent { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? EvaluationSource { get; set; }

        public string Comment { get; set; } = string.Empty;
    }

    /// <summary>Mức Band xếp loại quy đổi tự động từ điểm tổng theo thang do Admin cấu hình.</summary>
    public sealed class GradingBandResponse
    {
        public string Code { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public double MinScore { get; set; }
        public double MaxScore { get; set; }
        public string Descriptor { get; set; } = string.Empty;
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ReferenceStandard { get; set; }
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
        /// <summary>Điểm tổng quy đổi thang 0–100 theo trọng số tiêu chí do Admin cấu hình.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? OverallScore { get; set; }

        /// <summary>Mức Band quy đổi tự động từ thang điểm do Admin cấu hình (VD: Hạng B theo J.Test hoặc Level 6 theo JSST).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public GradingBandResponse? AwardedBand { get; set; }

        /// <summary>Tên khung tiêu chí tham chiếu do Admin cấu hình tại thời điểm chấm.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ReferenceStandard { get; set; }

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

        /// <summary>Trạng thái kiểm chứng đầu ra AI: Verified (đã qua bộ kiểm chứng) hoặc NeedsReview (lệch điểm đối chứng / có cảnh báo).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? VerificationStatus { get; set; }

        /// <summary>Mức độ tin cậy của kết quả chấm AI: High, Medium hoặc Low.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ConfidenceLevel { get; set; }

        /// <summary>Danh sách cảnh báo minh bạch phát sinh trong quá trình kiểm chứng (vd: lọc lỗi không khớp nguyên văn, lệch điểm đối chứng 2 lượt).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? VerificationWarnings { get; set; }

        /// <summary>Độ lệch điểm giữa 2 lượt chấm đối chứng (nếu Admin bật kiểm chứng chéo).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? CrossCheckScoreDiff { get; set; }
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
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? AwardedBandCode { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? AwardedBandLabel { get; set; }
    }
}
