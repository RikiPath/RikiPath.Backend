using System.Text;
using RikiPath.Application.Helpers;

namespace RikiPath.Application.Services;

public static class CohortPreparationMaterialPolicy
{
    public const long MaxFileBytes = 100L * 1024 * 1024;
    public const long ChunkSizeBytes = 4L * 1024 * 1024;
    public const int MaxMaterialsPerCohort = 30;
    public const long MaxZipExpandedBytes = 500L * 1024 * 1024;
    public const int MaxZipEntries = 2000;

    public static readonly IReadOnlySet<string> AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".pdf", ".docx", ".doc", ".pptx", ".ppt", ".xlsx", ".xls",
        ".txt", ".csv", ".png", ".jpg", ".jpeg", ".webp", ".gif", ".mp3", ".wav", ".m4a",
    };

    public static bool TryValidateMetadata(string? fileName, long sizeBytes, out string sanitizedFileName, out string extension, out string error)
    {
        sanitizedFileName = SanitizeFileName(fileName);
        extension = Path.GetExtension(sanitizedFileName).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(sanitizedFileName))
        {
            error = "Tên tệp tài liệu không hợp lệ.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(extension) || !AllowedExtensions.Contains(extension))
        {
            error = "Định dạng tài liệu không được hỗ trợ. Chỉ chấp nhận ZIP, PDF, DOCX, PPTX, XLSX và các tệp học liệu hợp lệ.";
            return false;
        }
        if (sizeBytes <= 0)
        {
            error = "Tệp tài liệu đang rỗng. Vui lòng chọn tệp có dữ liệu.";
            return false;
        }
        if (sizeBytes > MaxFileBytes)
        {
            error = "Dung lượng mỗi tệp tối đa 100 MB.";
            return false;
        }
        error = string.Empty;
        return true;
    }

    public static bool TryValidateStream(
        Stream seekableStream,
        string? fileName,
        out string canonicalContentType,
        out string sanitizedFileName,
        out string error)
    {
        canonicalContentType = "application/octet-stream";
        if (!TryValidateMetadata(fileName, seekableStream.CanSeek ? seekableStream.Length : 0, out sanitizedFileName, out _, out error))
            return false;

        if (!AttachmentContentInspector.ValidateCohortPreparationContent(
                seekableStream, sanitizedFileName, MaxZipExpandedBytes, MaxZipEntries, out canonicalContentType, out var contentError))
        {
            error = contentError ?? "Nội dung tệp không khớp với định dạng tài liệu.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public static string SanitizeFileName(string? rawName)
    {
        var baseName = Path.GetFileName((rawName ?? string.Empty).Trim());
        if (string.IsNullOrWhiteSpace(baseName)) return string.Empty;

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(baseName.Length);
        foreach (var ch in baseName)
        {
            if (char.IsControl(ch) || Array.IndexOf(invalid, ch) >= 0) continue;
            sb.Append(ch);
        }

        var cleaned = sb.ToString().Trim();
        if (cleaned is "" or "." or "..") return string.Empty;
        if (cleaned.Length <= 200) return cleaned;

        var ext = Path.GetExtension(cleaned);
        var stem = Path.GetFileNameWithoutExtension(cleaned);
        var keep = Math.Max(1, 200 - ext.Length);
        return $"{stem[..Math.Min(stem.Length, keep)]}{ext}";
    }

    public static string ValidateSafeCohortObjectPath(string? objectPath)
    {
        var normalized = (objectPath ?? string.Empty).Trim().Replace('\\', '/').TrimStart('/');
        if (!normalized.StartsWith("cohort-preparation/", StringComparison.Ordinal))
            throw new ArgumentException("Đường dẫn lưu trữ tài liệu lớp học không hợp lệ.", nameof(objectPath));

        var segments = normalized.Split('/');
        if (segments.Length < 2 || segments.Any(s => string.IsNullOrWhiteSpace(s) || s is "." or ".." || s.IndexOfAny(['\\', '\0', '?', '#']) >= 0))
            throw new ArgumentException("Đường dẫn lưu trữ tài liệu chứa ký tự không hợp lệ.", nameof(objectPath));

        return normalized;
    }
}
