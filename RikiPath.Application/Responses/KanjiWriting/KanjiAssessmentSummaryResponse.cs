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
        public int AssessedCompoundReadingCount { get; set; }
        public int CompoundReadingCorrectCount { get; set; }
        public int CompoundReadingTotalAnswers { get; set; }
        public double? CompoundReadingAccuracyPercent { get; set; }
        public int AssessedPronunciationCount { get; set; }
        public int PronunciationCorrectCount { get; set; }
        public int PronunciationTotalAnswers { get; set; }
        public double? PronunciationAccuracyPercent { get; set; }
        public string? WeakestSubSkill { get; set; }
        public string? RecommendedPracticeSummary { get; set; }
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
        public int CompoundReadingCorrectCount { get; set; }
        public int CompoundReadingIncorrectCount { get; set; }
        public double? CompoundReadingAccuracyPercent { get; set; }
        public int PronunciationCorrectCount { get; set; }
        public int PronunciationIncorrectCount { get; set; }
        public double? PronunciationAccuracyPercent { get; set; }
        public List<string> WeakSkills { get; set; } = [];
        public string? RecommendedAction { get; set; }
        public string Status { get; set; } = "Learning";
        public bool NeedsPractice { get; set; }
        public bool IsDueForReview { get; set; }
        public DateTime? LastAssessedAt { get; set; }
    }
}
