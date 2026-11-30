using System.IO.Compression;

namespace RikiPath.Application.Services;

/// <summary>
/// Private homework document formats beyond images/PDF. Only Word DOCX (OOXML) is accepted: it is a ZIP package
/// that must contain <c>word/document.xml</c> and no VBA project. Legacy binary DOC (OLE, macro-capable) is rejected.
/// </summary>
public static class HomeworkDocumentFormat
{
    public const string DocxMediaType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    private const int MaxDocxEntries = 2000;

    public static string? Extension(string? mediaType) => mediaType == DocxMediaType ? ".docx" : null;

    public static bool HasZipSignature(ReadOnlySpan<byte> header)
        => header.Length >= 4 && header[0] == 0x50 && header[1] == 0x4B && header[2] == 0x03 && header[3] == 0x04;

    /// <summary>Structural check of a DOCX package (no macros, bounded entry count). Never executes content.</summary>
    public static bool IsSafeDocx(Stream content)
    {
        try
        {
            using var zip = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Count is 0 or > MaxDocxEntries) return false;
            var hasDocument = false;
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (name.Contains("../", StringComparison.Ordinal)) return false;
                if (name.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase)) return false;
                if (name.Equals("word/document.xml", StringComparison.OrdinalIgnoreCase)) hasDocument = true;
            }
            return hasDocument;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
}
