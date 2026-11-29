namespace RikiPath.Application.Responses.Content;

public sealed class MockPassageImportPayloadResponse
{
    public string PassageCode { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? PassageText { get; set; }
    public string? Instructions { get; set; }
    public string? ListeningSection { get; set; }
    public string? AudioUrl { get; set; }
    public string? AudioTranscript { get; set; }
    public string? ImageUrl { get; set; }
    public int SortOrder { get; set; }
    public string? SourceReference { get; set; }
}
