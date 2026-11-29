
namespace RikiPath.Domain.Entities;

/// <summary>A question in a mock test section.</summary>
public class MockQuestion : Base
{
    public int Id { get; set; }
    public Guid QuestionIdentity { get; set; } = Guid.NewGuid();
    public string QuestionText { get; set; } = string.Empty;
    /// <summary>Question interaction kind, e.g. SingleChoice, MultipleChoice, Ordering, FillBlank, or ShortAnswer.</summary>
    public string QuestionType { get; set; } = "SingleChoice";
    /// <summary>Interaction metadata shown to the client (tokens, blanks, matching columns, etc.).</summary>
    public string? InteractionDataJson { get; set; }
    /// <summary>Structured answer definition for interactions that cannot be represented by one option ID.</summary>
    public string? AnswerKeyJson { get; set; }
    public string? AudioUrl { get; set; }
    /// <summary>Japanese listening transcript used by server-side grading, never an exam prompt.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? AudioTranscript { get; set; }
    public string? ImageUrl { get; set; }
    public string? Explanation { get; set; }
    public int SortOrder { get; set; }
    public int GroupSortOrder { get; set; }
    public int? MockTestSectionId { get; set; }
    public MockTestSection? MockTestSection { get; set; }
    public int QuestionVersion { get; set; } = 1;
    public int? PassageId { get; set; }
    public ContentPassage? Passage { get; set; }
    public string? TemplateKind { get; set; }
    public string? QuestionGroupTitle { get; set; }
    public string? PlaybackPolicyJson { get; set; }
    public string? SkillMetadataJson { get; set; }
    public string? OptionsJson { get; set; }
    public string? Difficulty { get; set; }
    public string? Topic { get; set; }
    public string? TagsJson { get; set; }

    public string SourceType { get; set; } = "Manual";
    public string? SourceReference { get; set; }
    public string? AiProvenanceJson { get; set; }
    public string ContentFingerprint { get; set; } = string.Empty;
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public int Version
    {
        get => QuestionVersion;
        set => QuestionVersion = value;
    }
    public int? ParentQuestionId { get; set; }
    public bool IsArchivedVersion { get; set; }
    public List<MockQuestionOption>? Options { get; set; }
    public List<MockTestAnswer>? Answers { get; set; }
}
