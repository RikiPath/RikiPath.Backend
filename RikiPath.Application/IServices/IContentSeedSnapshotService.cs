namespace RikiPath.Application.IServices;

public sealed record ContentSeedSnapshotSummary(
    int TotalTables,
    int TotalRows,
    int TotalMediaUrlRows,
    IReadOnlyDictionary<string, int> TableRowCounts,
    string ConfiguredFilePath,
    bool StartupSnapshotFound);

public sealed record ContentSeedSnapshotExportResult(
    byte[] ZipBytes,
    string FileName,
    int TotalTables,
    int TotalRows,
    IReadOnlyDictionary<string, int> TableRowCounts);

public sealed record ContentSeedSnapshotApplyResult(
    bool FileFound,
    bool SchemaReady,
    bool SkippedBecauseNotEmpty,
    string? ResolvedFilePath,
    int TablesProcessed,
    int RowsInserted,
    int RowsSkipped,
    int SelfReferencesRestored);

public interface IContentSeedSnapshotService
{
    Task<ContentSeedSnapshotSummary> GetSummaryAsync(CancellationToken ct = default);
    Task<ContentSeedSnapshotExportResult> ExportZipAsync(CancellationToken ct = default);
    Task<ContentSeedSnapshotApplyResult> ApplySnapshotFileAsync(string? filePathOverride = null, CancellationToken ct = default);
}
