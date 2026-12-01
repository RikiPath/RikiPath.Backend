using System.ComponentModel.DataAnnotations;

namespace RikiPath.Application.Responses.ClassQuizzes;

public sealed record QuizOptionDto(int OptionId, string Content, string? ImageUrl, bool? IsCorrect);

/// <summary>One question of the bank or of a quiz version. Answer fields are filled only where the viewer may see them.</summary>
public sealed record QuizQuestionDto(
    int QuestionId,
    string SkillCode,
    string LevelCode,
    string Content,
    string? ImageUrl,
    string? AudioUrl,
    int? PassageId,
    string? PassageTitle,
    string? PassageText,
    string? Topic,
    string? Difficulty,
    string? Source,
    bool IsCustom,
    List<QuizOptionDto> Options,
    int? CorrectOptionId,
    int? SelectedOptionId,
    bool? IsCorrect,
    string? Explanation);

public sealed record QuizSkillCountDto(string SkillCode, int QuestionCount);

public sealed record QuizSkillResultDto(string SkillCode, int CorrectCount, int TotalCount, double ScorePercent);

/// <summary>Status: NotStarted | InProgress | Completed | Overdue.</summary>
public sealed record QuizLearnerRowDto(
    int AssignmentId,
    int LearnerId,
    string LearnerName,
    string? AvatarUrl,
    int EnrollmentId,
    string Status,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc,
    double? ScorePercent,
    int? CorrectCount,
    int? TotalCount,
    List<QuizSkillResultDto> Skills);

public sealed record MentorQuizListItemDto(
    int QuizId,
    int CohortId,
    string CohortName,
    string Title,
    string LevelCode,
    List<QuizSkillCountDto> Skills,
    int QuestionCount,
    int TimeLimitMinutes,
    DateTime DueAtUtc,
    DateTime PublishedAtUtc,
    int AssignedCount,
    int CompletedCount,
    double? AverageScorePercent,
    string Status,
    bool ClassCompleted = false,
    /// <summary>Comparison series + structure ("s:{series}|skill:count,..."); only quizzes with the same key are compared.</summary>
    string? StructureKey = null);

public sealed record MentorQuizDetailDto(
    MentorQuizListItemDto Quiz,
    List<QuizLearnerRowDto> Learners,
    List<QuizQuestionDto> Questions);

public sealed record LearnerQuizCardDto(
    int AssignmentId,
    int QuizId,
    int CohortId,
    int EnrollmentId,
    string CohortName,
    string Title,
    string LevelCode,
    List<QuizSkillCountDto> Skills,
    int QuestionCount,
    int TimeLimitMinutes,
    DateTime DueAtUtc,
    string Status,
    int? AttemptId,
    DateTime? CompletedAtUtc,
    double? ScorePercent,
    bool ClassCompleted = false);

/// <summary>Learner/Mentor result. <see cref="AnswersReleased"/> controls whether answer keys and explanations are included.</summary>
public sealed record QuizResultDto(
    LearnerQuizCardDto Quiz,
    int CorrectCount,
    int TotalCount,
    double ScorePercent,
    int DurationSeconds,
    List<QuizSkillResultDto> Skills,
    bool AnswersReleased,
    DateTime? AnswersReleaseAtUtc,
    List<QuizQuestionDto> Questions);

public sealed record QuizBankDto(string LevelCode, List<QuizQuestionDto> Questions);

public sealed class CreateClassQuizRequest
{
    [Required, MaxLength(200)] public string Title { get; set; } = string.Empty;
    [Range(1, 240)] public int TimeLimitMinutes { get; set; }
    public DateTime DueAtUtc { get; set; }
    /// <summary>Null or empty = every learner currently enrolled in the class.</summary>
    public List<int>? LearnerIds { get; set; }
    /// <summary>Earlier quiz of this class with the same structure that this quiz is an equivalent re-test of
    /// (Mentor's explicit choice). Without it the quiz starts its own series and is never used to measure change.</summary>
    public int? ComparableWithQuizId { get; set; }
    public List<ClassQuizItemRequest> Items { get; set; } = [];
}

/// <summary>Either a bank question (<see cref="BankQuestionId"/>) or a Mentor-authored single-choice question.</summary>
public sealed class ClassQuizItemRequest
{
    public int? BankQuestionId { get; set; }
    public string? SkillCode { get; set; }
    [MaxLength(2000)] public string? Content { get; set; }
    public List<string>? Options { get; set; }
    public int? CorrectOptionIndex { get; set; }
    [MaxLength(2000)] public string? Explanation { get; set; }
    [MaxLength(8000)] public string? PassageText { get; set; }
    [MaxLength(1000)] public string? AudioUrl { get; set; }
    [MaxLength(1000)] public string? ImageUrl { get; set; }
}
