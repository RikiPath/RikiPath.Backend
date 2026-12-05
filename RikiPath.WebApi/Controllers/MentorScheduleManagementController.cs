using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.MentorScheduling;
using RikiPath.Application.Responses;
using System.Net;

namespace RikiPath.WebApi.Controllers
{
    // Các API đọc mẫu lịch làm việc cũ; thao tác tự đăng ký/công bố khung giờ đã đóng theo mô hình trung tâm.
    [ApiController]
    [Route("api/mentors/me/schedule")]
    public sealed class MentorScheduleManagementController(
        IMentorScheduleManagementService scheduleService) : ControllerBase
    {
        [HttpGet]
        [Authorize(Roles = "Mentor")]
        public async Task<IActionResult> GetMySchedule(CancellationToken cancellationToken)
            => ToActionResult(await scheduleService.GetMyScheduleAsync(cancellationToken));

        [HttpPut]
        [Authorize(Roles = "Mentor")]
        public IActionResult UpdateMySchedule(
            [FromBody] UpdateMentorScheduleRequest request,
            CancellationToken cancellationToken)
            => Closed();

        [HttpGet("rules")]
        [Authorize(Roles = "Mentor")]
        public async Task<IActionResult> GetMyScheduleRules(CancellationToken cancellationToken)
            => ToActionResult(await scheduleService.GetMyScheduleRulesAsync(cancellationToken));

        [HttpPut("rules")]
        [Authorize(Roles = "Mentor")]
        public IActionResult UpdateMyScheduleRules(
            [FromBody] List<MentorScheduleRuleRequest> rules,
            CancellationToken cancellationToken)
            => Closed();

        [HttpPost("preview-slots")]
        [Authorize(Roles = "Mentor")]
        public IActionResult PreviewSlots(
            [FromBody] PreviewSlotsRequest request,
            CancellationToken cancellationToken)
            => Closed();

        [HttpPost("publish-slots")]
        [Authorize(Roles = "Mentor")]
        public IActionResult PublishSlots(
            [FromBody] PublishSlotsRequest request,
            CancellationToken cancellationToken)
            => Closed();

        /// <summary>
        /// Mentor xem trước xung đột lịch dạy của chính mình (chỉ tham khảo).
        /// </summary>
        [HttpPost("conflict-preview")]
        [Authorize(Roles = "Mentor")]
        public async Task<IActionResult> PreviewTeachingConflicts(
            [FromBody] TeachingConflictPreviewRequest request,
            CancellationToken cancellationToken)
            => ToActionResult(await scheduleService.PreviewTeachingConflictsAsync(request, cancellationToken));

        [HttpDelete("slots/{slotId:int}")]
        [HttpPatch("slots/{slotId:int}/disable")]
        [Authorize(Roles = "Mentor,Admin")]
        public IActionResult DisableSlot(
            int slotId,
            [FromBody] DisableSlotRequest? request,
            CancellationToken cancellationToken)
            => Closed();

        // Dành cho Quản trị viên: Xem mẫu lịch làm việc cũ của một Giáo viên.
        [HttpGet("/api/admin/mentors/{mentorId:int}/schedule")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetMentorScheduleForAdmin(
            int mentorId,
            CancellationToken cancellationToken)
            => ToActionResult(await scheduleService.GetMentorScheduleByIdForAdminAsync(mentorId, cancellationToken));

        private IActionResult Closed()
            => Conflict(ApiResponse<object>.Fail(
                "RikiPath hiện vận hành theo mô hình trung tâm phân công lớp học. Giáo viên không còn tự đăng ký khung giờ rảnh.",
                HttpStatusCode.Conflict,
                "MENTOR_SELF_SCHEDULING_CLOSED"));

        private IActionResult ToActionResult<T>(ApiResponse<T> response)
            => StatusCode(response.StatusCode, response);
    }
}
