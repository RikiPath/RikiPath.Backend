namespace RikiPath.Application.Responses.StudyCourses;

public sealed record LevelPreparationZipStatusResponse(
    string Level, bool HasZip, string SkillFocus = "JLPT");

public sealed record LevelPreparationZipDownloadResponse(
    string Level, string FileName, string DownloadUrl, DateTime ExpiresAtUtc, string SkillFocus = "JLPT");

public sealed record PreparationMaterialPackResponse(
    int Id,
    string Title,
    string? Description,
    string Level,
    string SkillFocus,
    string FileName,
    long SizeBytes,
    bool IsDefaultForTrack);

public sealed record PreparationMaterialPackDownloadResponse(
    int Id,
    string Title,
    string FileName,
    string DownloadUrl,
    DateTime ExpiresAtUtc);
