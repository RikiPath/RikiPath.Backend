using System.Net.Http.Json;
using System.Text.Json;
using RikiPath.Application.Exceptions;
using RikiPath.Application.IClients;
using RikiPath.Application.IServices;
using RikiPath.Application.Services;
using RikiPath.Domain;

namespace RikiPath.Infrastructure.Clients;

/// <summary>Audio-based pronunciation, intonation, and Admin-configured audio criteria grading.</summary>
public sealed class OpenAiSpeakingAudioFeedbackClient(OpenAiClient client, IAiUsageQuotaService quota)
    : ISpeakingAudioFeedbackClient
{
    public Task<SpeakingAudioFeedback> AnalyzeAsync(int userId, Stream audio, string? referenceText,
        string transcript, CancellationToken cancellationToken) =>
        AnalyzeAsync(userId, audio, referenceText, transcript, null, cancellationToken);

    public async Task<SpeakingAudioFeedback> AnalyzeAsync(int userId, Stream audio, string? referenceText,
        string transcript, AiPromptTemplatesSettings? promptsOverride, CancellationToken cancellationToken)
    {
        await quota.EnsureWithinQuotaAsync(userId, AiFeature.Grading, cancellationToken);
        var runtime = client.RuntimeSettings;
        var prompts = promptsOverride ?? runtime.Prompts ?? AiPromptTemplatesSettings.CreateDefaults();
        prompts.EnsureDefaults();
        var instructions = AiEvaluationVerificationHelper.BuildEffectiveSpeakingAudioSystemPrompt(prompts);
        var audioCriteria = AiEvaluationVerificationHelper.GetSpeakingCriteriaBySource(
            prompts, SpeakingCriterionConfig.SourceAudio);
        var maxAudioTokens = runtime.EvaluationGuardrails?.SpeakingAudioMaxOutputTokens is >= 100 and <= 4000
            ? runtime.EvaluationGuardrails.SpeakingAudioMaxOutputTokens
            : 1000;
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
                new { role = "system", content = instructions },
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
            max_completion_tokens = maxAudioTokens,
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
            var answer = AiEvaluationVerificationHelper.StripCodeFence(content);
            using var document = JsonDocument.Parse(answer);
            var feedback = document.RootElement;
            var pronunciation = feedback.GetProperty("pronunciationAdvice").GetString()?.Trim();
            var intonation = feedback.GetProperty("intonationAdvice").GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(pronunciation) || string.IsNullOrWhiteSpace(intonation)
                || pronunciation.Length > 1000 || intonation.Length > 1000)
                throw new JsonException("OpenAI audio feedback was incomplete.");

            var parsedCriteria = ParseAudioCriteria(feedback, audioCriteria);
            var tokens = root.TryGetProperty("usage", out var usage)
                && usage.TryGetProperty("total_tokens", out var total) ? total.GetInt32() : 0;
            await quota.RecordUsageAsync(userId, AiFeature.Grading, tokens, cancellationToken);
            return new SpeakingAudioFeedback(pronunciation, intonation, parsedCriteria);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new AiServiceException("AI không trả về nhận xét âm thanh hợp lệ.", ex);
        }
    }

    private static List<SpeakingAudioCriterionScore>? ParseAudioCriteria(
        JsonElement feedback,
        IReadOnlyList<SpeakingCriterionConfig> configuredCriteria)
    {
        if (configuredCriteria.Count == 0)
            return null;

        if (!feedback.TryGetProperty("criteria", out var criteriaElement) || criteriaElement.ValueKind != JsonValueKind.Array)
            return null;

        var rawItems = new List<SpeakingAudioCriterionScore>();
        foreach (var item in criteriaElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var name = item.TryGetProperty("name", out var n) ? n.GetString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (!item.TryGetProperty("score", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetDouble(out var score))
                continue;
            var comment = item.TryGetProperty("comment", out var c) ? c.GetString()?.Trim() ?? string.Empty : string.Empty;
            rawItems.Add(new SpeakingAudioCriterionScore(name, score, comment));
        }

        var matched = new List<SpeakingAudioCriterionScore>(configuredCriteria.Count);
        foreach (var cfg in configuredCriteria)
        {
            var hit = rawItems.FirstOrDefault(x =>
                string.Equals(x.Name, cfg.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (hit is null) continue;
            var maxScore = cfg.MaxScore > 0 ? cfg.MaxScore : 10d;
            if (hit.Score < 0 || hit.Score > maxScore) continue;
            matched.Add(new SpeakingAudioCriterionScore(
                cfg.Name.Trim(),
                Math.Round(hit.Score, 1, MidpointRounding.AwayFromZero),
                hit.Comment));
        }

        return matched.Count > 0 ? matched : null;
    }
}
