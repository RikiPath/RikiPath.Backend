namespace RikiPath.Application.Services;

public static class ListeningAudioFilePolicy
{
    // Listening recordings can be long (for example a 50-minute JLPT audio).
    // Keep the limit high enough for the upload flow; each request still accepts one file.
    public const int MaxBytes = 500 * 1024 * 1024;

    public static bool IsSupportedExtension(string? extension) =>
        string.Equals(extension, ".mp3", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase);

    public static string GetContentType(string? extension) =>
        string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase) ? "audio/wav" : "audio/mpeg";

    public static async Task<bool> HasSupportedAudioHeaderAsync(Stream audio, string fileName, CancellationToken ct) =>
        string.Equals(Path.GetExtension(fileName), ".wav", StringComparison.OrdinalIgnoreCase)
            ? await HasWavHeaderAsync(audio, ct)
            : await HasMp3HeaderAsync(audio, ct);

    public static async Task<bool> HasWavHeaderAsync(Stream audio, CancellationToken ct)
    {
        var header = new byte[12];
        if (await audio.ReadAtLeastAsync(header, header.Length, false, ct) < header.Length)
            return false;
        return header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F' &&
               header[8] == 'W' && header[9] == 'A' && header[10] == 'V' && header[11] == 'E';
    }

    public static async Task<bool> HasMp3HeaderAsync(Stream audio, CancellationToken ct)
    {
        var header = new byte[4];
        if (await audio.ReadAtLeastAsync(header, header.Length, false, ct) < header.Length)
            return false;
        var hasId3 = header[0] == 'I' && header[1] == 'D' && header[2] == '3' && header[3] is >= 2 and <= 4;
        var hasFrame = header[0] == 0xff && (header[1] & 0xe6) == 0xe2 &&
            (header[1] & 0x18) != 0x08 && (header[2] & 0xf0) != 0xf0 && (header[2] & 0x0c) != 0x0c;
        return hasId3 || hasFrame;
    }
}
