namespace RikiPath.Application.Requests.Content
{
    public class ConfirmImportRequest
    {
        public string? SourceFileName { get; set; }
        public Guid? BatchId { get; set; }
        public bool SubmitForReview { get; set; }
        public bool AutoApprove { get; set; }
        public List<ConfirmImportRowRequest> Rows { get; set; } = new();
    }
}
