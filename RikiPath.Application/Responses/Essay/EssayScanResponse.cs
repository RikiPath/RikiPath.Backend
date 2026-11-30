namespace RikiPath.Application.Responses.Essay
{
    public class EssayScanResponse
    {
        public string Text { get; set; } = string.Empty;
        /// <summary>True when OCR marked an unclear or ambiguous character for the learner to correct.</summary>
        public bool NeedsReview { get; set; }
        public DateTime? ScannedAt { get; set; }
    }
}
