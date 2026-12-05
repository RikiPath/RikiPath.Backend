namespace RikiPath.Application.Responses.StudyCourses;

public sealed record CohortPreparationMaterialItemResponse(
    Guid FileKey,
    string FileName,
    string ContentType,
    long SizeBytes,
    int SortOrder,
    bool IsLegacy,
    string DownloadUrl,
    DateTime CreatedAtUtc);

public sealed record CohortPreparationMaterialListResponse(
    int CohortId,
    List<CohortPreparationMaterialItemResponse> Items,
    int TotalCount,
    long TotalSizeBytes);

public sealed record CohortMaterialUploadInitResponse(
    string UploadId,
    long ChunkSizeBytes,
    int TotalChunks);

public sealed record CohortMaterialUploadChunkResponse(
    string UploadId,
    int ChunkIndex,
    int UploadedChunksCount,
    int TotalChunks);

public sealed record CohortMaterialUploadSessionStatusResponse(
    string UploadId,
    string FileName,
    long SizeBytes,
    long ChunkSizeBytes,
    int TotalChunks,
    List<int> UploadedChunkIndices);

public sealed record CohortPreparationDraftResponse(
    string DraftToken,
    string FileName,
    string ContentType,
    long SizeBytes);
