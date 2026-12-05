using System.Text.RegularExpressions;
using RikiPath.Application.IServices;
using RikiPath.Application.Services;

namespace RikiPath.WebApi.Services;

/// <summary>Kho media cô lập chỉ dành cho Development/QA để không chạm Shared Supabase hoặc S3 dùng chung.</summary>
public sealed class LocalDevMediaStorageService : IFileStorageService
{
    private const long MaxFileBytes = 50 * 1024 * 1024;
    private static readonly Regex SafeFolderRegex = new(@"^[a-z0-9_-]{1,40}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SafeStoredFileRegex = new(
        @"^[a-f0-9]{32}\.(?:jpg|jpeg|png|webp|gif|pdf|doc|docx|xls|xlsx|csv|txt|mp3|wav|m4a|ogg|webm)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private readonly string _root;

    public LocalDevMediaStorageService(IConfiguration configuration, IWebHostEnvironment environment)
    {
        if (!environment.IsDevelopment() && !environment.IsEnvironment("MentorQA"))
            throw new InvalidOperationException("LocalDevMediaStorageService chỉ được bật trong Development hoặc MentorQA.");

        var configured = configuration["LocalDevMediaStorage:RootPath"];
        _root = !string.IsNullOrWhiteSpace(configured) && Path.IsPathFullyQualified(configured)
            ? Path.GetFullPath(configured)
            : Path.Combine(Path.GetTempPath(), "rikipath-dev-media");

        var contentRoot = Path.GetFullPath(environment.ContentRootPath);
        if (IsWithin(_root, contentRoot))
            throw new InvalidOperationException("Kho media Dev phải nằm ngoài thư mục source.");
    }

    public async Task<UploadedFileResult> UploadAsync(
        Stream fileStream,
        string fileName,
        string contentType,
        string folder,
        CancellationToken cancellationToken)
    {
        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        if (string.IsNullOrEmpty(ext))
            throw new ArgumentException("Tệp phải có phần mở rộng hợp lệ.", nameof(fileName));

        var normalizedFolder = NormalizeFolder(folder);
        var targetDir = Path.Combine(_root, "public", normalizedFolder);
        Directory.CreateDirectory(targetDir);

        var storedFileName = $"{Guid.NewGuid():N}{ext}";
        var fullPath = Path.Combine(targetDir, storedFileName);

        await using var buffer = new MemoryStream();
        await fileStream.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length <= 0)
            throw new ArgumentException("Tệp tải lên rỗng.", nameof(fileStream));
        if (buffer.Length > MaxFileBytes)
            throw new ArgumentException("Tệp vượt quá giới hạn 50 MB.", nameof(fileStream));

        buffer.Position = 0;
        await using (var fs = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await buffer.CopyToAsync(fs, cancellationToken);
            await fs.FlushAsync(cancellationToken);
        }

        var url = $"/api/FileStorage/local/{normalizedFolder}/{storedFileName}";
        var resolvedMime = string.IsNullOrWhiteSpace(contentType) || string.Equals(contentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase)
            ? ResolveContentType(ext)
            : contentType;
        return new UploadedFileResult(
            url,
            storedFileName,
            buffer.Length,
            Path.GetFileName(fileName ?? string.Empty),
            resolvedMime);
    }

    public Task DeleteAsync(string storedFileName, string folder, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var normalizedFolder = NormalizeFolder(folder);
        var cleanFile = Path.GetFileName(storedFileName);
        if (!SafeStoredFileRegex.IsMatch(cleanFile))
            return Task.CompletedTask;

        var fullPath = Path.Combine(_root, "public", normalizedFolder, cleanFile);
        if (File.Exists(fullPath))
            File.Delete(fullPath);

        return Task.CompletedTask;
    }

    public Task<string> CreateSignedReadUrlAsync(string storedUrl, CancellationToken cancellationToken)
        => Task.FromResult(storedUrl);

