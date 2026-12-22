namespace RikiPath.Application.Requests.KanjiWriting
{
    public sealed class SubmitKanjiPronunciationRequest
    {
        public int KanjiId { get; set; }
        public string SpokenText { get; set; } = string.Empty;
        public bool ClientMatched { get; set; }
    }

    public sealed class SubmitKanjiCompoundAssessmentRequest
    {
        public List<KanjiCompoundAnswerItem> Answers { get; set; } = [];
    }

    public sealed class KanjiCompoundAnswerItem
    {
        public int KanjiId { get; set; }
        public int VocabularyId { get; set; }
        public string SelectedReading { get; set; } = string.Empty;
    }
}
