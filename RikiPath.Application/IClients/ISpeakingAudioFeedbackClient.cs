namespace RikiPath.Application.IClients;

public sealed record SpeakingAudioFeedback(string PronunciationAdvice, string IntonationAdvice);

public interface ISpeakingAudioFeedbackClient
{
    Task<SpeakingAudioFeedback> AnalyzeAsync(int userId, Stream audio, string referenceText,
        string transcript, PronunciationAssessmentResult assessment, CancellationToken cancellationToken);
}
