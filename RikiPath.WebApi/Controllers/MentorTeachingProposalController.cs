using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.MentorScheduling;
using RikiPath.Application.Responses;
using RikiPath.WebApi.Services;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Route("api/mentor/teaching-proposals")]
[Authorize(Roles = "Mentor")]
public sealed class MentorTeachingProposalController(
    IMentorTeachingProposalService service,
    IFileStorageService fileStorageService,
    IHttpClientFactory httpClientFactory) : ControllerBase
{
    [HttpGet("context")]
    public async Task<IActionResult> GetContext(CancellationToken ct)
        => ToActionResult(await service.GetMentorContextAsync(ct));

    [HttpGet]
    public async Task<IActionResult> GetMine([FromQuery] string? status, CancellationToken ct)
        => ToActionResult(await service.GetMyProposalsAsync(status, ct));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id, CancellationToken ct)
        => ToActionResult(await service.GetMyProposalByIdAsync(id, ct));

    [HttpGet("{id:int}/attachments/{index:int}")]
    public async Task<IActionResult> GetAttachment(int id, int index, [FromQuery] bool download = false, CancellationToken ct = default)
    {
        var meta = await service.GetAuthorizedAttachmentAsync(id, index, isAdmin: false, ct);
        if (!meta.IsSuccess || meta.Result is null)
            return ToActionResult(meta);

        return await ProposalAttachmentStreamHelper.StreamAttachmentAsync(
            this, fileStorageService, httpClientFactory, meta.Result, download, ct);
    }

    [HttpGet("{id:int}/attachments/{index:int}/preview")]
    public async Task<IActionResult> PreviewAttachment(int id, int index, CancellationToken ct = default)
    {
        var meta = await service.GetAuthorizedAttachmentAsync(id, index, isAdmin: false, ct);
        if (!meta.IsSuccess || meta.Result is null)
            return ToActionResult(meta);

        return await ProposalAttachmentStreamHelper.PreviewAttachmentAsync(
            this, fileStorageService, httpClientFactory, meta.Result, ct);
    }

    [HttpPost("drafts")]
    public IActionResult CreateDraft([FromBody] SaveTeachingProposalDraftRequest request, CancellationToken ct)
        => Closed();

    [HttpPut("{id:int}/draft")]
    public IActionResult UpdateDraft(int id, [FromBody] SaveTeachingProposalDraftRequest request, CancellationToken ct)
        => Closed();

    [HttpDelete("{id:int}/draft")]
    public IActionResult DeleteDraft(int id, CancellationToken ct)
        => Closed();

    [HttpPost("validate")]
    public IActionResult Validate([FromBody] ValidateTeachingProposalRequest request, CancellationToken ct)
        => Closed();

    [HttpPost("{id:int}/submit")]
    [EnableRateLimiting("mentor-availability-submit")]
    public IActionResult Submit(int id, [FromBody] SubmitTeachingProposalRequest request, CancellationToken ct)
        => Closed();

    [HttpPost("{id:int}/resubmit")]
    [EnableRateLimiting("mentor-availability-submit")]
    public IActionResult Resubmit(int id, [FromBody] ResubmitTeachingProposalRequest request, CancellationToken ct)
        => Closed();

    [HttpPost("{id:int}/withdraw")]
    public IActionResult Withdraw(int id, [FromBody] WithdrawTeachingProposalRequest? request, CancellationToken ct)
        => Closed();

    [HttpPost("{id:int}/open-enrollment/preview")]
    public IActionResult PreviewOpenEnrollment(int id, [FromBody] OpenEnrollmentPreviewRequest? request, CancellationToken ct)
        => Closed();

    [HttpPost("{id:int}/open-enrollment")]
    [EnableRateLimiting("mentor-availability-submit")]
    public IActionResult ConfirmOpenEnrollment(int id, [FromBody] ConfirmOpenEnrollmentRequest request, CancellationToken ct)
        => Closed();

    [HttpDelete("{id:int}/history")]
    public async Task<IActionResult> HideRejectedHistory(int id, CancellationToken ct)
        => ToActionResult(await service.HideRejectedProposalAsync(id, ct));

    [HttpPost("{id:int}/clone-draft")]
    public IActionResult CloneToDraft(int id, CancellationToken ct)
        => Closed();

    private IActionResult Closed()
        => Conflict(ApiResponse<object>.Fail("Lịch và lớp nhóm hiện do Admin tạo và mời mentor nhận dạy.",
            System.Net.HttpStatusCode.Conflict, "MENTOR_SELF_SCHEDULING_CLOSED"));

    private IActionResult ToActionResult<T>(ApiResponse<T> response)
        => StatusCode(response.StatusCode, response);
}
