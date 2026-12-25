using RikiPath.Domain;

namespace RikiPath.Application.IClients;

public sealed record SpeakingAudioCriterionScore(string Name, double Score, string Comment);

public sealed record SpeakingAudioFeedback(
    string PronunciationAdvice,
    string IntonationAdvice,
    IReadOnlyList<SpeakingAudioCriterionScore>? Criteria = null);

public interface ISpeakingAudioFeedbackClient
{
    Task<SpeakingAudioFeedback> AnalyzeAsync(int userId, Stream audio, string? referenceText,
        string transcript, CancellationToken cancellationToken);

    Task<SpeakingAudioFeedback> AnalyzeAsync(int userId, Stream audio, string? referenceText,
        string transcript, AiPromptTemplatesSettings? promptsOverride, CancellationToken cancellationToken) =>
        AnalyzeAsync(userId, audio, referenceText, transcript, cancellationToken);
}
