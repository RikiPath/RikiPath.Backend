using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MentorMeetings;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Authorize(Roles = "Admin,Learner,Mentor")]
[Route("api/study-courses/cohorts/{cohortId:int}/sessions/{sessionId:int}/learning-materials")]
public sealed class CohortSessionLearningMaterialsController(
    ICohortSessionLearningMaterialsService service) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<CohortSessionLearningMaterialsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(int cohortId, int sessionId, CancellationToken ct)
    {
        var result = await service.GetAsync(cohortId, sessionId, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpPut, Authorize(Roles = "Mentor")]
    [ProducesResponseType(typeof(ApiResponse<CohortSessionLearningMaterialsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Prepare(int cohortId, int sessionId,
        [FromBody] PrepareCohortSessionLessonsRequest request, CancellationToken ct)
    {
        var result = await service.PrepareAsync(cohortId, sessionId, request.LessonIds ?? [], ct);
        return StatusCode(result.StatusCode, result);
    }
}

public sealed record PrepareCohortSessionLessonsRequest(IReadOnlyList<int>? LessonIds);
