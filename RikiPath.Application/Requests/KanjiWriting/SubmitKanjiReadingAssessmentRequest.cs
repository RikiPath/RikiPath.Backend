namespace RikiPath.Application.Requests.KanjiWriting;

public sealed class SubmitKanjiReadingAssessmentRequest
{
    public List<KanjiReadingAnswerRequest> Answers { get; set; } = [];
}

public sealed class KanjiReadingAnswerRequest
{
    public int KanjiId { get; set; }
    public string ReadingType { get; set; } = string.Empty;
    public string SelectedReading { get; set; } = string.Empty;
}
