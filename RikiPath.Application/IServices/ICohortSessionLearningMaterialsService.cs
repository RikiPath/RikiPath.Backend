using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MentorMeetings;

namespace RikiPath.Application.IServices;

public interface ICohortSessionLearningMaterialsService
{
    Task<ApiResponse<CohortSessionLearningMaterialsResponse>> GetAsync(
        int cohortId, int sessionId, CancellationToken ct = default);
    Task<ApiResponse<CohortSessionLearningMaterialsResponse>> PrepareAsync(
        int cohortId, int sessionId, IReadOnlyList<int> lessonIds, CancellationToken ct = default);
    Task<bool> HasPreparedAsync(int cohortId, int sessionId, CancellationToken ct = default);
}
