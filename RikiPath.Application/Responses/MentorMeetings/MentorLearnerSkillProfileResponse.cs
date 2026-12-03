namespace RikiPath.Application.Responses.MentorMeetings;

public sealed record LearnerSkillMetricResponse(
    string Skill,
    double? AverageScorePercent,
    int SampleCount,
    DateTime? LatestAssessedAtUtc,
    string? DataSource,
    string? SkillLabel = null);

public sealed record LearnerCohortHomeworkStatsResponse(
    int AssignedCount,
    int SubmittedCount,
    int OnTimeCount,
    int PassedCount,
    double? OnTimePercent,
    DateTime? LatestActivityAtUtc);

public sealed record LearnerCompetencyCohortContextResponse(
    int CohortId,
    string CohortName,
    string? TargetLevelCode,
    string CohortStatus,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    DateTime FirstSessionStartUtc,
    DateTime BaselineCutoffUtc,
    int EnrollmentId,
    string EnrollmentStatus,
    DateTime EnrolledAtUtc,
    string? LearnerAvatarUrl);

public sealed record BaselineSkillItemResponse(
    string SkillCode,
    string SkillLabel,
    double? ScorePercent,
    int CorrectCount,
    int TotalCount,
    string Priority,
    string Status,
    string? EstimatedLevelCode,
    string? Comment,
    string? Recommendation = null);

public sealed record BaselinePlacementSummaryResponse(
    int AttemptId,
    string? TargetLevelCode,
    string? AssessedJlptLevel,
    string? RecommendedTargetLevel,
    double OverallScorePercent,
    int CorrectCount,
    int TotalQuestions,
    DateTime AssessedAtUtc,
    string CompatibilityStatus,
    string? CompatibilityNote,
    List<BaselineSkillItemResponse> Skills,
    List<string> Strengths,
    List<string> FocusAreas,
    string AssessedLevelStatus = "Assessed",
    string? TestedLevelScope = null,
    int AssessedSkillCount = 0,
    int TotalSkillCount = 0,
    int ExcludedInvalidQuestionCount = 0);

public sealed record CompetencyTrendPointResponse(
    DateTime DateUtc,
    string Label,
    string SourceType,
    string ScaleKey,
    string? SkillCode,
    string? SkillLabel,
    double ScorePercent,
    int? CorrectCount = null,
    int? TotalCount = null);

public sealed record SkillComparisonGapResponse(
    string SkillCode,
    string SkillLabel,
    double? BaselineScorePercent,
    double? CurrentScorePercent,
    string Reason);

public sealed record PreCoursePracticeSkillResponse(
    string SkillCode,
    string SkillLabel,
    double AverageScorePercent,
    int SampleCount,
    DateTime LatestAtUtc,
    string DataSource);

public sealed record InClassSkillItemResponse(
    string SkillCode,
    string SkillLabel,
    double AverageScorePercent,
    int SampleCount,
    DateTime LatestAtUtc,
    List<string> DataSources);

public sealed record InClassAssessmentEventResponse(
    int Id,
    string Title,
    string Kind,
    DateTime? DueAtUtc,
    DateTime? SubmittedAtUtc,
    DateTime? GradedAtUtc,
    double? ScorePercent,
    bool? Passed,
    List<string> Skills,
    string? MentorFeedback,
    string Status = "NotSubmitted",
    double? Score10 = null);

public sealed record InClassCompetencyResponse(
    bool HasClassStarted,
    bool HasData,
    LearnerCohortHomeworkStatsResponse HomeworkStats,
    List<InClassSkillItemResponse> Skills,
    List<InClassAssessmentEventResponse> Assessments,
    int AttendancePresentCount,
    int AttendanceMarkedCount,
    double? AttendanceRatePercent,
    int CompletedSessionsCount = 0,
    int TotalScheduledSessionsCount = 0,
    int GradedHomeworkCount = 0,
    double? AverageGradedHomeworkScorePercent = null,
    int ScoredAssessmentCount = 0,
    List<string>? Strengths = null,
    List<string>? FocusAreas = null,
    List<CompetencyTrendPointResponse>? TrendPoints = null,
    double? AverageHomeworkScore10 = null,
    List<HomeworkScorePointResponse>? HomeworkScoreTimeline = null,
    InClassQuizSummaryResponse? Quizzes = null);

public sealed record QuizSkillPointResponse(string SkillCode, int CorrectCount, int TotalCount, double ScorePercent);

/// <summary>One completed in-class quiz (0–100%), with results only for the skills it actually tested.</summary>
public sealed record InClassQuizResultResponse(
    int QuizId,
    int AssignmentId,
    string Title,
    DateTime CompletedAtUtc,
    double ScorePercent,
    int CorrectCount,
    int TotalCount,
    string StructureKey,
    List<QuizSkillPointResponse> Skills);

/// <summary>First vs latest result of one skill across comparable quizzes (same level and structure).</summary>
public sealed record QuizSkillChangeResponse(
    string SkillCode,
    double FirstScorePercent,
    double LatestScorePercent,
    double? DeltaPercent,
    int FirstQuizId,
    int LatestQuizId);

