using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.StudyCourses;
using RikiPath.WebApi.Services;

namespace RikiPath.WebApi.Controllers;

[ApiController, Authorize(Roles = "Learner,Mentor"), Route("api/study-courses")]
public sealed class CohortLearningFeedbackController(ICohortLearningFeedbackService service) : ControllerBase
{
    [HttpGet("cohorts/{cohortId:int}/learning-feedback")]
    public async Task<IActionResult> List(int cohortId, CancellationToken ct)
    { var r = await service.ListAsync(cohortId, ct); return StatusCode(r.StatusCode, r); }

    [HttpPost("{courseId:int}/learning-feedback"), Authorize(Roles = "Learner"), RequestSizeLimit(11000000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> Create(int courseId, [FromForm] CreateLearningFeedbackRequest request, CancellationToken ct)
    { var r = await service.CreateAsync(courseId, request, ct); return StatusCode(r.StatusCode, r); }

    [HttpPost("learning-feedback/{id:int}/reply"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> Reply(int id, LearningFeedbackReplyRequest request, CancellationToken ct)
    { var r = await service.ReplyAsync(id, request, ct); return StatusCode(r.StatusCode, r); }

    [HttpGet("learning-feedback/{id:int}/evidence")]
    public async Task<IActionResult> Evidence(int id, [FromQuery] bool download = false, CancellationToken ct = default)
        => ProposalAttachmentStreamHelper.StreamPrivateVerificationResult(this, await service.EvidenceAsync(id, ct), $"gop-y-{id}", download);
}
