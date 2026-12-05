using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.MentorMeetings;
using RikiPath.Application.Responses;

namespace RikiPath.WebApi.Controllers;

[ApiController]
[Route("api/mentor/availability")]
[Authorize(Roles = "Mentor")]
public sealed class MentorAvailabilityController(IMentorAvailabilityReviewService service) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetMine(CancellationToken cancellationToken)
        => ToActionResult(await service.GetMyAvailabilityAsync(cancellationToken));

    [HttpGet("query")]
    public async Task<IActionResult> QueryMine(
        [FromQuery] RikiPath.Application.Responses.MentorMeetings.MentorAvailabilityQueryRequest request,
        CancellationToken cancellationToken)
        => ToActionResult(await service.QueryMyAvailabilityAsync(request, cancellationToken));

    [HttpPost]
    [EnableRateLimiting("mentor-availability-submit")]
    public IActionResult Create(
        [FromBody] CreateMentorAvailabilityRequest request,
        CancellationToken cancellationToken)
        => Closed();

    [HttpPost("batch")]
    [EnableRateLimiting("mentor-availability-submit")]
    public IActionResult CreateBatch(
        [FromBody] CreateMentorAvailabilityBatchRequest request,
        CancellationToken cancellationToken)
        => Closed();

    [HttpDelete("{id:int}")]
    public IActionResult Delete(int id, CancellationToken cancellationToken)
        => Closed();

    [HttpPost("request-cancel")]
    public IActionResult RequestCancel(
        [FromBody] CancelAvailabilitiesRequest request,
        CancellationToken cancellationToken)
        => Closed();

    private IActionResult Closed()
        => Conflict(ApiResponse<object>.Fail(
            "RikiPath hiện vận hành theo mô hình trung tâm phân công lớp học. Giáo viên không còn tự đăng ký khung giờ rảnh.",
            System.Net.HttpStatusCode.Conflict,
            "MENTOR_SELF_SCHEDULING_CLOSED"));

    private IActionResult ToActionResult<T>(ApiResponse<T> response)
        => StatusCode((int)response.StatusCode, response);
}
