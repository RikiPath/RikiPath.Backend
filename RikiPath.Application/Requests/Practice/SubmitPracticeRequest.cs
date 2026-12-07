using RikiPath.Domain.Enums;
using System.Text.Json.Serialization;
using RikiPath.Application.IClients;

namespace RikiPath.Application.Requests.Practice
{
    public sealed class SubmitPracticeRequest
    {
        public SubmissionType Type { get; set; } = SubmissionType.Writing;

        /// <summary>Lưu bài viết mà chưa chấm khi giá trị là false.</summary>
        public bool GradeWithAi { get; set; } = true;

        /// <summary>Nội dung bài viết hoặc bản chép lời đã nhận dạng cho bài nói.</summary>
        public string? TextContent { get; set; }

        /// <summary>Bắt buộc khi Type = Kanji (ảnh chữ viết tay/typed).</summary>
        public string? ImageUrl { get; set; }

        /// <summary>Đường dẫn ghi âm nếu bài nói có lưu tệp.</summary>
        public string? AudioUrl { get; set; }

        /// <summary>Cấp độ JLPT tùy chọn dùng làm rubric tham chiếu (bắt buộc với Kanji; có thể bỏ trống khi Writing hoặc Speaking tự do).</summary>
        public int CertificateLevelId { get; set; }

        /// <summary>Tùy chọn: đề bài/chủ đề học viên đã viết, giúp AI chấm đúng ngữ cảnh hơn
        /// (vd: "Hãy viết về kỳ nghỉ hè của bạn"). Không có cũng chấm được, chỉ là kém ngữ cảnh hơn.</summary>
        public string? Topic { get; set; }

        // Set only by the trusted Speech endpoint after a server-to-server Azure assessment.
        [JsonIgnore]
        public PronunciationAssessmentResult? PronunciationAssessment { get; set; }

        [JsonIgnore]
        public SpeakingAudioFeedback? SpeakingAudioFeedback { get; set; }
    }
}