/// <summary>Quiz statistics kept apart from homework (0–10) and from the end-of-course assessment.</summary>
public sealed record InClassQuizSummaryResponse(
    int AssignedCount,
    int CompletedCount,
    double? AverageScorePercent,
    List<InClassQuizResultResponse> Results,
    List<QuizSkillChangeResponse> SkillChanges,
    bool IsComparable,
    string? ComparableStructureKey);

public sealed record SkillComparisonItemResponse(
    string SkillCode,
    string SkillLabel,
    double BaselineScorePercent,
    double CurrentScorePercent,
    double DeltaPercent,
    string Status,
    int BaselineCorrectCount = 0,
    int BaselineTotalCount = 0,
    int CurrentCorrectCount = 0,
    int CurrentTotalCount = 0);

public sealed record CompetencyComparisonResponse(
    bool IsComparable,
    string? ReasonIfNotComparable,
    string? TargetLevelCode,
    string? AssessmentScale,
    DateTime? BaselineAssessedAtUtc,
    DateTime? CurrentAssessedAtUtc,
    double? BaselineOverallPercent,
    double? CurrentOverallPercent,
    double? OverallDeltaPercent,
    List<SkillComparisonItemResponse> SkillComparisons,
    List<string> ImprovedSkills,
    List<string> FocusSkills,
    List<CompetencyTrendPointResponse>? TrendPoints = null,
    List<SkillComparisonGapResponse>? UnmatchedSkills = null,
    string? MostImprovedSkill = null,
    double? MostImprovedDeltaPercent = null,
    string? PriorityFocusSkill = null,
    List<string>? CurrentStrengths = null,
    List<string>? NextRecommendations = null,
    string? ReasonCode = null,
    string? ComparedLevelScope = null,
    int? BaselineCorrectCount = null,
    int? BaselineTotalCount = null,
    int? CurrentCorrectCount = null,
    int? CurrentTotalCount = null,
    List<string>? DeclinedSkills = null,
    List<string>? UnchangedSkills = null,
    string? LowestCurrentSkill = null,
    double? LowestCurrentScorePercent = null);

public sealed record ParallelSelfStudySkillResponse(
    string SkillCode,
    string SkillLabel,
    double AverageScorePercent,
    int SampleCount,
    DateTime LatestAtUtc,
    string DataSource);

public sealed record MentorLearnerSkillProfileResponse(
    int LearnerId,
    string LearnerName,
    int? CohortId,
    string ScopeType,
    int? EnrollmentId,
    string? AssessedJlptLevel,
    List<LearnerSkillMetricResponse> Skills,
    LearnerCohortHomeworkStatsResponse HomeworkStats,
    LearnerCompetencyCohortContextResponse? CohortContext = null,
    BaselinePlacementSummaryResponse? BaselinePlacement = null,
    List<PreCoursePracticeSkillResponse>? PreCoursePracticeSkills = null,
    InClassCompetencyResponse? InClassCompetency = null,
    CompetencyComparisonResponse? Comparison = null,
    List<ParallelSelfStudySkillResponse>? ParallelSelfStudySkills = null,
    string? TargetJlptLevel = null,
    DateTime? TargetExamDate = null,
    CourseFinalAssessmentSummaryResponse? FinalAssessment = null,
    PostCourseSupportResponse? PostCourseSupport = null,
    string ViewerRole = "Mentor");

/// <summary>Published homework score on the 0–10 display scale, in grading order (never includes unpublished drafts).</summary>
public sealed record HomeworkScorePointResponse(
    int AssignmentId,
    string Title,
    double Score10,
    DateTime GradedAtUtc);

public sealed record FinalSkillResultResponse(
    string SkillCode,
    string SkillLabel,
    double ScorePercent,
    int CorrectCount,
    int TotalCount);

/// <summary>End-of-course assessment state and official result for one class enrollment (same source for Mentor and Learner).</summary>
public sealed record CourseFinalAssessmentSummaryResponse(
    string Availability,
    string? LevelCode,
    int AttemptLimit,
    int AttemptsUsed,
    int? ActiveAttemptId,
    int? PendingSubmissionAttemptId,
    int? AttemptId,
    DateTime? CompletedAtUtc,
    double? OverallScorePercent,
    int? CorrectCount,
    int? TotalQuestions,
    bool? Passed,
    double PassThresholdPercent,
    List<FinalSkillResultResponse> Skills);

/// <summary>Data for the post-course reinforcement policy: raw homework ratio vs class threshold and official final result.</summary>
public sealed record PostCourseSupportResponse(
    int AssignedHomeworkCount,
    int SubmittedHomeworkCount,
    int NotSubmittedHomeworkCount,
    double? SubmittedHomeworkPercent,
    decimal HomeworkThresholdPercent,
    string HomeworkThresholdComparison,
    bool MeetsHomeworkThreshold,
    bool FinalAssessmentCompleted,
    bool? FinalAssessmentPassed,
    bool NeedsReinforcementPlan);
