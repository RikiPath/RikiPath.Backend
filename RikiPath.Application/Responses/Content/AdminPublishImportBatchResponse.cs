using RikiPath.Application.Services;

namespace RikiPath.Application.Responses.Content;

public sealed class AdminPublishImportBatchResponse
{
    public Guid BatchId { get; set; }
    public int TotalCount { get; set; }
    public int PublishedCount { get; set; }
    public int AlreadyApprovedCount { get; set; }
    public int RemainingCount { get; set; }
    public List<BulkReviewItemResult> Failures { get; set; } = new();
}

public sealed class AdminZipDirectImportResponse
{
    public string WorkbookFileName { get; set; } = string.Empty;
    public Guid BatchId { get; set; }
    public int MediaCount { get; set; }
    public int ActionableCount { get; set; }
    public int PublishedCount { get; set; }
    public int AlreadyApprovedCount { get; set; }
    public int SkippedCount { get; set; }
    public int InvalidCount { get; set; }
    public List<BulkReviewItemResult> Failures { get; set; } = new();
    public IReadOnlyList<ZipExcelReviewRow> Rows { get; set; } = [];
    public IReadOnlyList<ZipExcelTopicReviewRow> Topics { get; set; } = [];
}
