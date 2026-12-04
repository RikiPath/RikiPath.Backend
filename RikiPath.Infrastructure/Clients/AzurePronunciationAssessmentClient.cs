using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RikiPath.Application.IClients;
using RikiPath.Domain;

namespace RikiPath.Infrastructure.Clients;

/// <summary>Azure scripted pronunciation assessment for a short Japanese PCM WAV recording.</summary>
public sealed class AzurePronunciationAssessmentClient(IHttpClientFactory clients, AppSettings appSettings)
    : IAzurePronunciationAssessmentClient
{
    private const int MaxAudioBytes = 44 + 30 * 16_000 * 2;

    public async Task<PronunciationAssessmentResult> AssessAsync(
        Stream audio, string referenceText, CancellationToken cancellationToken)
    {
        var settings = appSettings.AzureSpeechSettings;
        var region = settings?.Region?.Trim();
        var key = settings?.SubscriptionKey?.Trim();
        if (string.IsNullOrWhiteSpace(region) || string.IsNullOrWhiteSpace(key)
            || region.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c)))
            throw new InvalidOperationException("Azure Speech region/key chưa được cấu hình hợp lệ.");
        if (string.IsNullOrWhiteSpace(referenceText) || referenceText.Length > 500)
            throw new ArgumentException("Câu mẫu phải có từ 1 đến 500 ký tự.", nameof(referenceText));

        using var buffer = new MemoryStream();
        await audio.CopyToAsync(buffer, cancellationToken);
        var wav = buffer.ToArray();
        if (wav.Length is < 45 or > MaxAudioBytes ||
            !wav.AsSpan(0, 4).SequenceEqual("RIFF"u8) ||
            !wav.AsSpan(8, 4).SequenceEqual("WAVE"u8) ||
            !wav.AsSpan(12, 4).SequenceEqual("fmt "u8) ||
            BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(20, 2)) != 1 ||
            BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(22, 2)) != 1 ||
            BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(24, 4)) != 16_000 ||
            BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(34, 2)) != 16 ||
            !wav.AsSpan(36, 4).SequenceEqual("data"u8) ||
            BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(40, 4)) != wav.Length - 44)
            throw new ArgumentException("Bản ghi phải là WAV PCM mono 16 kHz, tối đa 30 giây.", nameof(audio));

        var endpoint = $"https://{region}.stt.speech.microsoft.com/speech/recognition/conversation/cognitiveservices/v1?language=ja-JP&format=detailed";
        var assessment = JsonSerializer.Serialize(new
        {
            ReferenceText = referenceText.Trim(),
            GradingSystem = "HundredMark",
            Granularity = "Word",
            Dimension = "Comprehensive",
            EnableMiscue = "True",
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Add("Ocp-Apim-Subscription-Key", key);
        request.Headers.Add("Pronunciation-Assessment", Convert.ToBase64String(Encoding.UTF8.GetBytes(assessment)));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = new ByteArrayContent(wav);
        request.Content.Headers.TryAddWithoutValidation("Content-Type", "audio/wav; codecs=audio/pcm; samplerate=16000");
        using var response = await clients.CreateClient().SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException("Azure Speech không thể chấm bản ghi.", null, response.StatusCode);

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
        var root = json.RootElement;
        if (!string.Equals(ReadString(root, "RecognitionStatus"), "Success", StringComparison.Ordinal)
            || !root.TryGetProperty("NBest", out var best) || best.ValueKind != JsonValueKind.Array
            || best.GetArrayLength() == 0)
            throw new InvalidDataException("Azure Speech không nhận dạng được câu đọc.");
        var first = best[0];
        var scores = first.TryGetProperty("PronunciationAssessment", out var nested)
            && nested.ValueKind == JsonValueKind.Object ? nested : first;
        var accuracy = ReadScore(scores, "AccuracyScore");
        var fluency = ReadScore(scores, "FluencyScore");
        var pronunciation = ReadScore(scores, "PronScore");
        if (accuracy is null || fluency is null || pronunciation is null)
            throw new InvalidDataException("Azure Speech không trả đủ điểm phát âm tiếng Nhật.");
        var words = new List<PronunciationWordResult>();
        if (first.TryGetProperty("Words", out var wordArray) && wordArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var word in wordArray.EnumerateArray().Take(100))
            {
                var wordScores = word.TryGetProperty("PronunciationAssessment", out var wordNested)
                    && wordNested.ValueKind == JsonValueKind.Object ? wordNested : word;
                words.Add(new PronunciationWordResult(
                    ReadString(word, "Word") ?? string.Empty,
                    ReadScore(wordScores, "AccuracyScore"), ReadString(wordScores, "ErrorType"),
                    ReadInt64(word, "Offset"), ReadInt64(word, "Duration")));
            }
        }
        return new PronunciationAssessmentResult(referenceText.Trim(),
            ReadString(root, "DisplayText") ?? ReadString(first, "Display") ?? string.Empty,
            accuracy.Value, fluency.Value, ReadScore(scores, "CompletenessScore"),
            pronunciation.Value, null, words);
    }

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static double? ReadScore(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var score) && score is >= 0 and <= 100 ? score : null;
    private static long? ReadInt64(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out var result) ? result : null;
}
