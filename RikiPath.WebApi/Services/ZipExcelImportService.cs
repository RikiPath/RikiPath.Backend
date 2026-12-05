using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.DataProtection;
using RikiPath.Application.Helpers;
using RikiPath.Application.Handlers;
using RikiPath.Application.IServices;
using RikiPath.Application.Services;

namespace RikiPath.WebApi.Services;

public sealed record ZipExcelMediaResult(string ArchivePath, string Url, string Kind, string? TranscriptStatus,
    string? Transcript, string? TranscriptError);

public sealed record ZipExcelSourceWorkbook(string FileName, string WorkbookBase64);

public sealed record PreparedZipExcelImport(string WorkbookFileName, string WorkbookBase64, string TranscriptToken,
    IReadOnlyList<ZipExcelMediaResult> Media, IReadOnlyList<ZipExcelSourceWorkbook> Workbooks);

public sealed record ZipExcelTranscriptRequest(string WorkbookBase64, string TranscriptToken);

public sealed record ZipExcelTranscriptResult(bool Ready, string? WorkbookBase64,
    IReadOnlyList<ZipExcelMediaResult> Media);

/// <summary>ZIP-only adapter. The existing Excel preview/confirm services are left untouched.</summary>
public sealed class ZipExcelImportService(
    IFileStorageService files,
    IContentAudioTranscriptionService transcriptions,
    IDataProtectionProvider dataProtection,
    IEnumerable<ISheetImportHandler> handlers)
{
    private const long MaxZipBytes = 250L * 1024 * 1024;
    private const long MaxUncompressedBytes = 350L * 1024 * 1024;
    private const long MaxWorkbookBytes = 20L * 1024 * 1024;
    private const int MaxEntries = 250;
    private readonly IDataProtector protector = dataProtection.CreateProtector("RikiPath.ZipExcelImport.Transcripts.v1");

    private sealed record ArchiveMedia(string Path, string Name, string Kind, string ContentType, byte[] Bytes);
    private sealed record StoredMedia(string Path, string Url, string Kind, string StoredName, string? Status,
        string? ProvidedTranscript);
    private sealed record TranscriptTicket(int UserId, DateTime ExpiresAtUtc, string WorkbookSha256,
        List<StoredMedia> Media);
    private sealed record MediaCell(IXLWorksheet Sheet, int Row, int Column, ArchiveMedia Asset);

    public async Task<PreparedZipExcelImport> PrepareAsync(Stream input, int userId, CancellationToken ct,
        double? passingScorePercent = null, double? questionPoints = null)
    {
        if (userId <= 0) throw new InvalidDataException("Không xác định được tài khoản nhập nội dung.");
        if (passingScorePercent.HasValue && (!double.IsFinite(passingScorePercent.Value) || passingScorePercent is <= 0 or > 100))
            throw new InvalidDataException("PassingScorePercent phải từ 1 đến 100.");
        if (questionPoints.HasValue && (!double.IsFinite(questionPoints.Value) || questionPoints <= 0))
            throw new InvalidDataException("Points của câu hỏi phải lớn hơn 0.");
        await using var buffer = new MemoryStream();
        await CopyLimitedAsync(input, buffer, MaxZipBytes, ct);
        buffer.Position = 0;
        if (buffer.Length < 4 || buffer.GetBuffer()[0] != 'P' || buffer.GetBuffer()[1] != 'K')
            throw new InvalidDataException("Vui lòng chọn gói ZIP hợp lệ.");

        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count > MaxEntries)
            throw new InvalidDataException($"Gói ZIP có quá nhiều tệp (tối đa {MaxEntries}).");

        var media = new List<ArchiveMedia>();
        var workbookFiles = new List<(string Path, string Name, byte[] Bytes)>();
        long total = 0;
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var path = NormalizePath(entry.FullName);
            if (!paths.Add(path)) throw new InvalidDataException($"ZIP có đường dẫn trùng: {path}.");
            total = checked(total + entry.Length);
            if (total > MaxUncompressedBytes || entry.Length > MaxZipBytes ||
                entry.CompressedLength > 0 && (double)entry.Length / entry.CompressedLength > 100)
                throw new InvalidDataException("Gói ZIP vượt giới hạn dung lượng giải nén hoặc có tỷ lệ nén bất thường.");

            var ext = Path.GetExtension(entry.Name).ToLowerInvariant();
            if (ext is not (".xlsx" or ".mp3" or ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif"))
                continue;
            if (ext == ".xlsx" && entry.Length > MaxWorkbookBytes)
                throw new InvalidDataException($"Excel {path} vượt quá 20 MB.");
            if (ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" && entry.Length > ImportImageFiles.MaxImageBytes)
                throw new InvalidDataException($"Ảnh {path} vượt quá 10 MB.");
            await using var content = new MemoryStream();
            await using (var source = entry.Open())
                await CopyLimitedAsync(source, content, ext == ".xlsx" ? MaxWorkbookBytes : MaxZipBytes, ct);
            var bytes = content.ToArray();
            if (ext == ".xlsx")
            {
                workbookFiles.Add((path, entry.Name, bytes));
                continue;
            }
            if (ext == ".mp3")
            {
                using var mp3 = new MemoryStream(bytes, writable: false);
                if (!await ListeningAudioFilePolicy.HasMp3HeaderAsync(mp3, ct))
                    throw new InvalidDataException($"MP3 trong ZIP không hợp lệ: {path}.");
                media.Add(new ArchiveMedia(path, entry.Name, "audio", "audio/mpeg", bytes));
            }
            else
            {
                var type = ImportImageFiles.DetectContentType(bytes.Take(12).ToArray(), Math.Min(12, bytes.Length), entry.Name);
                media.Add(new ArchiveMedia(path, entry.Name, "image", type, bytes));
            }
        }
        if (workbookFiles.Count == 0)
            throw new InvalidDataException("Gói ZIP cần ít nhất một file Excel .xlsx.");

        var workbooks = new List<(string Name, XLWorkbook Book)>();
        try
        {
            foreach (var file in workbookFiles)
        {
            try { workbooks.Add((file.Path, new XLWorkbook(new MemoryStream(file.Bytes, writable: false)))); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            { throw new InvalidDataException($"Excel {file.Path} trong ZIP không đọc được.", ex); }
        }
        var cells = workbooks.SelectMany(source => FindMediaCells(source.Book, media)).ToList();
        var stored = new List<StoredMedia>();
        try
        {
            foreach (var asset in media)
            {
                ct.ThrowIfCancellationRequested();
                await using var content = new MemoryStream(asset.Bytes, writable: false);
                var upload = await files.UploadAsync(content, asset.Name, asset.ContentType,
                    asset.Kind == "audio" ? "jlpt-listening" : "jlpt-images", ct);
                var needsTranscript = asset.Kind == "audio" && cells.Any(cell =>
                    cell.Asset.Path == asset.Path && NeedsTranscript(cell.Sheet.Name));
                stored.Add(new StoredMedia(asset.Path, upload.Url, asset.Kind, upload.StoredFileName,
                    asset.Kind == "audio" && !needsTranscript ? "NotRequired" : null,
                    asset.Kind == "audio" ? FindProvidedTranscript(asset, cells) : null));
            }
            var byPath = stored.ToDictionary(item => item.Path, StringComparer.OrdinalIgnoreCase);
            foreach (var cell in cells)
            {
                cell.Sheet.Cell(cell.Row, cell.Column).Value = byPath[cell.Asset.Path].Url;
            }
            foreach (var item in stored.Where(item => item.Kind == "audio").ToArray())
            {
                if (item.Status == "NotRequired") continue;
                if (!string.IsNullOrWhiteSpace(item.ProvidedTranscript))
                {
                    stored[stored.FindIndex(candidate => candidate.Path == item.Path)] = item with { Status = "Completed" };
                    continue;
                }
                var transcription = await transcriptions.QueueAsync(item.Url, userId, ct)
                    ?? throw new InvalidOperationException("Không thể xếp hàng nhận dạng MP3 trong ZIP.");
                stored[stored.FindIndex(candidate => candidate.Path == item.Path)] = item with { Status = transcription.Status };
            }
            var sourceWorkbooks = new List<ZipExcelSourceWorkbook>();
            foreach (var source in workbooks)
            {
                await using var sourceOutput = new MemoryStream();
                source.Book.SaveAs(sourceOutput);
                sourceWorkbooks.Add(new ZipExcelSourceWorkbook(source.Name,
                    Convert.ToBase64String(sourceOutput.ToArray())));
            }
            using var importWorkbook = ZipExcelWorkbookNormalizer.Combine(workbooks, handlers,
                passingScorePercent, questionPoints);
            await using var output = new MemoryStream();
            importWorkbook.SaveAs(output);
            if (output.Length > MaxWorkbookBytes * 2)
                throw new InvalidDataException("Excel tổng hợp từ ZIP vượt quá 40 MB.");
            var resultBytes = output.ToArray();
            var ticket = new TranscriptTicket(userId, DateTime.UtcNow.AddHours(2), Hash(resultBytes), stored);
            return new PreparedZipExcelImport(workbookFiles.Count == 1 ? workbookFiles[0].Name : "Noi-dung-ZIP.xlsx",
                Convert.ToBase64String(resultBytes),
                protector.Protect(JsonSerializer.Serialize(ticket)),
                stored.Select(item => new ZipExcelMediaResult(item.Path, item.Url, item.Kind,
                    item.Status, item.ProvidedTranscript, null)).ToList(), sourceWorkbooks);
        }
        catch
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            foreach (var item in stored)
            {
                try { await files.DeleteAsync(item.Kind == "audio" ? item.Url : item.StoredName,
                    item.Kind == "audio" ? "jlpt-listening" : "jlpt-images", cleanup.Token); }
                catch { /* Best effort cleanup; the original upload error remains authoritative. */ }
            }
            throw;
        }
        }
        finally
        {
            foreach (var source in workbooks) source.Book.Dispose();
        }
    }

    public async Task<ZipExcelTranscriptResult> CompleteTranscriptsAsync(
        ZipExcelTranscriptRequest request, int userId, CancellationToken ct)
    {
        TranscriptTicket ticket;
        byte[]? bytes = null;
        try
        {
            ticket = JsonSerializer.Deserialize<TranscriptTicket>(protector.Unprotect(request.TranscriptToken))
                ?? throw new InvalidDataException("Phiên ZIP không hợp lệ.");
            if (!string.IsNullOrEmpty(request.WorkbookBase64))
                bytes = Convert.FromBase64String(request.WorkbookBase64);
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException or FormatException or ArgumentException)
        {
            throw new InvalidDataException("Phiên ZIP không hợp lệ; hãy tải lại gói ZIP.");
        }
        if (ticket.UserId != userId || ticket.ExpiresAtUtc <= DateTime.UtcNow ||
            bytes is not null && (bytes.Length > MaxWorkbookBytes * 2 || Hash(bytes) != ticket.WorkbookSha256))
            throw new InvalidDataException("Phiên ZIP đã hết hạn hoặc file Excel đã thay đổi; hãy tải lại ZIP.");

        var results = new List<ZipExcelMediaResult>();
        foreach (var item in ticket.Media)
        {
            if (item.Kind != "audio")
            {
                results.Add(new ZipExcelMediaResult(item.Path, item.Url, item.Kind, null, null, null));
                continue;
            }
            if (item.Status == "NotRequired")
            {
                results.Add(new ZipExcelMediaResult(item.Path, item.Url, item.Kind,
                    "NotRequired", item.ProvidedTranscript, null));
                continue;
            }
            if (!string.IsNullOrWhiteSpace(item.ProvidedTranscript))
            {
                results.Add(new ZipExcelMediaResult(item.Path, item.Url, item.Kind,
                    "Completed", item.ProvidedTranscript, null));
                continue;
            }
            var state = await transcriptions.GetAsync(item.Url, ct);
            results.Add(new ZipExcelMediaResult(item.Path, item.Url, item.Kind,
                state?.Status ?? "Pending", state?.Transcript, state?.ErrorMessage));
        }
        if (results.Any(item => item.Kind == "audio" && item.TranscriptStatus != "NotRequired" &&
            (item.TranscriptStatus != "Completed" ||
            string.IsNullOrWhiteSpace(item.Transcript))))
            return new ZipExcelTranscriptResult(false, null, results);
        if (bytes is null)
            return new ZipExcelTranscriptResult(true, null, results);

        using var stream = new MemoryStream(bytes, writable: false);
        XLWorkbook workbook;
        try { workbook = new XLWorkbook(stream); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidDataException("Excel trong phiên ZIP không đọc được.", ex);
        }
        using (workbook)
        {
        var transcripts = results.Where(item => item.Kind == "audio" &&
            item.TranscriptStatus == "Completed" && !string.IsNullOrWhiteSpace(item.Transcript))
            .ToDictionary(item => item.Url, item => item.Transcript!, StringComparer.Ordinal);
        foreach (var sheet in workbook.Worksheets)
        {
            if (!NeedsTranscript(sheet.Name)) continue;
            var header = sheet.FirstRowUsed();
            var last = sheet.LastRowUsed();
            if (header is null || last is null) continue;
            var columns = ReadColumns(header);
            foreach (var (audioName, audioColumn) in columns.Where(column =>
                column.Key.EndsWith("audiourl", StringComparison.Ordinal)).ToArray())
            {
                var prefix = audioName[..^"audiourl".Length];
                var transcriptName = prefix + "transcript";
                var transcriptColumn = prefix.Length == 0 && columns.TryGetValue("audiotext", out var audioText) ? audioText
                    : columns.TryGetValue(prefix + "audiotranscript", out var audioTranscript) ? audioTranscript
                    : columns.TryGetValue(transcriptName, out var existing) ? existing
                    : (header.LastCellUsed()?.Address.ColumnNumber ?? 0) + 1;
                if (!columns.ContainsKey(prefix + "audiotext") &&
                    !columns.ContainsKey(prefix + "audiotranscript") && !columns.ContainsKey(transcriptName))
                {
                    header.Cell(transcriptColumn).Value = prefix.Length == 0 ? "Transcript" : audioName[..^"AudioUrl".Length] + "Transcript";
                    columns[transcriptName] = transcriptColumn;
                }
                for (var row = header.RowNumber() + 1; row <= last.RowNumber(); row++)
                {
                    var audioUrl = sheet.Cell(row, audioColumn).GetString().Trim();
                    if (transcripts.TryGetValue(audioUrl, out var transcript) &&
                        string.IsNullOrWhiteSpace(sheet.Cell(row, transcriptColumn).GetString()))
                        sheet.Cell(row, transcriptColumn).Value = transcript;
                }
            }
        }
        await using var output = new MemoryStream();
        workbook.SaveAs(output);
        return new ZipExcelTranscriptResult(true, Convert.ToBase64String(output.ToArray()), results);
        }
    }

    private static List<MediaCell> FindMediaCells(XLWorkbook workbook, List<ArchiveMedia> media)
    {
        var cells = new List<MediaCell>();
        var targets = new Dictionary<(IXLWorksheet Sheet, int Row, int Column), ArchiveMedia>();
        foreach (var sheet in workbook.Worksheets)
        {
            var header = sheet.FirstRowUsed();
            var last = sheet.LastRowUsed();
            if (header is null || last is null) continue;
            var columns = ReadColumns(header);
            foreach (var (name, column) in columns.ToArray())
            {
                var canonical = CanonicalMediaHeader(name);
                if (canonical is null) continue;
                var kind = canonical.Contains("audio", StringComparison.Ordinal) ? "audio" : "image";
                var targetColumn = columns.TryGetValue(canonical, out var existing) ? existing : 0;
                for (var row = header.RowNumber() + 1; row <= last.RowNumber(); row++)
                {
                    var source = sheet.Cell(row, column).GetString().Trim().Trim('"');
                    if (source.Length == 0 || AllowedMediaUrlPolicy.IsApprovedMediaUrl(source)) continue;
                    if (targetColumn != 0 && targetColumn != column &&
                        AllowedMediaUrlPolicy.IsApprovedMediaUrl(sheet.Cell(row, targetColumn).GetString())) continue;
                    var asset = MatchAsset(source, kind, media);
                    if (asset is null)
                        throw new InvalidDataException($"Không tìm thấy {source} của sheet {sheet.Name}, dòng {row} trong ZIP.");
                    if (targetColumn == 0)
                    {
                        targetColumn = (header.LastCellUsed()?.Address.ColumnNumber ?? 0) + 1;
                        header.Cell(targetColumn).Value = canonical;
                        columns[canonical] = targetColumn;
                    }
                    var key = (sheet, row, targetColumn);
                    if (targets.TryGetValue(key, out var previous))
                    {
                        if (previous.Path != asset.Path)
                            throw new InvalidDataException($"Sheet {sheet.Name}, dòng {row} có hai tệp khác nhau cho cùng cột {canonical}.");
                        continue;
                    }
                    targets.Add(key, asset);
                    cells.Add(new MediaCell(sheet, row, targetColumn, asset));
                }
            }
        }
        return cells;
    }

    private static string? FindProvidedTranscript(ArchiveMedia asset, IReadOnlyList<MediaCell> cells)
    {
        string? first = null;
        var found = false;
        foreach (var cell in cells.Where(cell => cell.Asset.Path == asset.Path))
        {
            found = true;
            var header = cell.Sheet.FirstRowUsed()!;
            var columns = ReadColumns(header);
            var audioName = ExcelSheetReader.Normalize(header.Cell(cell.Column).GetString());
            var prefix = audioName.EndsWith("audiourl", StringComparison.Ordinal)
                ? audioName[..^"audiourl".Length] : string.Empty;
            var transcriptColumn = prefix.Length == 0 && columns.TryGetValue("audiotext", out var audioText) ? audioText
                : columns.TryGetValue(prefix + "audiotranscript", out var audioTranscript) ? audioTranscript
                : columns.TryGetValue(prefix + "transcript", out var transcript) ? transcript
                : 0;
            if (transcriptColumn == 0) return null;
            var provided = cell.Sheet.Cell(cell.Row, transcriptColumn).GetString().Trim();
            if (provided.Length == 0) return null;
            first ??= provided;
        }
        return found ? first : null;
    }

    private static bool NeedsTranscript(string sheetName)
    {
        var name = ExcelSheetReader.Normalize(sheetName);
        return name is "mocktest" or "mocktestsection" or "mockpassage" or "mockquestion"
            or "placementtest" or "placementsection" or "placementpassage" or "placementquestion"
            or "practiceexercise" or "practicepassage" or "practicequestion";
    }

    private static Dictionary<string, int> ReadColumns(IXLRow header)
    {
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in header.CellsUsed())
        {
            var name = ExcelSheetReader.Normalize(cell.GetString());
            if (name.Length == 0) continue;
            if (!columns.TryAdd(name, cell.Address.ColumnNumber))
                throw new InvalidDataException($"Sheet {header.Worksheet.Name} có cột trùng tên: {cell.GetString()}.");
        }
        return columns;
    }

    private static string? CanonicalMediaHeader(string name)
    {
        if (name == "questionimageurl") return "imageurl";
        if (name.EndsWith("audiourl", StringComparison.Ordinal) ||
            name.EndsWith("imageurl", StringComparison.Ordinal)) return name;
        foreach (var suffix in new[] { "filename", "file", "path" })
        {
            if (name.EndsWith("audio" + suffix, StringComparison.Ordinal))
                return name[..^suffix.Length] + "url";
            if (name.EndsWith("image" + suffix, StringComparison.Ordinal))
                return name == "questionimage" + suffix ? "imageurl" : name[..^suffix.Length] + "url";
        }
        return null;
    }

    private static ArchiveMedia? MatchAsset(string source, string kind, List<ArchiveMedia> media)
    {
        var path = NormalizePath(source);
        var exact = media.FirstOrDefault(asset => asset.Kind == kind &&
            asset.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        var matching = media.Where(asset => asset.Kind == kind &&
            asset.Path.EndsWith("/" + path, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matching.Count == 0)
            matching = media.Where(asset => asset.Kind == kind &&
                asset.Name.Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)).ToList();
        if (matching.Count > 1)
            throw new InvalidDataException($"Có nhiều tệp tên {source}; hãy ghi đường dẫn thư mục tương đối trong Excel.");
        return matching.SingleOrDefault();
    }

    private static string NormalizePath(string value)
    {
        var path = value.Replace('\\', '/').Trim().Trim('"');
        while (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
        if (path.Length == 0 || path.StartsWith('/') || path.Contains(':') || path.Contains('\0') ||
            path.Split('/').Any(segment => segment is "" or "." or ".."))
            throw new InvalidDataException("Đường dẫn media trong ZIP không an toàn.");
        return path;
    }

    private static async Task CopyLimitedAsync(Stream source, Stream target, long limit, CancellationToken ct)
    {
        var buffer = new byte[81920];
        int count;
        while ((count = await source.ReadAsync(buffer, ct)) > 0)
        {
            if (target.Length + count > limit) throw new InvalidDataException("Gói ZIP hoặc tệp bên trong vượt giới hạn dung lượng.");
            await target.WriteAsync(buffer.AsMemory(0, count), ct);
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
