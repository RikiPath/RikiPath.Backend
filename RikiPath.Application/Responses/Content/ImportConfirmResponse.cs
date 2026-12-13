namespace RikiPath.Application.Responses.Content
{
    public class ImportConfirmResponse
    {
        public Guid BatchId { get; set; }
        /// <summary>Tổng số bản nháp đã lưu trong BatchId này, kể cả các phần gửi trước.</summary>
        public int DraftsCreatedCount { get; set; }

        /// <summary>Số dòng bị bỏ qua trong request hiện tại, gồm cả các dòng đã lưu trước đó.</summary>
        public int SkippedCount { get; set; }

        /// <summary>Số mục đã được tự động duyệt và mapping (chỉ có khi Admin chọn AutoApprove).</summary>
        public int? PublishedCount { get; set; }

        /// <summary>Số mục đã được duyệt trước đó trong cùng BatchId.</summary>
        public int? AlreadyApprovedCount { get; set; }

        /// <summary>Danh sách lỗi chi tiết nếu có mục không mapping được khi AutoApprove.</summary>
        public List<BulkReviewItemResult>? PublishFailures { get; set; }
    }
}
