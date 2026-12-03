namespace RikiPath.Application.Responses.Content;

public sealed class UnifiedAuthorContentSearchRequest
{
    public string? Keyword { get; set; }
    public int? JlptLevelId { get; set; }
    public int? SkillId { get; set; }
    public string? Status { get; set; }
    public string? Scope { get; set; }
    public string? SortBy { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public sealed class UnifiedAuthorContentItem
{
    public string CanonicalId { get; set; } = string.Empty;
    public string SourceKind { get; set; } = string.Empty;
    public int? EntityId { get; set; }
    public int? ApprovalRequestId { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool IsMine { get; set; }
    public bool HasPendingProposal { get; set; }
    public int? PendingProposalId { get; set; }
    public string? PendingProposalStatus { get; set; }
    public string? ReviewNote { get; set; }
    public string? ReviewedByName { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public bool HasReviewFeedback { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public int? CertificateLevelId { get; set; }
    public string? JlptLevelName { get; set; }

    // Vocabulary
    public string? Word { get; set; }
    public string? Reading { get; set; }
    public string? Meaning { get; set; }
    public string? ExampleSentence { get; set; }
    public string? ExampleSentenceMeaning { get; set; }
    public string? AudioUrl { get; set; }

    // Kanji
    public string? Character { get; set; }
    public string? SinoVietnamese { get; set; }
    public string? OnYomi { get; set; }
    public string? KunYomi { get; set; }
    public int? StrokeCount { get; set; }
    public string? StrokeOrderUrl { get; set; }

    // Grammar & Lesson shared
    public string? Title { get; set; }
    public string? Structure { get; set; }
    public string? Explanation { get; set; }
    public string? Description { get; set; }

    // Lesson
    public int? LanguageSkillId { get; set; }
    public string? SkillName { get; set; }
    public string? TopicTitle { get; set; }
    public int? SortOrder { get; set; }
    public int? EstimatedMinutes { get; set; }
    public int? VocabularyCount { get; set; }
    public int? KanjiCount { get; set; }
    public int? GrammarCount { get; set; }
}

public sealed class UnifiedAuthorContentSearchResponse
{
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int UnfilteredTotalCount { get; set; }
    public bool HasLegacyDrafts { get; set; }
    public IReadOnlyList<UnifiedAuthorContentItem> Items { get; set; } = [];
}
