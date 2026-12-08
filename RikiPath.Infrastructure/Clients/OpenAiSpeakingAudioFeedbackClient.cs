using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using RikiPath.Application.Exceptions;
using RikiPath.Application.IClients;
using RikiPath.Application.IServices;

namespace RikiPath.Infrastructure.Clients;

/// <summary>Qualitative pronunciation guidance from the actual recording, without scores.</summary>
public sealed class OpenAiSpeakingAudioFeedbackClient(OpenAiClient client, IAiUsageQuotaService quota)
    : ISpeakingAudioFeedbackClient
{
    private const string Instructions = """
        Bạn là giáo viên phát âm tiếng Nhật. Hãy NGHE bản thu âm thực tế của học viên và đối chiếu với bản chép lời. Nếu có câu mẫu, chỉ dùng để hiểu ngữ cảnh.
        Chỉ nhận xét những gì thật sự nghe được trong bản thu âm. Viết tiếng Việt, ngắn gọn và cụ thể. Không tự suy đoán lỗi nếu âm thanh không rõ.
        pronunciationAdvice: chỉ ra tối đa hai điểm cần luyện âm, thanh âm hoặc trường âm/âm ngắt, kèm cách sửa cụ thể.
        intonationAdvice: nhận xét định tính về nhịp nói, chỗ ngắt nghỉ và ngữ điệu nghe được; hướng dẫn cách đọc tự nhiên hơn.
        Không chấm điểm, không đưa thang điểm hoặc xếp hạng JLPT; không khẳng định cao độ đúng/sai nếu không chắc.
        Nếu âm thanh không đủ rõ để nhận xét chi tiết, hãy nói rõ điều đó.
        Tuyệt đối không nhắc tên nhà cung cấp hay dịch vụ kỹ thuật bên thứ ba.
        Chỉ trả về JSON object với hai chuỗi pronunciationAdvice và intonationAdvice, không Markdown.
        """;

    public async Task<SpeakingAudioFeedback> AnalyzeAsync(int userId, Stream audio, string? referenceText,
        string transcript, CancellationToken cancellationToken)
    {
        await quota.EnsureWithinQuotaAsync(userId, AiFeature.Grading, cancellationToken);
        using var buffer = new MemoryStream();
        await audio.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length is < 45 or > 1_000_000)
            throw new ArgumentException("Bản ghi âm không hợp lệ hoặc vượt quá 1 MB.", nameof(audio));

        var bytes = buffer.ToArray();
        var format = bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) ? "wav"
            : bytes.AsSpan(0, 3).SequenceEqual("ID3"u8) || bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0
                ? "mp3" : null;
        if (format is null)
            throw new ArgumentException("Phân tích phát âm chỉ hỗ trợ bản ghi WAV hoặc MP3.", nameof(audio));

        var context = JsonSerializer.Serialize(new
        {
            ReferenceText = referenceText,
            Transcript = transcript,
        });
        var payload = new
        {
            model = client.Settings.SpeakingAudioModel,
            modalities = new[] { "text" },
            messages = new object[]
            {
                new { role = "system", content = Instructions },
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = context },
                        new { type = "input_audio", input_audio = new { data = Convert.ToBase64String(bytes), format } }
                    }
                }
            },
            max_completion_tokens = 600,
            store = false
        };
        using var request = client.CreateRequest("chat/completions", JsonContent.Create(payload));
        var raw = await client.SendAsync(request, cancellationToken);
        try
        {
            using var response = JsonDocument.Parse(raw);
            var root = response.RootElement;
            var content = root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            if (string.IsNullOrWhiteSpace(content))
                throw new JsonException("OpenAI audio returned empty text.");
            var answer = content.Trim();
            if (answer.StartsWith("```", StringComparison.Ordinal))
            {
                var start = answer.IndexOf('\n');
                var end = answer.LastIndexOf("```", StringComparison.Ordinal);
                if (start >= 0 && end > start) answer = answer[(start + 1)..end].Trim();
            }
            using var document = JsonDocument.Parse(answer);
            var feedback = document.RootElement;
            var pronunciation = feedback.GetProperty("pronunciationAdvice").GetString()?.Trim();
            var intonation = feedback.GetProperty("intonationAdvice").GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(pronunciation) || string.IsNullOrWhiteSpace(intonation)
                || pronunciation.Length > 1000 || intonation.Length > 1000)
                throw new JsonException("OpenAI audio feedback was incomplete.");
            if (Regex.IsMatch(pronunciation + " " + intonation,
                @"\b\d+(?:[.,]\d+)?\s*(?:/\s*(?:10|100)\b|điểm\b)|\bN[1-5]\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
                throw new JsonException("OpenAI audio feedback contained a score or JLPT level.");
            var tokens = root.TryGetProperty("usage", out var usage)
                && usage.TryGetProperty("total_tokens", out var total) ? total.GetInt32() : 0;
            await quota.RecordUsageAsync(userId, AiFeature.Grading, tokens, cancellationToken);
            return new SpeakingAudioFeedback(pronunciation, intonation);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new AiServiceException("AI không trả về nhận xét âm thanh hợp lệ.", ex);
        }
    }
}
