namespace RikiPath.Domain.Entities;

/// <summary>
/// A Mentor file attached to a homework assignment (đề bài or internal đáp án). Backend keeps one assignment row per
/// recipient, so the same uploaded object is linked to every row of the giao bài and shares one <see cref="FileKey"/>.
/// </summary>
public class HomeworkAssignmentAttachment : Base
{
    public const string PromptKind = "Prompt";
    public const string AnswerKeyKind = "AnswerKey";

    public int Id { get; set; }
    public int HomeworkAssignmentId { get; set; }
    public HomeworkAssignment HomeworkAssignment { get; set; } = null!;
    /// <summary>Public identifier shared by the copies of one upload; storage references are never sent to clients.</summary>
    public Guid FileKey { get; set; }
    /// <summary><c>Prompt</c> (visible to learners) or <c>AnswerKey</c> (Mentor/Admin only).</summary>
    public string Kind { get; set; } = PromptKind;
    public string StorageReference { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int SortOrder { get; set; }
}
