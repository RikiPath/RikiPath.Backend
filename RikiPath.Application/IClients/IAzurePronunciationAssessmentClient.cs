namespace RikiPath.Application.IClients;

public sealed record PronunciationWordResult(
    string Text, double? AccuracyScore, string? ErrorType, long? Offset, long? Duration);

public sealed record PronunciationAssessmentResult(
    string ReferenceText, string Transcript, double AccuracyScore, double FluencyScore,
    double? CompletenessScore, double PronunciationScore, double? ProsodyScore,
    IReadOnlyList<PronunciationWordResult> Words);

public interface IAzurePronunciationAssessmentClient
{
    Task<PronunciationAssessmentResult> AssessAsync(Stream audio, string referenceText, CancellationToken cancellationToken);
}