    public async Task<UploadedFileResult> UploadPrivateVerificationAsync(
        Stream fileStream, string contentType, int ownerId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ownerId);
        var extension = contentType switch
        {
            "application/pdf" => ".pdf",
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            _ => HomeworkAudioFormat.Extension(contentType)
                ?? HomeworkDocumentFormat.Extension(contentType)
                ?? throw new ArgumentException("Loại tệp không được hỗ trợ.", nameof(contentType))
        };

        var dir = Path.Combine(_root, "private-verification", ownerId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dir);
        var fileName = $"{Guid.NewGuid():N}{extension}";
        var fullPath = Path.Combine(dir, fileName);

        long total = 0;
        await using (var fs = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await fileStream.CopyToAsync(fs, cancellationToken);
            total = fs.Length;
            await fs.FlushAsync(cancellationToken);
        }

        return new UploadedFileResult($"localdev://private-verification/{ownerId}/{fileName}", fileName, total);
    }

    public Task VerifyPrivateVerificationAsync(string storedUrl, CancellationToken cancellationToken)
    {
        var path = ResolvePrivatePath(storedUrl);
        if (!File.Exists(path))
            throw new FileNotFoundException("Không tìm thấy tài liệu.", storedUrl);
        return Task.CompletedTask;
    }

    public Task DeletePrivateVerificationAsync(string storedUrl, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = ResolvePrivatePath(storedUrl);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    public Task<PrivateVerificationReadResult> OpenPrivateVerificationAsync(string storedUrl, CancellationToken cancellationToken)
    {
        var path = ResolvePrivatePath(storedUrl);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var contentType = ResolveContentType(ext);
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult(new PrivateVerificationReadResult(stream, contentType));
    }

    public async Task<string> UploadCohortPreparationZipAsync(int cohortId, Stream contentStream,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cohortId);
        var path = CohortPreparationFilePath(cohortId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await contentStream.CopyToAsync(fs, cancellationToken);
            await fs.FlushAsync(cancellationToken);
        }
        return $"localdev://cohort-preparation/{cohortId}/materials.zip";
    }

    public Task<CohortPreparationZipStoredInfo?> GetCohortPreparationZipInfoAsync(int cohortId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cohortId);
        var path = CohortPreparationFilePath(cohortId);
        if (!File.Exists(path))
            return Task.FromResult<CohortPreparationZipStoredInfo?>(null);
        var info = new FileInfo(path);
        return Task.FromResult<CohortPreparationZipStoredInfo?>(
            new CohortPreparationZipStoredInfo(CohortPreparationDownloadPath(cohortId), info.Length));
    }

    public Task<string> SignCohortPreparationZipAsync(int cohortId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cohortId);
        return Task.FromResult(CohortPreparationDownloadPath(cohortId));
    }

    public Task<PrivateVerificationReadResult?> OpenCohortPreparationZipAsync(int cohortId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cohortId);
        var path = CohortPreparationFilePath(cohortId);
        if (!File.Exists(path))
            return Task.FromResult<PrivateVerificationReadResult?>(null);
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult<PrivateVerificationReadResult?>(new PrivateVerificationReadResult(stream, "application/zip"));
    }

    private string CohortPreparationFilePath(int cohortId)
        => Path.Combine(_root, "cohort-preparation", cohortId.ToString(System.Globalization.CultureInfo.InvariantCulture), "materials.zip");

    private static string CohortPreparationDownloadPath(int cohortId)
        => $"/api/study-courses/cohorts/{cohortId}/preparation-zip/download";

    public async Task<string> UploadPrivateObjectAsync(string objectPath, Stream contentStream, string contentType,
        CancellationToken cancellationToken)
    {
        var path = ResolveCohortObjectPath(objectPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await contentStream.CopyToAsync(fs, cancellationToken);
            await fs.FlushAsync(cancellationToken);
        }
        var safeObject = RikiPath.Application.Services.CohortPreparationMaterialPolicy.ValidateSafeCohortObjectPath(objectPath);
        return $"localdev://{safeObject}";
    }

    public Task<string> SignPrivateObjectAsync(string objectPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var safeObject = RikiPath.Application.Services.CohortPreparationMaterialPolicy.ValidateSafeCohortObjectPath(objectPath);
        return Task.FromResult($"/api/study-courses/cohorts/preparation-materials/object?path={Uri.EscapeDataString(safeObject)}");
    }

    public Task<long?> GetPrivateObjectSizeAsync(string objectPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = ResolveCohortObjectPath(objectPath);
        if (!File.Exists(path)) return Task.FromResult<long?>(null);
        return Task.FromResult<long?>(new FileInfo(path).Length);
    }

    public Task<PrivateVerificationReadResult?> OpenPrivateObjectAsync(string objectPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = ResolveCohortObjectPath(objectPath);
        if (!File.Exists(path)) return Task.FromResult<PrivateVerificationReadResult?>(null);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var contentType = RikiPath.Application.Helpers.AttachmentContentInspector.ResolveCanonicalContentType(ext);
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult<PrivateVerificationReadResult?>(new PrivateVerificationReadResult(stream, contentType));
    }

    public Task DeletePrivateObjectAsync(string objectPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = ResolveCohortObjectPath(objectPath);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    private string ResolveCohortObjectPath(string objectPath)
    {
        var safe = RikiPath.Application.Services.CohortPreparationMaterialPolicy.ValidateSafeCohortObjectPath(objectPath);
        var fullRoot = Path.GetFullPath(_root);
        var fullTarget = Path.GetFullPath(Path.Combine(fullRoot, safe.Replace('/', Path.DirectorySeparatorChar)));
        if (!fullTarget.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Đường dẫn tệp vượt ra ngoài thư mục lưu trữ.");
        return fullTarget;
    }

    public bool TryOpenPublicMedia(string? folder, string fileName, out Stream? stream, out string contentType)
    {
        stream = null;
        contentType = "application/octet-stream";
        if (string.IsNullOrWhiteSpace(fileName) || !SafeStoredFileRegex.IsMatch(fileName))
            return false;

        var normalizedFolder = string.IsNullOrWhiteSpace(folder) ? "general" : folder.Trim().ToLowerInvariant();
        if (!SafeFolderRegex.IsMatch(normalizedFolder))
            return false;

        var fullPath = Path.GetFullPath(Path.Combine(_root, "public", normalizedFolder, fileName));
        if (!IsWithin(fullPath, Path.Combine(_root, "public")) || !File.Exists(fullPath))
            return false;

        contentType = ResolveContentType(Path.GetExtension(fullPath).ToLowerInvariant());
        stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return true;
    }

    private string ResolvePrivatePath(string storedUrl)
    {
        if (!Uri.TryCreate(storedUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != "localdev" || uri.Host != "private-verification")
            throw new ArgumentException("Tham chiếu không hợp lệ.", nameof(storedUrl));
        var parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !int.TryParse(parts[0], out _) || !SafeStoredFileRegex.IsMatch(parts[1]))
            throw new ArgumentException("Đường dẫn không hợp lệ.", nameof(storedUrl));
        return Path.Combine(_root, "private-verification", parts[0], parts[1]);
    }

    private static string NormalizeFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return "general";
        var cleaned = folder.Trim().ToLowerInvariant().Replace('/', '-');
        return SafeFolderRegex.IsMatch(cleaned) ? cleaned : "general";
    }

    private static string ResolveContentType(string ext) => ext switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".pdf" => "application/pdf",
        ".doc" => "application/msword",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xls" => "application/vnd.ms-excel",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".csv" => "text/csv; charset=utf-8",
        ".txt" => "text/plain; charset=utf-8",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".m4a" => "audio/mp4",
        ".ogg" => "audio/ogg",
        ".webm" => "audio/webm",
        _ => "application/octet-stream"
    };

    private static bool IsWithin(string candidate, string directory) =>
        candidate.Equals(directory, StringComparison.OrdinalIgnoreCase) ||
        candidate.StartsWith(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
