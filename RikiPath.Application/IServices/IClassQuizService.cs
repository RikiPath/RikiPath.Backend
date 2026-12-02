using RikiPath.Application.Responses;
using RikiPath.Application.Responses.ClassQuizzes;

namespace RikiPath.Application.IServices;

/// <summary>In-class skill quizzes (Stage 5): Mentor builds and publishes, Learner takes them on the assessment engine.</summary>
public interface IClassQuizService
{
    Task<ApiResponse<QuizBankDto>> GetBankAsync(int cohortId, CancellationToken cancellationToken = default);
    Task<ApiResponse<MentorQuizDetailDto>> CreateAsync(int cohortId, CreateClassQuizRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<List<MentorQuizListItemDto>>> GetMentorQuizzesAsync(int? cohortId, CancellationToken cancellationToken = default);
    Task<ApiResponse<MentorQuizDetailDto>> GetMentorQuizDetailAsync(int quizId, CancellationToken cancellationToken = default);
    Task<ApiResponse<QuizResultDto>> GetMentorLearnerResultAsync(int assignmentId, CancellationToken cancellationToken = default);
    Task<ApiResponse<List<LearnerQuizCardDto>>> GetLearnerQuizzesAsync(int? cohortId, CancellationToken cancellationToken = default);
    Task<ApiResponse<QuizResultDto>> GetLearnerResultAsync(int assignmentId, CancellationToken cancellationToken = default);
}
