namespace RikiPath.Application.Responses.StudyCourses;

public sealed record LevelPreparationZipStatusResponse(string Level, bool HasZip);

public sealed record LevelPreparationZipDownloadResponse(
    string Level, string FileName, string DownloadUrl, DateTime ExpiresAtUtc);
