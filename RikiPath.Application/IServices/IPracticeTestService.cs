using RikiPath.Application.Requests.MockTests;
using RikiPath.Application.Requests.PlacementTests;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MockTests;
using RikiPath.Application.Responses.PlacementTests;

namespace RikiPath.Application.IServices
{
    public interface IPracticeTestService
    {
        Task<ApiResponse<PlacementTestStatusResponse>> GetStatusAsync(CancellationToken cancellationToken = default);

        Task<ApiResponse<PlacementTestStatusResponse>> GetStatusAsync(
            int? assessmentLevelId,
            string? assessmentMode,
            CancellationToken cancellationToken = default);

        Task<ApiResponse<PlacementTestStatusResponse>> SkipPlacementAsync(CancellationToken cancellationToken = default);

        Task<ApiResponse<PlacementAttemptSnapshotResponse?>> GetActiveAttemptAsync(CancellationToken cancellationToken = default);

        Task<ApiResponse<PlacementAnswersSavedResponse>> SavePlacementAnswersAsync(
            int attemptId, SubmitPlacementTestRequest request, CancellationToken cancellationToken = default);

        Task<ApiResponse<PlacementAttemptSnapshotResponse>> StartPlacementTestAsync(
            StartPlacementTestRequest? request, CancellationToken cancellationToken = default);

        Task<ApiResponse<PlacementTestResultResponse>> SubmitPlacementTestAsync(
            int attemptId, SubmitPlacementTestRequest request, CancellationToken cancellationToken = default);

        Task<ApiResponse<PlacementTestResultResponse>> GetPlacementTestResultAsync(
            int attemptId, CancellationToken cancellationToken = default);

        /// <summary>Starts or resumes the learner's attempt for one assigned in-class quiz.</summary>
        Task<ApiResponse<PlacementAttemptSnapshotResponse>> StartClassQuizAsync(int assignmentId, CancellationToken cancellationToken = default);

        /// <summary>Server-side completion of quiz attempts whose time is over, from answers saved before the deadline.</summary>
        Task FinalizeExpiredClassQuizAttemptsAsync(IReadOnlyCollection<int> attemptIds, CancellationToken cancellationToken = default);

        /// <summary>End-of-course assessment state for one of the learner's class enrollments.</summary>
        Task<ApiResponse<CourseFinalAssessmentStatusResponse>> GetCourseFinalAssessmentAsync(int enrollmentId, CancellationToken cancellationToken = default);

        /// <summary>Starts (or resumes) the end-of-course assessment; answers/submit/result reuse the Placement attempt endpoints.</summary>
        Task<ApiResponse<PlacementAttemptSnapshotResponse>> StartCourseFinalAssessmentAsync(int enrollmentId, CancellationToken cancellationToken = default);

        Task<ApiResponse<StartAttemptResponse>> StartAttemptAsync(int practiceTestId, CancellationToken cancellationToken = default);

        Task<ApiResponse<AttemptResultResponse>> SubmitAttemptAsync(int attemptId, SubmitAttemptRequest request, CancellationToken cancellationToken = default);

        Task<ApiResponse<AttemptResultResponse>> GetAttemptResultAsync(int attemptId, CancellationToken cancellationToken = default);

        Task<ApiResponse<List<TestSummaryResponse>>> GetTestsByLevelAsync(int jlptLevelId, CancellationToken cancellationToken = default);

        Task<ApiResponse<MockTestDetailResponse>> GetPlacementTestDetailAsync(int certificateLevelId, CancellationToken cancellationToken = default);

        Task<ApiResponse<DetailedAttemptResultResponse>> GetDetailedResultAsync(int attemptId, CancellationToken cancellationToken = default);

        Task<ApiResponse<List<QuestionReviewCard>>> GetWrongQuestionsReviewSessionAsync(int? practiceTestId = null, CancellationToken cancellationToken = default);


    }
}
