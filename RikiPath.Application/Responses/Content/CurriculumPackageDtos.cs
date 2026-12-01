namespace RikiPath.Application.Responses.Content
{
    public sealed class CurriculumPackageArchiveInfo
    {
        public string FileName { get; set; } = string.Empty;
        public string? LevelCode { get; set; }
        public bool Exists { get; set; }
        public long SizeBytes { get; set; }
        public int EntryCount { get; set; }
        public int UnsafeEntryCount { get; set; }
        public string? Sha256Short { get; set; }
    }

    public sealed class CurriculumPackageLevelSummary
    {
        public string LevelCode { get; set; } = string.Empty;
        public int? CertificateLevelId { get; set; }
        public int TopicCount { get; set; }
        public int LessonCount { get; set; }
        public int VocabularyCount { get; set; }
        public int KanjiCount { get; set; }
        public int GrammarCount { get; set; }
        public int PracticeExerciseCount { get; set; }
        public int MockTestCount { get; set; }
        public int AudioCount { get; set; }
        public int ImageCount { get; set; }
        public int SrsTemplateCount { get; set; }
    }

    public sealed class CurriculumPackageChapterInfo
    {
        public string LevelCode { get; set; } = string.Empty;
        public string TopicCode { get; set; } = string.Empty;
        public int OrderIndex { get; set; }
        public string TitleVi { get; set; } = string.Empty;
        public string? TitleJa { get; set; }
        public string? Description { get; set; }
        public int LessonCount { get; set; }
        public int ExistingPublishedLessonCount { get; set; }
        public int ExistingDraftCount { get; set; }
    }

    public sealed class CurriculumPackageInventoryResponse
    {
        public bool PackageRootFound { get; set; }
        public string? PackageRootDisplay { get; set; }
        public int TotalGlobalSrsTemplates { get; set; }
        public List<CurriculumPackageArchiveInfo> Archives { get; set; } = [];
        public List<CurriculumPackageLevelSummary> Levels { get; set; } = [];
        public List<CurriculumPackageChapterInfo> Chapters { get; set; } = [];
        public List<string> Warnings { get; set; } = [];
    }

    public sealed class CurriculumPackagePreviewRequest
    {
        public List<string>? Levels { get; set; }
        public List<string>? TopicCodes { get; set; }
        public List<string>? MockTestIds { get; set; }
        public bool IncludeLessons { get; set; } = true;
        public bool IncludeVocabKanjiGrammar { get; set; } = true;
        public bool IncludePracticeExercises { get; set; } = true;
        public bool IncludeSrsTemplates { get; set; } = true;
        public bool IncludeMockTests { get; set; } = true;
        public bool UploadAssets { get; set; } = true;
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 25;
    }

    public sealed class CurriculumPackagePreviewItemResponse
    {
        public string ExternalId { get; set; } = string.Empty;
        public string EntityType { get; set; } = string.Empty;
        public string LevelCode { get; set; } = string.Empty;
        public string? TopicCode { get; set; }
        public string RowKey { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Action { get; set; } = "New";
        public string Status { get; set; } = "Draft";
        public bool PublishedReady { get; set; }
        public string? AudioAsset { get; set; }
        public string? ImageAsset { get; set; }
        public int ChildCount { get; set; }
        public List<string> Warnings { get; set; } = [];
        public List<string> Errors { get; set; } = [];
    }

    public sealed class CurriculumPackageIssueResponse
    {
        public string Severity { get; set; } = "Warning";
        public string Code { get; set; } = string.Empty;
        public string Target { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    public sealed class CurriculumPackagePreviewResponse
    {
        public List<string> SelectedLevels { get; set; } = [];
        public List<string> SelectedTopicCodes { get; set; } = [];
        public int TotalItems { get; set; }
        public int NewCount { get; set; }
        public int ExistingCount { get; set; }
        public int ModifiedCount { get; set; }
        public int WarningCount { get; set; }
        public int ErrorCount { get; set; }
        public int AudioAssetCount { get; set; }
        public int ImageAssetCount { get; set; }
        public bool CanConfirm { get; set; }
        public Dictionary<string, int> ByEntityType { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> DependencyOrder { get; set; } = [];
        public List<CurriculumPackageIssueResponse> Issues { get; set; } = [];
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 25;
        public int TotalPages { get; set; } = 1;
        public List<CurriculumPackagePreviewItemResponse> Items { get; set; } = [];
    }

    public sealed class CurriculumPackageConfirmRequest
    {
        public List<string>? Levels { get; set; }
        public List<string>? TopicCodes { get; set; }
        public List<string>? MockTestIds { get; set; }
        public bool IncludeLessons { get; set; } = true;
        public bool IncludeVocabKanjiGrammar { get; set; } = true;
        public bool IncludePracticeExercises { get; set; } = true;
        public bool IncludeSrsTemplates { get; set; } = true;
        public bool IncludeMockTests { get; set; } = true;
        public bool UploadAssets { get; set; } = true;
        public string? IdempotencyKey { get; set; }
    }

    public sealed class CurriculumPackageConfirmResponse
    {
        public Guid BatchId { get; set; }
        public string Status { get; set; } = "Draft";
        public bool PublishedReady { get; set; }
        public string RightsStatus { get; set; } = "Pending";
        public int DraftsCreatedCount { get; set; }
        public int SkippedExistingCount { get; set; }
        public int UploadedAudioCount { get; set; }
        public int UploadedImageCount { get; set; }
        public Dictionary<string, int> ByEntityType { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<int> CreatedRequestIds { get; set; } = [];
        public List<string> Warnings { get; set; } = [];
    }

    public sealed class SrsCardTemplateImportPayloadResponse
    {
        public string CardType { get; set; } = "Vocabulary";
        public string FrontText { get; set; } = string.Empty;
        public string BackText { get; set; } = string.Empty;
        public string? Reading { get; set; }
        public string? Meaning { get; set; }
        public string? ExampleSentence { get; set; }
        public string? ExampleMeaning { get; set; }
        public string? UsageNotes { get; set; }
        public string? AudioUrl { get; set; }
        public int CertificateLevelId { get; set; }
        public string CertificateLevelCode { get; set; } = string.Empty;
        public string NormalizedContentKey { get; set; } = string.Empty;
        public string? ExternalStableId { get; set; }
    }
}
