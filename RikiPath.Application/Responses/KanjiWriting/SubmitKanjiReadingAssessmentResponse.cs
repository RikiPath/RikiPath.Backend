namespace RikiPath.Application.Responses.KanjiWriting;

public sealed class SubmitKanjiReadingAssessmentResponse
{
    public int CorrectCount { get; init; }
    public int TotalCount { get; init; }
    public double ScorePercent { get; init; }
    public bool Idempotent { get; init; }
}
