namespace RikiPath.Application.Responses.Lessons;

public sealed class LearnerTopicSearchResponse
{
    public int Total { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public IReadOnlyList<LearnerTopicItemResponse> Items { get; init; } = [];
}

public sealed class LearnerTopicItemResponse
{
    public int Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string? Description { get; init; }
    public int LessonCount { get; init; }
}

public sealed class LearnerTopicLessonsResponse
{
    public int TopicId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string? Description { get; init; }
    public int Total { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public IReadOnlyList<LessonDetailResponse> Lessons { get; init; } = [];
}
