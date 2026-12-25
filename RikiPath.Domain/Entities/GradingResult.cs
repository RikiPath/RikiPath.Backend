using System;

namespace RikiPath.Domain.Entities
{
    /// <summary>Stored feedback for a practice or homework submission; Speaking has no score.</summary>
    public class GradingResult : Base
    {
        public int Id { get; set; }

        public int? PracticeSubmissionId { get; set; }
        public PracticeSubmission? PracticeSubmission { get; set; }
        public int? HomeworkSubmissionId { get; set; }
        public HomeworkSubmission? HomeworkSubmission { get; set; }
        public int? RubricId { get; set; }
        public CertificateGradingRubric? Rubric { get; set; }

        public double? OverallScore { get; set; }
        public string FeedbackJson { get; set; }
        public DateTime GradedAt { get; set; }
    }
}
