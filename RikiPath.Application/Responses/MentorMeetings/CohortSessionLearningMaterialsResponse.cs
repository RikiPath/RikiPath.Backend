namespace RikiPath.Application.Responses.MentorMeetings;

public sealed record CohortSessionLearningMaterialsResponse(
    int CohortId,
    string CohortName,
    string Level,
    int SessionId,
    int SessionNumber,
    int CurriculumPosition,
    int LessonsAvailableForLevel,
    CohortLessonLearningMaterialResponse? Lesson,
    IReadOnlyList<CohortLessonSuggestionResponse> SuggestedLessons,
    IReadOnlyList<CohortLessonLearningMaterialResponse> SelectedLessons,
    bool IsPrepared,
    bool CanEdit);

public sealed record CohortLessonSuggestionResponse(
    int Id, string Title, string? Description, int SortOrder, int EstimatedMinutes,
    string LanguageSkill, string? Topic, int KanjiCount, int VocabularyCount, int GrammarCount);

public sealed record CohortLessonLearningMaterialResponse(
    int Id,
    string Title,
    string? Description,
    string? LearningObjectives,
    int EstimatedMinutes,
    int SortOrder,
    string LanguageSkill,
    string? Topic,
    IReadOnlyList<CohortLessonKanjiResponse> Kanji,
    IReadOnlyList<CohortLessonVocabularyResponse> Vocabulary,
    IReadOnlyList<CohortLessonGrammarResponse> Grammar);

public sealed record CohortLessonKanjiResponse(
    int Id,
    string Character,
    string Meaning,
    string? SinoVietnamese,
    string? OnYomi,
    string? KunYomi,
    int StrokeCount);

public sealed record CohortLessonVocabularyResponse(
    int Id,
    string Word,
    string Reading,
    string Meaning,
    string? ExampleSentence,
    string? ExampleSentenceMeaning);

public sealed record CohortLessonGrammarResponse(
    int Id,
    string Title,
    string Structure,
    string? UsageNotes,
    string? ExampleSentence,
    string? ExampleSentenceMeaning);
