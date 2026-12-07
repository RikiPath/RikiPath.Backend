using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RikiPath.Application.Responses;
using RikiPath.WebApi.Infrastructure;
using RikiPath.WebApi.Services;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Route("api/mentor/ai-class-content")]
[Authorize]
public sealed class MentorAiClassContentController(MentorAiClassContentService service) : ControllerBase
{
    [HttpPost("generate")]
    [Authorize(Roles = "Mentor")]
    [EnableRateLimiting("mentor-ai-content")]
    public async Task<IActionResult> Generate(MentorAiClassContentRequest request, CancellationToken ct)
    {
        var result = await service.GenerateAsync(request, ct);
        return StatusCode(result.StatusCode, result);
    }

    [HttpGet("cohorts/{cohortId:int}/sessions/{sessionId:int}/notes")]
    [Authorize(Roles = "Mentor,Learner")]
    public async Task<IActionResult> GetNotes(int cohortId, int sessionId, CancellationToken ct)
    {
        var result = await service.GetNotesAsync(cohortId, sessionId, ct);
        return StatusCode(result.StatusCode, result);
    }

    [ClassRecordWrite(ClassRecordSource.Cohort, "cohortId")]
    [HttpPut("cohorts/{cohortId:int}/sessions/{sessionId:int}/notes")]
    [Authorize(Roles = "Mentor")]
    public async Task<IActionResult> SaveNotes(int cohortId, int sessionId,
        SaveMentorLessonNotesRequest request, CancellationToken ct)
    {
        var result = await service.SaveNotesAsync(cohortId, sessionId, request, ct);
        return StatusCode(result.StatusCode, result);
    }
}
