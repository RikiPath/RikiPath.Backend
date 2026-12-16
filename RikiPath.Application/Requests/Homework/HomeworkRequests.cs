using System.ComponentModel.DataAnnotations;
using RikiPath.Application.Responses.Homework;

namespace RikiPath.Application.Requests.Homework;

public sealed record CreateHomeworkRequest(
    [Range(1, int.MaxValue)] int? BookingId,
    [Required, MaxLength(300)] string Title,
    [MaxLength(10000)] string? Instructions,
    DateTimeOffset? DueAt,
    [MaxLength(30)] int[]? LessonIds,
    [MaxLength(30)] int[]? PracticeExerciseIds,
    [Range(1, int.MaxValue)] int? CohortId = null,
    List<int>? TargetLearnerIds = null,
    // Optional online format (reuses the existing authored-definition contract: MultipleChoice / Writing / Speaking).
    // Null keeps the default "submit text or scanned file" homework.
    [MaxLength(30)] string? AssignmentType = null,
    [MaxLength(5)] string? JlptLevel = null,
    [MaxLength(20)] HomeworkQuestionRequest[]? Questions = null);

public sealed record SubmitHomeworkRequest(
    [MaxLength(20000)] string? TextContent,
    [MaxLength(2000)] string? FileUrl,
    int[]? SelectedOptions = null);

// Score is stored on 0–100 (the Web shows and validates it as 0–10). Passed is optional: class homework has no pass mark.
// ExpectedRevision guards against publishing a grade for a submission the learner edited meanwhile.
public sealed record GradeHomeworkAssignmentRequest(
    bool? Passed,
    [Required, MaxLength(4000)] string Feedback,
    [Range(0, 100)] double? Score = null,
    bool PublishAiDraft = false,
    [Range(1, int.MaxValue)] int? ExpectedRevision = null,
    IReadOnlyList<HomeworkQuestionReview>? QuestionReviews = null,
    IReadOnlyList<HomeworkCorrection>? Corrections = null);

public sealed record PublishHomeworkGradeRequest(int SubmissionId, decimal? Score, string Feedback,
    IReadOnlyList<HomeworkCorrection>? Corrections = null,
    IReadOnlyList<HomeworkQuestionReview>? QuestionReviews = null,
    [Range(1, int.MaxValue)] int? ExpectedRevision = null);

public sealed record EvaluateMentorBookingRequest(
    [property: Range(0, 100)] int Score,
    [property: Required, MaxLength(2000)] string Feedback);

public sealed record RecordMentorPracticeResultRequest([property: Range(1, int.MaxValue)] int AttemptId);

public sealed record SaveMentorReviewPlanRequest(
    [property: Required, MaxLength(6000)] string Plan, DateTimeOffset? SessionAt, bool Completed = false);

public sealed record HomeworkQuestionRequest(
    string Question,
    string[] Options,
    int? CorrectOptionIndex = null,
    string? Explanation = null);

public sealed record HomeworkContentRequest(
    string? Title,
    string? Instructions,
    DateTimeOffset? DueAt,
    int[]? LessonIds,
    int[]? PracticeExerciseIds,
    string? AssignmentType = null,
    string? JlptLevel = null,
    HomeworkQuestionRequest[]? Questions = null);

public sealed record HomeworkAiBatchDraftRequest(int[] AssignmentIds, string? MentorPrompt = null, string? JlptLevel = null, bool IncludeScore = true);
