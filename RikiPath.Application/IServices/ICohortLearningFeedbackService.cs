using RikiPath.Application.Requests.StudyCourses;
using RikiPath.Application.Responses;

namespace RikiPath.Application.IServices;

public interface ICohortLearningFeedbackService
{
    Task<ApiResponse<object>> ListAsync(int cohortId, CancellationToken ct);
    Task<ApiResponse<object>> CreateAsync(int courseId, CreateLearningFeedbackRequest request, CancellationToken ct);
    Task<ApiResponse<object>> ReplyAsync(int id, LearningFeedbackReplyRequest request, CancellationToken ct);
    Task<PrivateVerificationReadResult?> EvidenceAsync(int id, CancellationToken ct);
}
