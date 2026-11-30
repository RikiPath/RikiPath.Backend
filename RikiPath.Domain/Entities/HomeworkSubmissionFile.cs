namespace RikiPath.Domain.Entities;

/// <summary>One file (photo / scan / PDF) of a learner submission. A submission may hold several files.</summary>
public class HomeworkSubmissionFile : Base
{
    public int Id { get; set; }
    public int HomeworkSubmissionId { get; set; }
    public HomeworkSubmission HomeworkSubmission { get; set; } = null!;
    /// <summary>Public identifier used by the API; the private storage reference is never sent to clients.</summary>
    public Guid FileKey { get; set; }
    public string StorageReference { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int SortOrder { get; set; }
}
