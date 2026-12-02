using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;

namespace RikiPath.WebApi.Controllers;

/// <summary>
/// Learner view of the class competency profile and the end-of-course assessment (Stage 5).
/// <c>enrollmentId</c> is the learner's own class enrollment (the id in <c>/my-courses/{id}</c>).
/// Answers, submit and result of a started attempt reuse <c>/api/PlacementTest/attempts/{attemptId}</c>.
/// </summary>
[ApiController]
[Authorize(Roles = "Learner")]
[Route("api/my-courses/{enrollmentId:int}")]
public sealed class LearnerCourseCompetencyController(
    IMentorLearnerSkillProfileService skillProfiles,
    IPracticeTestService assessments) : ControllerBase
{
    /// <summary>Hồ sơ năng lực của chính học viên trong lớp: đầu vào, quá trình học và mức tiến bộ.</summary>
    [HttpGet("competency")]
    public async Task<IActionResult> GetCompetency(int enrollmentId, CancellationToken cancellationToken)
    {
        var result = await skillProfiles.GetLearnerCourseCompetencyAsync(enrollmentId, cancellationToken);
        return StatusCode(result.StatusCode, result);
    }

    /// <summary>Trạng thái bài đánh giá cuối khóa của lớp (chưa mở, có thể làm, đang làm, đã hoàn thành).</summary>
    [HttpGet("final-assessment")]
    public async Task<IActionResult> GetFinalAssessment(int enrollmentId, CancellationToken cancellationToken)
    {
        var result = await assessments.GetCourseFinalAssessmentAsync(enrollmentId, cancellationToken);
        return StatusCode((int)result.StatusCode, result);
    }

    /// <summary>Bắt đầu hoặc tiếp tục bài đánh giá cuối khóa; chỉ mở sau khi lớp học hoàn thành.</summary>
    [HttpPost("final-assessment/start")]
    public async Task<IActionResult> StartFinalAssessment(int enrollmentId, CancellationToken cancellationToken)
    {
        var result = await assessments.StartCourseFinalAssessmentAsync(enrollmentId, cancellationToken);
        return StatusCode((int)result.StatusCode, result);
    }
}
