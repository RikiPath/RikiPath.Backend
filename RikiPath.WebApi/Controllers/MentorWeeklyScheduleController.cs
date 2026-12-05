using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.MentorMeetings;
using RikiPath.Application.Responses;
namespace RikiPath.WebApi.Controllers;
[ApiController, Authorize, Route("api/mentor-schedule")]
public sealed class MentorWeeklyScheduleController(IMentorScheduleService service) : ControllerBase
{
    [HttpGet("weekly"), Authorize(Roles = "Mentor,Admin")]
    public async Task<IActionResult> Get(DateOnly weekStart, CancellationToken ct) => Result(await service.GetWeekAsync(weekStart, ct));
    [HttpPost("slots/{id:int}/change"), Authorize(Roles = "Mentor")]
    public IActionResult Change(int id, ChangeMentorSlotRequest request, CancellationToken ct) => Closed();
    [HttpPost("slots/{id:int}/resolve"), Authorize(Roles = "Admin")]
    public IActionResult Resolve(int id, ResolveMentorSlotRequest request, CancellationToken ct) => Closed();
    private IActionResult Closed()
        => Conflict(ApiResponse<object>.Fail(
            "RikiPath hiện vận hành theo mô hình trung tâm phân công lớp học. Sử dụng yêu cầu dời lịch lớp học để điều chỉnh buổi dạy.",
            System.Net.HttpStatusCode.Conflict,
            "MENTOR_SELF_SCHEDULING_CLOSED"));
    private IActionResult Result<T>(ApiResponse<T> response) => StatusCode(response.StatusCode, response);
}
