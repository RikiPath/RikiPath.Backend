namespace RikiPath.Application.Responses.KanjiWriting
{
    public sealed class SubmitKanjiPronunciationResponse
    {
        public int KanjiId { get; set; }
        public string Character { get; set; } = string.Empty;
        public bool IsMatched { get; set; }
        public string SpokenText { get; set; } = string.Empty;
        public int CorrectCount { get; set; }
        public int IncorrectCount { get; set; }
        public double AccuracyPercent { get; set; }
        public DateTime NextReviewDate { get; set; }
    }

    public sealed class KanjiCompoundQuizItemResponse
    {
        public int KanjiId { get; set; }
        public string KanjiCharacter { get; set; } = string.Empty;
        public int VocabularyId { get; set; }
        public string Word { get; set; } = string.Empty;
        public string Meaning { get; set; } = string.Empty;
        public string? LevelCode { get; set; }
        public List<string> Options { get; set; } = [];
    }

    public sealed class SubmitKanjiCompoundAssessmentResponse
    {
        public int CorrectCount { get; set; }
        public int TotalQuestions { get; set; }
        public double AccuracyPercent { get; set; }
        public List<KanjiCompoundAnswerResultResponse> Results { get; set; } = [];
    }

    public sealed class KanjiCompoundAnswerResultResponse
    {
        public int KanjiId { get; set; }
        public int VocabularyId { get; set; }
        public string Word { get; set; } = string.Empty;
        public string SelectedReading { get; set; } = string.Empty;
        public string ExpectedReading { get; set; } = string.Empty;
        public bool IsCorrect { get; set; }
    }
}
