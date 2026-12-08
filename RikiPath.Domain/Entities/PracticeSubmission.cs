using RikiPath.Domain.Enums;

namespace RikiPath.Domain.Entities
{
    /// <summary>
    /// A writing, speaking, or kanji-practice submission from a learner.
    /// Speaking feedback has no JLPT level.
    /// </summary>
    public class PracticeSubmission : Base
    {
        public int Id { get; set; }

        public int UserId { get; set; }
        public UserAccount UserAccount { get; set; }

        public SubmissionType Type { get; set; }
        public string? TextContent { get; set; }
        public string? ImageUrl { get; set; }
        public string? AudioUrl { get; set; }
        public string? Topic { get; set; }
        public string? ReferenceText { get; set; }

        public int? CertificateLevelId { get; set; }
        public CertificateLevel? CertificateLevel { get; set; }

        public DateTime SubmittedAt { get; set; }

        public GradingResult? GradingResult { get; set; }
    }
}
