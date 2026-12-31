using RikiPath.Application.Responses;
using RikiPath.Application.Responses.StudyCourses;

namespace RikiPath.Application.IServices;

public sealed record PreparationPackAddedFile(string FileName, Stream Content);

public interface ICohortPreparationZipService
{
    Task<ApiResponse<IReadOnlyList<LevelPreparationZipStatusResponse>>> ListLevelsAsync(
        string? skillFocus = null, CancellationToken ct = default);
    Task<ApiResponse<LevelPreparationZipStatusResponse>> UploadLevelAsync(string level, Stream content,
        string? skillFocus = null, CancellationToken ct = default);
    Task<ApiResponse<LevelPreparationZipDownloadResponse>> GetLevelAsync(string level,
        string? skillFocus = null, CancellationToken ct = default);
    Task<ApiResponse<IReadOnlyList<PreparationMaterialPackResponse>>> ListPacksAsync(
        string? level = null, string? skillFocus = null, string? search = null, CancellationToken ct = default);
    Task<ApiResponse<PreparationMaterialPackEntriesResponse>> ListPackEntriesAsync(
        int packId, CancellationToken ct = default);
    Task<ApiResponse<PreparationMaterialPackResponse>> CreatePackAsync(
        string title, string? description, string? level, string? skillFocus, bool isDefaultForTrack,
        string fileName, Stream content, CancellationToken ct = default);
    Task<ApiResponse<PreparationMaterialPackResponse>> UpdatePackAsync(
        int packId, string title, string? description, string? level, string? skillFocus, bool isDefaultForTrack,
        string? fileName, Stream? content,
        IReadOnlyCollection<string>? removeEntryPaths = null,
        IReadOnlyList<PreparationPackAddedFile>? addFiles = null,
        CancellationToken ct = default);
    Task<ApiResponse<PreparationMaterialPackDownloadResponse>> DownloadPackAsync(
        int packId, CancellationToken ct = default);
    Task<ApiResponse<object>> DeletePackAsync(
        int packId, CancellationToken ct = default);
    Task<ApiResponse<CohortPreparationZipResponse>> UploadAsync(int cohortId, Stream content,
        CancellationToken ct = default);
    Task<ApiResponse<CohortPreparationZipResponse>> UploadValidatedForNewCohortAsync(int cohortId, Stream content,
        CancellationToken ct = default);
    Task<ApiResponse<CohortPreparationZipResponse>> GetAsync(int cohortId, CancellationToken ct = default);
    Task<ApiResponse<(Stream Content, string ContentType, string FileName)>> OpenDownloadAsync(int cohortId,
        CancellationToken ct = default);
}
