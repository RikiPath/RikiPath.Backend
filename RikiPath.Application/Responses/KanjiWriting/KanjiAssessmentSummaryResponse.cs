namespace RikiPath.Application.Responses.KanjiWriting
{
    public sealed class KanjiAssessmentSummaryResponse
    {
        public int AssessedWritingCount { get; set; }
        public double? AverageWritingScore { get; set; }
        public int AssessedReadingCount { get; set; }
        public int ReadingCorrectCount { get; set; }
        public int ReadingTotalAnswers { get; set; }
        public double? ReadingAccuracyPercent { get; set; }
        public int WeakCount { get; set; }
        public int MasteredCount { get; set; }
        public int DueForReviewCount { get; set; }
        public List<KanjiAssessmentItemResponse> Items { get; set; } = [];
    }

    public sealed class KanjiAssessmentItemResponse
    {
        public int KanjiId { get; set; }
        public int? WritingScore { get; set; }
        public string? WritingPracticeMode { get; set; }
        public int ReadingCorrectCount { get; set; }
        public int ReadingIncorrectCount { get; set; }
        public double? ReadingAccuracyPercent { get; set; }
        public string Status { get; set; } = "Learning";
        public bool NeedsPractice { get; set; }
        public bool IsDueForReview { get; set; }
        public DateTime? LastAssessedAt { get; set; }
    }
}
