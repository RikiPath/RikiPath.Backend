namespace RikiPath.Application.Responses.Content
{
    public class PracticeQuestionPayloadResponse
    {
        public string? ImageUrl { get; set; }
        public int SortOrder { get; set; }
        public double Points { get; set; } = 1.0;
        public string? PassageCode { get; set; }
        public string QuestionText { get; set; } = string.Empty;
        public string? Explanation { get; set; }
        public List<ImportOptionPayloadResponse> Options { get; set; } = [];
    }
}
