namespace RikiPath.Application.Responses.PracticeExercises
{
    public class SubmitPracticeAttemptResponse
    {
        public int AttemptId { get; init; }
        public int PracticeExerciseId { get; init; }
        public string ExerciseTitle { get; init; } = string.Empty;
        public double ScorePercent { get; init; }
        public double MinimumPassingScorePercent { get; init; }
        public bool Passed { get; init; }
        public int CorrectCount { get; init; }
        public int WrongCount { get; init; }
        /// <summary>Số câu được chấm tự động (có option đúng). Câu tự luận không tính.</summary>
        public int GradedQuestions { get; init; }
        public int TotalQuestions { get; init; }
        public DateTime SubmittedAt { get; init; }
        public string PerformanceBand { get; init; } = string.Empty;
        public string PerformanceLabel { get; init; } = string.Empty;
        public string EvaluationSummary { get; init; } = string.Empty;
        public List<string> StudyRecommendations { get; init; } = new();
        /// <summary>Bài học dạy các chữ Kanji thuộc các câu làm sai (ưu tiên ôn lại).</summary>
        public List<PracticeRecommendedLessonResponse> WrongKanjiLessons { get; init; } = new();
        /// <summary>Bài học dạy các chữ Kanji thuộc các câu làm đúng (để học viên ôn củng cố nếu muốn).</summary>
        public List<PracticeRecommendedLessonResponse> CorrectKanjiLessons { get; init; } = new();
        /// <summary>Các chữ Kanji trong câu sai chưa được gắn vào bài học nào (mở phòng luyện Kanji trực tiếp).</summary>
        public List<string> WrongUnlinkedKanjis { get; init; } = new();
        /// <summary>Các chữ Kanji trong câu đúng chưa được gắn vào bài học nào.</summary>
        public List<string> CorrectUnlinkedKanjis { get; init; } = new();
        public List<PracticeQuestionResultResponse> Results { get; init; } = new();
    }

    public class PracticeQuestionResultResponse
    {
        public int QuestionId { get; init; }
        public int QuestionNumber { get; init; }
        public string QuestionText { get; init; } = string.Empty;
        public int? SelectedOptionId { get; init; }
        public string? SelectedOptionText { get; init; }
        public string? TextAnswer { get; init; }
        public bool? IsCorrect { get; init; }
        public int? CorrectOptionId { get; init; }
        public string? CorrectOptionText { get; init; }
        public string? Explanation { get; init; }
        public List<PracticeQuestionKanjiRef> RelatedKanjis { get; init; } = new();
    }

    public class PracticeQuestionKanjiRef
    {
        public string Character { get; init; } = string.Empty;
        public string? Meaning { get; init; }
        public string? SinoVietnamese { get; init; }
        public string? OnYomi { get; init; }
        public string? KunYomi { get; init; }
        public List<PracticeLessonLinkResponse> Lessons { get; init; } = new();
    }

    public class PracticeLessonLinkResponse
    {
        public int LessonId { get; init; }
        public string LessonTitle { get; init; } = string.Empty;
        public string? LevelCode { get; init; }
    }

    public class PracticeRecommendedLessonResponse
    {
        public int LessonId { get; init; }
        public string LessonTitle { get; init; } = string.Empty;
        public string? LevelCode { get; init; }
        public List<string> MatchedKanjis { get; init; } = new();
        public List<int> QuestionNumbers { get; init; } = new();
    }
}
