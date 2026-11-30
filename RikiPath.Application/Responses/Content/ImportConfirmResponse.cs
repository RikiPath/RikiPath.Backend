namespace RikiPath.Application.Responses.Content
{
    public class ImportConfirmResponse
    {
        public Guid BatchId { get; set; }
        /// <summary>Tổng số bản nháp đã lưu trong BatchId này, kể cả các phần gửi trước.</summary>
        public int DraftsCreatedCount { get; set; }

        /// <summary>Số dòng bị bỏ qua trong request hiện tại, gồm cả các dòng đã lưu trước đó.</summary>
        public int SkippedCount { get; set; }
    }
}
