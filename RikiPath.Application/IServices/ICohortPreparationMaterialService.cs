using RikiPath.Application.Responses;
using RikiPath.Application.Responses.StudyCourses;

namespace RikiPath.Application.IServices;

public sealed record CohortDraftMaterialTicket(
    int AdminUserId,
    Guid FileKey,
    string StorageReference,
    string ObjectPath,
    string FileName,
    string ContentType,
    long SizeBytes);

public interface ICohortPreparationMaterialService
{
    Task<ApiResponse<CohortMaterialUploadInitResponse>> InitDraftUploadAsync(
        string? fileName, long sizeBytes, CancellationToken ct = default);

    Task<ApiResponse<CohortMaterialUploadChunkResponse>> UploadDraftChunkAsync(
        string uploadId, int chunkIndex, Stream chunkStream, long chunkLength, CancellationToken ct = default);

    Task<ApiResponse<CohortMaterialUploadSessionStatusResponse>> GetUploadSessionStatusAsync(
        string uploadId, int? cohortId, CancellationToken ct = default);

    Task<ApiResponse<CohortPreparationDraftResponse>> CompleteDraftUploadAsync(
        string uploadId, CancellationToken ct = default);

    Task<ApiResponse<bool>> DiscardDraftAsync(string draftToken, CancellationToken ct = default);

    bool TryValidateDraftTokens(
        IReadOnlyList<string>? tokens, int adminUserId,
        out List<CohortDraftMaterialTicket> tickets, out string? errorMessage);

    Task<ApiResponse<CohortPreparationMaterialListResponse>> ListAsync(
        int cohortId, CancellationToken ct = default);

    Task<ApiResponse<CohortMaterialUploadInitResponse>> InitCohortUploadAsync(
        int cohortId, string? fileName, long sizeBytes, CancellationToken ct = default);

    Task<ApiResponse<CohortMaterialUploadChunkResponse>> UploadCohortChunkAsync(
        int cohortId, string uploadId, int chunkIndex, Stream chunkStream, long chunkLength, CancellationToken ct = default);

    Task<ApiResponse<CohortPreparationMaterialItemResponse>> CompleteCohortUploadAsync(
        int cohortId, string uploadId, Guid? replaceFileKey, bool replaceLegacy, CancellationToken ct = default);

    Task<ApiResponse<bool>> DeleteMaterialAsync(
        int cohortId, string materialKey, CancellationToken ct = default);

    Task<ApiResponse<(Stream Content, string ContentType, string FileName)>> OpenDownloadAsync(
        int cohortId, string materialKey, CancellationToken ct = default);
}
