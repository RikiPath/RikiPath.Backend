using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MentorMeetings;

namespace RikiPath.Application.IServices;

public interface IMentorLearnerSkillProfileService
{
    Task<ApiResponse<MentorLearnerSkillProfileResponse>> GetSkillProfileAsync(
        int learnerId, int? cohortId = null, CancellationToken cancellationToken = default);

    /// <summary>The signed-in Learner's own competency profile for one class enrollment (same data and rules as the Mentor view).</summary>
    Task<ApiResponse<MentorLearnerSkillProfileResponse>> GetLearnerCourseCompetencyAsync(
        int enrollmentId, CancellationToken cancellationToken = default);
}
