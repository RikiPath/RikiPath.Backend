using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using RikiPath.Application.IServices;
using RikiPath.Domain.Entities;
using RikiPath.Infrastructure.Options;

namespace RikiPath.Infrastructure.Services;

/// <summary>
/// Xuất toàn bộ học liệu, đề thi và cấu hình danh mục (kèm nguyên vẹn AudioUrl / ImageUrl từ AWS S3 &amp; Supabase)
/// ra gói ZIP chứa JSON theo từng bảng, và tự động nạp lại (idempotent + reset PostgreSQL sequence) khi server khởi động.
/// </summary>
public sealed class ContentSeedSnapshotService(
    AppDbContext db,
    IOptions<ContentSeedSnapshotOptions> options,
    IHostEnvironment hostEnvironment,
    ILogger<ContentSeedSnapshotService> logger) : IContentSeedSnapshotService
{
    private const int SnapshotFormatVersion = 1;

    private static readonly JsonSerializerOptions SnapshotJsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = null,
    };

    private sealed record TableSpec(
        Type EntityType,
        string? SelfFkColumn = null,
        string[]? NullifyColumns = null);

    // Thứ tự chặt chẽ theo quan hệ Foreign Key (cha -> con).
    private static readonly TableSpec[] OrderedTableSpecs =
    [
        new(typeof(CertificateType)),
        new(typeof(CertificateLevel)),
        new(typeof(LanguageSkill)),
        new(typeof(CertificateSection)),
        new(typeof(JlptExamSchedule)),
        new(typeof(PlacementAssessmentConfig)),
        new(typeof(PlacementAssessmentSkillConfig)),
        new(typeof(Topic)),
        new(typeof(KanaCharacter)),
        new(typeof(Kanji)),
        new(typeof(Vocabulary)),
        new(typeof(GrammarPattern)),
        new(typeof(ContentLevelMapping)),
        new(typeof(Lesson), SelfFkColumn: "PrerequisiteLessonId"),
        new(typeof(LessonKanji)),
        new(typeof(LessonVocabulary)),
        new(typeof(LessonGrammar)),
        new(typeof(PracticeExercise)),
        new(typeof(MockTest), SelfFkColumn: "ParentExamId"),
        new(typeof(MockTestSection)),
        new(typeof(ContentPassage), SelfFkColumn: "ParentPassageId"),
        new(typeof(PracticeQuestion)),
        new(typeof(PracticeQuestionOption)),
        new(typeof(MockQuestion), SelfFkColumn: "ParentQuestionId"),
        new(typeof(MockQuestionOption)),
        new(typeof(SrsCardTemplate), NullifyColumns: ["SubmittedByUserId", "ReviewedByAdminId"]),
        new(typeof(ContentAudioTranscription), NullifyColumns: ["CreatedByUserId"]),
    ];

    private sealed record ResolvedColumn(
        string ColumnName,
        Type ClrType,
        string StoreType,
        bool IsNullable,
        bool IsPrimaryKey);

    private sealed record ResolvedTable(
        TableSpec Spec,
        string Schema,
        string TableName,
        IReadOnlyList<ResolvedColumn> Columns,
        IReadOnlyList<ResolvedColumn> PrimaryKeyColumns);

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Table and column identifiers come strictly from compiled EF Core IEntityType metadata and are validated/quoted; no user input enters SQL text.")]
    public async Task<ContentSeedSnapshotSummary> GetSummaryAsync(CancellationToken ct = default)
    {
        var tables = ResolveTables();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var totalRows = 0;
        var totalMediaUrlRows = 0;

        var conn = (NpgsqlConnection)db.Database.GetDbConnection();
        var openedHere = conn.State != ConnectionState.Open;
        if (openedHere) await conn.OpenAsync(ct);

        try
        {
            foreach (var table in tables)
            {
                var tableSql = QuoteTable(table.Schema, table.TableName);
                await using (var countCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM {tableSql};", conn))
                {
                    var count = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                    counts[table.TableName] = count;
                    totalRows += count;
                }

                var mediaCols = table.Columns
                    .Where(c => c.ColumnName.Contains("AudioUrl", StringComparison.OrdinalIgnoreCase)
                             || c.ColumnName.Contains("ImageUrl", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (mediaCols.Count > 0 && counts[table.TableName] > 0)
                {
                    var predicate = string.Join(" OR ", mediaCols.Select(c => $"NULLIF(BTRIM({QuoteIdent(c.ColumnName)}), '') IS NOT NULL"));
                    await using var mediaCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM {tableSql} WHERE {predicate};", conn);
                    totalMediaUrlRows += Convert.ToInt32(await mediaCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                }
            }
        }
        finally
        {
            if (openedHere) await conn.CloseAsync();
        }

        var resolvedPath = ResolveSnapshotFilePath(null);
        return new ContentSeedSnapshotSummary(
            tables.Count,
            totalRows,
            totalMediaUrlRows,
            counts,
            options.Value.FilePath,
            resolvedPath is not null);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Table and column identifiers come strictly from compiled EF Core IEntityType metadata and are validated/quoted; no user input enters SQL text.")]
    public async Task<ContentSeedSnapshotExportResult> ExportZipAsync(CancellationToken ct = default)
    {
        var tables = ResolveTables();
        var rowCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var totalRows = 0;

        var conn = (NpgsqlConnection)db.Database.GetDbConnection();
        var openedHere = conn.State != ConnectionState.Open;
        if (openedHere) await conn.OpenAsync(ct);

        using var memory = new MemoryStream();
        try
        {
            using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var table in tables)
                {
                    var nullify = new HashSet<string>(table.Spec.NullifyColumns ?? [], StringComparer.OrdinalIgnoreCase);
                    var selectCols = string.Join(", ", table.Columns.Select(c => QuoteIdent(c.ColumnName)));
                    var orderByCols = table.PrimaryKeyColumns.Count > 0
                        ? " ORDER BY " + string.Join(", ", table.PrimaryKeyColumns.Select(c => $"{QuoteIdent(c.ColumnName)} ASC"))
                        : string.Empty;
                    var sql = $"SELECT {selectCols} FROM {QuoteTable(table.Schema, table.TableName)}{orderByCols};";

                    var rows = new List<Dictionary<string, object?>>();
                    await using (var cmd = new NpgsqlCommand(sql, conn))
                    await using (var reader = await cmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var row = new Dictionary<string, object?>(table.Columns.Count, StringComparer.Ordinal);
                            for (var i = 0; i < table.Columns.Count; i++)
                            {
                                var col = table.Columns[i];
                                if (nullify.Contains(col.ColumnName) || reader.IsDBNull(i))
                                {
                                    row[col.ColumnName] = null;
                                    continue;
                                }

                                var raw = reader.GetValue(i);
                                row[col.ColumnName] = NormalizeExportValue(raw, col);
                            }

                            rows.Add(row);
                        }
                    }

                    rowCounts[table.TableName] = rows.Count;
                    totalRows += rows.Count;

                    var entry = archive.CreateEntry($"tables/{table.TableName}.json", CompressionLevel.Optimal);
                    await using var entryStream = entry.Open();
                    await JsonSerializer.SerializeAsync(entryStream, rows, SnapshotJsonOptions, ct);
                }

                var manifest = new
                {
                    formatVersion = SnapshotFormatVersion,
                    exportedAtUtc = DateTime.UtcNow,
                    tableOrder = tables.Select(t => t.TableName).ToArray(),
                    totalTables = tables.Count,
                    totalRows,
                    rowCounts,
                };
                var manifestEntry = archive.CreateEntry("manifest.json", CompressionLevel.Optimal);
                await using (var manifestStream = manifestEntry.Open())
                {
                    await JsonSerializer.SerializeAsync(manifestStream, manifest, new JsonSerializerOptions { WriteIndented = true }, ct);
                }
            }
        }
        finally
        {
            if (openedHere) await conn.CloseAsync();
        }

        var fileName = "content-seed-snapshot.zip";
        return new ContentSeedSnapshotExportResult(memory.ToArray(), fileName, tables.Count, totalRows, rowCounts);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Table and column identifiers come strictly from compiled EF Core IEntityType metadata and are validated/quoted; all row values are passed via NpgsqlParameter.")]
    public async Task<ContentSeedSnapshotApplyResult> ApplySnapshotFileAsync(string? filePathOverride = null, CancellationToken ct = default)
    {
        var resolvedPath = ResolveSnapshotFilePath(filePathOverride);
        if (resolvedPath is null)
        {
            logger.LogInformation(
                "Content seed snapshot file not found (configured: {ConfiguredPath}); skipping snapshot seed.",
                filePathOverride ?? options.Value.FilePath);
            return new ContentSeedSnapshotApplyResult(false, true, false, null, 0, 0, 0, 0);
        }

        var tables = ResolveTables();
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            var conn = (NpgsqlConnection)db.Database.GetDbConnection();
            var openedHere = conn.State != ConnectionState.Open;
            if (openedHere) await conn.OpenAsync(ct);

            try
            {
                // Bảo vệ: chỉ seed khi bảng học liệu đã được migration tạo sẵn.
                await using (var checkCmd = new NpgsqlCommand("SELECT to_regclass('public.\"Lessons\"') IS NOT NULL AND to_regclass('public.\"MockQuestionOptions\"') IS NOT NULL;", conn))
                {
                    var ready = Convert.ToBoolean(await checkCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                    if (!ready)
                    {
                        logger.LogWarning("Database schema is not ready for content seed snapshot ({Path}); run migrations first.", resolvedPath);
                        return new ContentSeedSnapshotApplyResult(true, false, false, resolvedPath, 0, 0, 0, 0);
                    }
                }

                // Đảm bảo chỉ chạy đúng 1 lần trên DB mới migrate: chỉ kiểm tra các bảng học liệu chính
                // không có HasData mặc định (tránh bị HasData seed sẵn 10 Kanji làm hiểu nhầm là DB đã có học liệu).
                if (options.Value.OnlyWhenEmpty)
                {
                    const string hasContentSql = """
                        SELECT EXISTS(SELECT 1 FROM "Lessons")
                            OR EXISTS(SELECT 1 FROM "MockTests")
                            OR EXISTS(SELECT 1 FROM "PracticeExercises")
                            OR EXISTS(SELECT 1 FROM "ContentPassages");
                        """;
                    await using var hasContentCmd = new NpgsqlCommand(hasContentSql, conn);
                    var hasContent = Convert.ToBoolean(await hasContentCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                    if (hasContent)
                    {
                        logger.LogInformation(
                            "Database already contains learning content; skipping one-time content seed snapshot ({Path}).",
                            resolvedPath);
                        return new ContentSeedSnapshotApplyResult(true, true, true, resolvedPath, 0, 0, 0, 0);
                    }
                }

                await using var fileStream = File.OpenRead(resolvedPath);
                using var archive = new ZipArchive(fileStream, ZipArchiveMode.Read, leaveOpen: false);

                await using var tx = await conn.BeginTransactionAsync(ct);

                var tablesProcessed = 0;
                var totalInserted = 0;
                var totalSkipped = 0;
                var totalSelfRefsRestored = 0;

                foreach (var table in tables)
                {
                    var entry = archive.GetEntry($"tables/{table.TableName}.json");
                    if (entry is null) continue;

                    List<Dictionary<string, JsonElement>>? rows;
                    await using (var entryStream = entry.Open())
                    {
                        rows = await JsonSerializer.DeserializeAsync<List<Dictionary<string, JsonElement>>>(entryStream, SnapshotJsonOptions, ct);
                    }

                    if (rows is not { Count: > 0 })
                    {
                        tablesProcessed++;
                        continue;
                    }

                    var nullify = new HashSet<string>(table.Spec.NullifyColumns ?? [], StringComparer.OrdinalIgnoreCase);
                    var colMap = table.Columns.ToDictionary(c => c.ColumnName, StringComparer.OrdinalIgnoreCase);

                    // Chỉ chèn các cột vừa có trong file snapshot vừa tồn tại trong schema hiện tại.
                    var presentColumnNames = rows[0].Keys
                        .Where(colMap.ContainsKey)
                        .ToList();
                    if (presentColumnNames.Count == 0) continue;

                    var activeColumns = presentColumnNames.Select(name => colMap[name]).ToList();
                    var selfFkCol = table.Spec.SelfFkColumn is not null
                        ? activeColumns.FirstOrDefault(c => string.Equals(c.ColumnName, table.Spec.SelfFkColumn, StringComparison.OrdinalIgnoreCase))
                        : null;
                    var singlePk = table.PrimaryKeyColumns.Count == 1 ? table.PrimaryKeyColumns[0] : null;

                    var colListSql = string.Join(", ", activeColumns.Select(c => QuoteIdent(c.ColumnName)));
                    var paramListSql = string.Join(", ", activeColumns.Select((_, idx) => $"@p{idx}"));
                    var insertSql = $"INSERT INTO {QuoteTable(table.Schema, table.TableName)} ({colListSql}) VALUES ({paramListSql}) ON CONFLICT DO NOTHING;";

                    var deferredSelfRefs = new List<(object PkValue, object FkValue)>();

                    await using (var insertCmd = new NpgsqlCommand(insertSql, conn, tx))
                    {
                        for (var i = 0; i < activeColumns.Count; i++)
                        {
                            insertCmd.Parameters.Add(CreateEmptyParameter($"@p{i}", activeColumns[i]));
                        }

                        foreach (var row in rows)
                        {
                            object? deferredPk = null;
                            object? deferredFk = null;

                            for (var i = 0; i < activeColumns.Count; i++)
                            {
                                var col = activeColumns[i];
                                if (nullify.Contains(col.ColumnName) || !row.TryGetValue(col.ColumnName, out var jsonVal) || jsonVal.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                                {
                                    insertCmd.Parameters[i].Value = DBNull.Value;
                                    continue;
                                }

                                var converted = ConvertJsonElement(jsonVal, col);
                                // Snapshot chỉ chứa bảng nội dung, không chứa ContentApprovalRequests;
                                // đặt IsManagedWorkflow = false để các đề đã xuất không bị lọc nhầm là "chưa duyệt".
                                if (string.Equals(table.TableName, "MockTests", StringComparison.OrdinalIgnoreCase) &&
                                    string.Equals(col.ColumnName, "IsManagedWorkflow", StringComparison.OrdinalIgnoreCase))
                                {
                                    converted = false;
                                }
                                if (selfFkCol is not null && singlePk is not null && string.Equals(col.ColumnName, selfFkCol.ColumnName, StringComparison.OrdinalIgnoreCase))
                                {
                                    deferredFk = converted;
                                    insertCmd.Parameters[i].Value = DBNull.Value;
                                    continue;
                                }

                                if (singlePk is not null && string.Equals(col.ColumnName, singlePk.ColumnName, StringComparison.OrdinalIgnoreCase))
                                {
                                    deferredPk = converted;
                                }

                                insertCmd.Parameters[i].Value = converted ?? DBNull.Value;
                            }

                            var affected = await insertCmd.ExecuteNonQueryAsync(ct);
                            if (affected > 0)
                            {
                                totalInserted += affected;
                                if (deferredPk is not null && deferredFk is not null)
                                    deferredSelfRefs.Add((deferredPk, deferredFk));
                            }
                            else
                            {
                                totalSkipped++;
                            }
                        }
                    }

                    // Pass 2: Khôi phục khóa ngoại tự tham chiếu (VD: PrerequisiteLessonId, ParentPassageId, ParentExamId, ParentQuestionId).
                    if (selfFkCol is not null && singlePk is not null && deferredSelfRefs.Count > 0)
                    {
                        var updateSql = $"UPDATE {QuoteTable(table.Schema, table.TableName)} SET {QuoteIdent(selfFkCol.ColumnName)} = @fk WHERE {QuoteIdent(singlePk.ColumnName)} = @pk AND {QuoteIdent(selfFkCol.ColumnName)} IS NULL;";
                        await using var updateCmd = new NpgsqlCommand(updateSql, conn, tx);
                        var fkParam = CreateEmptyParameter("@fk", selfFkCol);
                        var pkParam = CreateEmptyParameter("@pk", singlePk);
                        updateCmd.Parameters.Add(fkParam);
                        updateCmd.Parameters.Add(pkParam);

                        foreach (var (pkValue, fkValue) in deferredSelfRefs)
                        {
                            fkParam.Value = fkValue;
                            pkParam.Value = pkValue;
                            totalSelfRefsRestored += await updateCmd.ExecuteNonQueryAsync(ct);
                        }
                    }

                    // Pass 3: Đồng bộ lại PostgreSQL sequence sau khi chèn giữ nguyên Id để bản ghi mới không trùng khóa.
                    if (singlePk is not null && IsIntegralType(singlePk.ClrType))
                    {
                        var qualifiedName = $"{QuoteIdent(table.Schema)}.{QuoteIdent(table.TableName)}";
                        var seqSql = $"""
                            DO $$
                            DECLARE seq_name text;
                            BEGIN
                                seq_name := pg_get_serial_sequence('{EscapeSqlLiteral(qualifiedName)}', '{EscapeSqlLiteral(singlePk.ColumnName)}');
                                IF seq_name IS NOT NULL THEN
                                    PERFORM setval(
                                        seq_name,
                                        COALESCE((SELECT MAX({QuoteIdent(singlePk.ColumnName)}) FROM {qualifiedName}), 1),
                                        EXISTS(SELECT 1 FROM {qualifiedName})
                                    );
                                END IF;
                            END $$;
                            """;
                        await using var seqCmd = new NpgsqlCommand(seqSql, conn, tx);
                        await seqCmd.ExecuteNonQueryAsync(ct);
                    }

                    tablesProcessed++;
                }

                await tx.CommitAsync(ct);

                logger.LogInformation(
                    "Content seed snapshot applied from {Path}: {Tables} tables processed, {Inserted} rows inserted, {Skipped} already present, {SelfRefs} self-references restored.",
                    resolvedPath, tablesProcessed, totalInserted, totalSkipped, totalSelfRefsRestored);

                return new ContentSeedSnapshotApplyResult(true, true, false, resolvedPath, tablesProcessed, totalInserted, totalSkipped, totalSelfRefsRestored);
            }
            finally
            {
                if (openedHere) await conn.CloseAsync();
            }
        });
    }

    private string? ResolveSnapshotFilePath(string? filePathOverride)
    {
        var configured = string.IsNullOrWhiteSpace(filePathOverride) ? options.Value.FilePath : filePathOverride.Trim();
        if (string.IsNullOrWhiteSpace(configured)) return null;

        if (Path.IsPathRooted(configured))
            return File.Exists(configured) ? configured : null;

        var candidates = new[]
        {
            Path.Combine(hostEnvironment.ContentRootPath, configured),
            Path.Combine(AppContext.BaseDirectory, configured),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private List<ResolvedTable> ResolveTables()
    {
        var resolved = new List<ResolvedTable>(OrderedTableSpecs.Length);
        foreach (var spec in OrderedTableSpecs)
        {
            var entityType = db.Model.FindEntityType(spec.EntityType);
            if (entityType is null) continue;

            var tableName = entityType.GetTableName();
            if (string.IsNullOrWhiteSpace(tableName)) continue;

            var schema = entityType.GetSchema() ?? "public";
            var storeObject = StoreObjectIdentifier.Table(tableName, entityType.GetSchema());
            var pkSet = new HashSet<string>(
                (entityType.FindPrimaryKey()?.Properties ?? [])
                    .Select(p => p.GetColumnName(storeObject))
                    .Where(name => !string.IsNullOrWhiteSpace(name))!,
                StringComparer.OrdinalIgnoreCase);

            var columns = new List<ResolvedColumn>();
            foreach (var prop in entityType.GetProperties())
            {
                var colName = prop.GetColumnName(storeObject);
                if (string.IsNullOrWhiteSpace(colName)) continue;
                if (string.Equals(colName, "xmin", StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrWhiteSpace(prop.GetComputedColumnSql())) continue;

                var storeType = prop.GetColumnType(storeObject) ?? string.Empty;
                columns.Add(new ResolvedColumn(
                    colName,
                    Nullable.GetUnderlyingType(prop.ClrType) ?? prop.ClrType,
                    storeType,
                    prop.IsNullable,
                    pkSet.Contains(colName)));
            }

            var pkCols = columns.Where(c => c.IsPrimaryKey).ToList();
            resolved.Add(new ResolvedTable(spec, schema, tableName, columns, pkCols));
        }

        return resolved;
    }

    private static object? NormalizeExportValue(object raw, ResolvedColumn col) => raw switch
    {
        DateTime dt => col.StoreType.Contains("with time zone", StringComparison.OrdinalIgnoreCase)
            ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
            : dt,
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly t => t.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        _ => raw,
    };

    private static NpgsqlParameter CreateEmptyParameter(string name, ResolvedColumn col)
    {
        var p = new NpgsqlParameter { ParameterName = name, Value = DBNull.Value };
        if (col.StoreType.Contains("jsonb", StringComparison.OrdinalIgnoreCase))
            p.NpgsqlDbType = NpgsqlDbType.Jsonb;
        else if (col.StoreType.Contains("json", StringComparison.OrdinalIgnoreCase))
            p.NpgsqlDbType = NpgsqlDbType.Json;
        else if (col.StoreType.Contains("timestamp with time zone", StringComparison.OrdinalIgnoreCase))
            p.NpgsqlDbType = NpgsqlDbType.TimestampTz;
        else if (col.StoreType.Contains("timestamp without time zone", StringComparison.OrdinalIgnoreCase))
            p.NpgsqlDbType = NpgsqlDbType.Timestamp;
        else if (col.StoreType.Equals("date", StringComparison.OrdinalIgnoreCase))
            p.NpgsqlDbType = NpgsqlDbType.Date;
        else if (col.StoreType.Contains("uuid", StringComparison.OrdinalIgnoreCase))
            p.NpgsqlDbType = NpgsqlDbType.Uuid;
        else if (col.StoreType.Contains("bytea", StringComparison.OrdinalIgnoreCase))
            p.NpgsqlDbType = NpgsqlDbType.Bytea;
        return p;
    }

    private static object? ConvertJsonElement(JsonElement el, ResolvedColumn col)
    {
        if (el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;

        if (col.StoreType.Contains("json", StringComparison.OrdinalIgnoreCase))
            return el.ValueKind == JsonValueKind.String ? el.GetString() : el.GetRawText();

        if (col.StoreType.Contains("timestamp", StringComparison.OrdinalIgnoreCase) || col.ClrType == typeof(DateTime))
        {
            var text = el.GetString();
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
            {
                return col.StoreType.Contains("with time zone", StringComparison.OrdinalIgnoreCase)
                    ? dto.UtcDateTime
                    : DateTime.SpecifyKind(dto.UtcDateTime, DateTimeKind.Unspecified);
            }
            var parsed = DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            return col.StoreType.Contains("with time zone", StringComparison.OrdinalIgnoreCase)
                ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
                : DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified);
        }

        if (col.ClrType == typeof(DateTimeOffset))
        {
            var text = el.GetString();
            return string.IsNullOrWhiteSpace(text)
                ? null
                : DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        }

        if (col.StoreType.Equals("date", StringComparison.OrdinalIgnoreCase) || col.ClrType == typeof(DateOnly))
        {
            var text = el.GetString();
            return string.IsNullOrWhiteSpace(text) ? null : DateOnly.Parse(text, CultureInfo.InvariantCulture);
        }

        if (col.ClrType == typeof(TimeOnly))
        {
            var text = el.GetString();
            return string.IsNullOrWhiteSpace(text) ? null : TimeOnly.Parse(text, CultureInfo.InvariantCulture);
        }

        if (col.ClrType == typeof(Guid) || col.StoreType.Contains("uuid", StringComparison.OrdinalIgnoreCase))
        {
            var text = el.GetString();
            return string.IsNullOrWhiteSpace(text) ? null : Guid.Parse(text);
        }

        if (col.ClrType == typeof(byte[]) || col.StoreType.Contains("bytea", StringComparison.OrdinalIgnoreCase))
        {
            return el.ValueKind == JsonValueKind.String ? el.GetBytesFromBase64() : null;
        }

        if (col.ClrType == typeof(bool) || col.StoreType.Contains("bool", StringComparison.OrdinalIgnoreCase))
        {
            return el.ValueKind == JsonValueKind.True || (el.ValueKind == JsonValueKind.String && bool.Parse(el.GetString()!));
        }

        if (col.ClrType.IsEnum)
        {
            if (col.StoreType.Contains("int", StringComparison.OrdinalIgnoreCase))
            {
                return el.ValueKind == JsonValueKind.Number
                    ? el.GetInt32()
                    : Convert.ToInt32(Enum.Parse(col.ClrType, el.GetString()!, ignoreCase: true), CultureInfo.InvariantCulture);
            }
            return el.ValueKind == JsonValueKind.String
                ? el.GetString()
                : Enum.GetName(col.ClrType, el.GetInt32());
        }

        if (col.ClrType == typeof(int) || col.StoreType.Equals("integer", StringComparison.OrdinalIgnoreCase))
            return el.ValueKind == JsonValueKind.Number ? el.GetInt32() : int.Parse(el.GetString()!, CultureInfo.InvariantCulture);

        if (col.ClrType == typeof(long) || col.StoreType.Equals("bigint", StringComparison.OrdinalIgnoreCase))
            return el.ValueKind == JsonValueKind.Number ? el.GetInt64() : long.Parse(el.GetString()!, CultureInfo.InvariantCulture);

        if (col.ClrType == typeof(short) || col.StoreType.Equals("smallint", StringComparison.OrdinalIgnoreCase))
            return el.ValueKind == JsonValueKind.Number ? el.GetInt16() : short.Parse(el.GetString()!, CultureInfo.InvariantCulture);

        if (col.ClrType == typeof(double) || col.StoreType.Contains("double", StringComparison.OrdinalIgnoreCase))
            return el.ValueKind == JsonValueKind.Number ? el.GetDouble() : double.Parse(el.GetString()!, CultureInfo.InvariantCulture);

        if (col.ClrType == typeof(float) || col.StoreType.Equals("real", StringComparison.OrdinalIgnoreCase))
            return el.ValueKind == JsonValueKind.Number ? el.GetSingle() : float.Parse(el.GetString()!, CultureInfo.InvariantCulture);

        if (col.ClrType == typeof(decimal) || col.StoreType.Contains("numeric", StringComparison.OrdinalIgnoreCase))
            return el.ValueKind == JsonValueKind.Number ? el.GetDecimal() : decimal.Parse(el.GetString()!, CultureInfo.InvariantCulture);

        return el.ValueKind == JsonValueKind.String ? el.GetString() : el.GetRawText();
    }

    private static readonly Regex SafeSqlIdentifier = new("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

    private static bool IsIntegralType(Type clrType)
        => clrType == typeof(int) || clrType == typeof(long) || clrType == typeof(short);

    private static string QuoteIdent(string ident)
    {
        if (!SafeSqlIdentifier.IsMatch(ident))
            throw new InvalidOperationException($"Unsupported SQL identifier from EF metadata: '{ident}'.");
        return $"\"{ident}\"";
    }

    private static string QuoteTable(string schema, string table) => $"{QuoteIdent(schema)}.{QuoteIdent(table)}";

    private static string EscapeSqlLiteral(string value) => value.Replace("'", "''");
}
