using RikiPath.Application.Responses;
using RikiPath.Application.Responses.StudyCourses;

namespace RikiPath.Application.IServices;

public interface ICohortPreparationZipService
{
    Task<ApiResponse<IReadOnlyList<LevelPreparationZipStatusResponse>>> ListLevelsAsync(
        CancellationToken ct = default);
    Task<ApiResponse<LevelPreparationZipStatusResponse>> UploadLevelAsync(string level, Stream content,
        CancellationToken ct = default);
    Task<ApiResponse<LevelPreparationZipDownloadResponse>> GetLevelAsync(string level,
        CancellationToken ct = default);
    Task<ApiResponse<CohortPreparationZipResponse>> UploadAsync(int cohortId, Stream content,
        CancellationToken ct = default);
    Task<ApiResponse<CohortPreparationZipResponse>> UploadValidatedForNewCohortAsync(int cohortId, Stream content,
        CancellationToken ct = default);
    Task<ApiResponse<CohortPreparationZipResponse>> GetAsync(int cohortId, CancellationToken ct = default);
    Task<ApiResponse<(Stream Content, string ContentType, string FileName)>> OpenDownloadAsync(int cohortId,
        CancellationToken ct = default);
}
