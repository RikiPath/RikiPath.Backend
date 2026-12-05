namespace RikiPath.Application.Responses.StudyCourses;

public sealed record CohortPreparationZipResponse(
    int CohortId,
    string FileName,
    string DownloadUrl,
    DateTime ExpiresAtUtc,
    string? StorageUrl = null,
    long? SizeBytes = null);
