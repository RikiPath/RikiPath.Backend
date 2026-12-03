using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;

namespace RikiPath.WebApi.Controllers;

/// <summary>
/// Chấm công &amp; KPI Giáo viên theo tháng (Mentor cá nhân, Admin toàn trung tâm/từng Giáo viên) và Chính sách chấm công &amp; KPI.
/// Mọi kiểm tra quyền được thực thi lại trong service (không dựa vào việc ẩn nút ở giao diện).
/// </summary>
[ApiController]
[Authorize]
public sealed class MentorKpiDashboardController(
    IMentorKpiDashboardService dashboards,
    IMentorKpiPolicyService policies) : ControllerBase
{
    [HttpGet("api/mentor/kpi/dashboard"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> MyDashboard([FromQuery] string? month, [FromQuery] string? level, [FromQuery] int? cohortId, CancellationToken ct)
    {
        var r = await dashboards.GetMyDashboardAsync(month, level, cohortId, ct);
        return StatusCode(r.StatusCode, r);
    }

    [HttpGet("api/admin/mentor-kpi/overview"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Overview([FromQuery] string? month, [FromQuery] string? level, CancellationToken ct)
    {
        var r = await dashboards.GetOverviewAsync(month, level, ct);
        return StatusCode(r.StatusCode, r);
    }

    [HttpGet("api/admin/mentor-kpi/mentors/{mentorId:int}/dashboard"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> MentorDashboard(int mentorId, [FromQuery] string? month, [FromQuery] string? level, [FromQuery] int? cohortId, CancellationToken ct)
    {
        var r = await dashboards.GetMentorDashboardAsync(mentorId, month, level, cohortId, ct);
        return StatusCode(r.StatusCode, r);
    }

    [HttpPost("api/admin/mentor-kpi/mentors/{mentorId:int}/sessions/{sessionId:int}/reconcile"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Reconcile(int mentorId, int sessionId, [FromBody] ReconcileTimesheetRequest request, CancellationToken ct)
    {
        var r = await dashboards.ReconcileAsync(mentorId, sessionId, request, ct);
        return StatusCode(r.StatusCode, r);
    }

    [HttpGet("api/mentor-kpi-policies/current"), Authorize(Roles = "Admin,Mentor")]
    public async Task<IActionResult> CurrentPolicy(CancellationToken ct)
    {
        var r = await policies.GetCurrentAsync(ct);
        return StatusCode(r.StatusCode, r);
    }

    [HttpGet("api/admin/mentor-kpi-policies"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> PolicyHistory(CancellationToken ct)
    {
        var r = await policies.GetHistoryAsync(ct);
        return StatusCode(r.StatusCode, r);
    }

    [HttpPost("api/admin/mentor-kpi-policies"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> PublishPolicy([FromBody] PublishMentorKpiPolicyRequest request, CancellationToken ct)
    {
        var r = await policies.PublishAsync(request, ct);
        return StatusCode(r.StatusCode, r);
    }

    [HttpDelete("api/admin/mentor-kpi-policies/{id:int}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> DeletePolicy(int id, CancellationToken ct)
    {
        var r = await policies.DeleteAsync(id, ct);
        return StatusCode(r.StatusCode, r);
    }
}
