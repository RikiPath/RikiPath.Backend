using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Helpers;

public static class CohortReviewRatingQuery
{
    // Keep historical rows intact; only one eligible visible review per enrollment contributes.
    public static IQueryable<CohortMentorReview> Valid(IQueryable<CohortMentorReview> source)
    {
        var eligible = source.Where(r => !r.IsHidden && r.Rating >= 1 && r.Rating <= 5
            && r.Course.LearnerId == r.LearnerId && r.MentorId != r.LearnerId
            && r.Learner.Role == Role.Learner && r.Mentor.Role == Role.Mentor
            && r.CohortId == r.Course.CohortId
            && r.Course.Sessions.Any(s => s.Status == "Present")
            && (r.Course.MentorId == r.MentorId || (r.Course.Cohort != null && r.Course.Cohort.MentorId == r.MentorId)
                || r.Course.Sessions.Any(s => s.Status == "Present" && s.Availability != null && s.Availability.MentorId == r.MentorId))
            && r.Course.Status == "Completed"
            && (r.Course.PaymentStatus == "Paid" || r.Course.PaymentStatus == "PartiallyRefunded")
            && (r.Course.Cohort == null || r.Course.Cohort.Status == "Completed"));
        var ids = eligible.GroupBy(r => r.CourseId).Select(g => g.Max(r => r.Id));
        return eligible.Where(r => ids.Contains(r.Id));
    }
}
