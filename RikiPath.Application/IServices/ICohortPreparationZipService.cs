using RikiPath.Application.Responses;
using RikiPath.Application.Responses.StudyCourses;

namespace RikiPath.Application.IServices;

public interface ICohortPreparationZipService
{
    Task<ApiResponse<CohortPreparationZipResponse>> UploadAsync(int cohortId, Stream content,
        CancellationToken ct = default);
    Task<ApiResponse<CohortPreparationZipResponse>> GetAsync(int cohortId, CancellationToken ct = default);
}
