using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.WebApi.Infrastructure;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.StudyCourses;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MentorMeetings;
using RikiPath.Application.Services;
using RikiPath.WebApi.Hubs;
using RikiPath.WebApi.Services;

namespace RikiPath.WebApi.Controllers;

[ApiController, Authorize(Roles = "Admin,Learner,Mentor"), Route("api/study-courses")]
public sealed class StudyCoursesController(
    IStudyCourseService service,
    ICohortEnrollmentEntitlementService entitlements,
    IClassSessionLifecycleService classLifecycle,
    ICohortPreparationZipService preparationZips,
    IHubContext<MentorMeetingHub> meetingHub,
    ILogger<StudyCoursesController> logger) : ControllerBase
{
    private static readonly JsonSerializerOptions CohortPayloadJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };
    [HttpPost("cohorts/{cohortId:int}/close-enrollment"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> CloseEnrollment(int cohortId, CancellationToken ct)
        => Result(await classLifecycle.CloseEnrollmentAsync(cohortId, ct));

    [ClassRecordWrite(ClassRecordSource.Cohort, "cohortId")]
    [HttpPost("cohorts/{cohortId:int}/sessions/{sessionId:int}/end"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> EndSession(
        int cohortId,
        int sessionId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EndClassSessionRequest? request,
        CancellationToken ct)
    {
        // One lifecycle source for Workspace and Meeting Room. After the Backend has committed the completion
        // (attendance locked, room access revoked, next session opened), tell every connected member to close the room.
        var result = await classLifecycle.EndAsync(cohortId, sessionId, ct, request?.MissingRecordingReason);
        if (result.IsSuccess && result.Result is ClassSessionEndResult ended && ended.RoomId != Guid.Empty)
        {
            try
            {
                await meetingHub.Clients.Group(MentorMeetingHub.GroupName(ended.RoomId)).SendAsync("SessionEnded", new
                {
                    ended.RoomId, ended.CohortId, SessionId = ended.Id, ended.SessionNumber, ended.NextSessionNumber,
                    ended.CohortCompleted, ended.CompletedSessions, ended.TotalSessions,
                }, CancellationToken.None);
            }
            catch (Exception ex)
            {
                // Learning data is already committed and access is revoked server-side; clients also detect the ended
                // session on their next access check / reconnect. Never roll back or reopen the session here.
                logger.LogWarning(ex, "SessionEnded broadcast failed for room {RoomId}.", ended.RoomId);
            }
        }
        return Result(result);
    }

    /// <summary>Lưu điểm danh (một phần hoặc toàn bộ) cho buổi học của lớp. Buổi đang diễn ra: lưu/cập nhật nhiều lần;
    /// buổi đã hoàn thành: chỉ bổ sung học viên chưa có kết quả và khóa ngay.</summary>
    [ClassRecordWrite(ClassRecordSource.Cohort, "cohortId")]
    [HttpPost("cohorts/{cohortId:int}/sessions/{sessionId:int}/attendance"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> SaveSessionAttendance(int cohortId, int sessionId, SaveClassAttendance r, CancellationToken ct)
        => Result(await classLifecycle.SaveAttendanceAsync(cohortId, sessionId, r, ct));
    private IActionResult Result(ApiResponse<object> r) => StatusCode(r.StatusCode, r);
    [HttpGet("exam-schedules")]
    public async Task<IActionResult> ExamSchedules(CancellationToken ct) => Result(await service.ExamSchedulesAsync(ct));
    [HttpPost("exam-schedules/import"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> ImportExams(CancellationToken ct) => Result(await service.ImportExamSchedulesAsync(ct));
    [HttpPost("exam-schedules/{id:int}/review"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> ReviewExam(int id, ReviewJlptExam r, CancellationToken ct) => Result(await service.ReviewExamScheduleAsync(id, r.ExamDate, r.Location, r.Approve, r.Note, ct));
    [HttpGet("change-requests")]
    public async Task<IActionResult> ChangeRequests(CancellationToken ct) => Result(await service.ChangeRequestsAsync(ct));
    [HttpPost("{id:int}/change-requests")]
    public async Task<IActionResult> RequestChange(int id, RequestCourseChange r, CancellationToken ct) => Result(await service.RequestChangeAsync(id, r, ct));
    [HttpPost("{id:int}/change-requests/{requestId:int}/review"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> ReviewChange(int id, int requestId, ReviewCourseChange r, CancellationToken ct) => Result(await service.ReviewChangeAsync(id, requestId, r, ct));
    /// <summary>Danh sách lớp nhóm; lọc tùy chọn theo Mentor, cấp độ, tần suất học (số buổi/tuần hoặc cường độ),
    /// thứ (0=Chủ nhật..6) và giờ bắt đầu buổi học "HH:mm" (giờ Việt Nam).</summary>
    [HttpGet("cohorts")]
    public async Task<IActionResult> Cohorts([FromQuery] int? mentorId, [FromQuery] string? level, [FromQuery] string? intensity,
        [FromQuery] int? weekday, [FromQuery] string? fromTime, [FromQuery] string? toTime, [FromQuery] int? sessionsPerWeek,
        [FromQuery] string? skillFocus, CancellationToken ct)
    {
        if (mentorId is null && string.IsNullOrWhiteSpace(level) && string.IsNullOrWhiteSpace(intensity) && weekday is null
            && sessionsPerWeek is null && string.IsNullOrWhiteSpace(fromTime) && string.IsNullOrWhiteSpace(toTime)
            && string.IsNullOrWhiteSpace(skillFocus))
            return Result(await service.CohortsAsync(ct));
        if (!TryParseLocalTime(fromTime, out var from) || !TryParseLocalTime(toTime, out var to))
            return Result(ApiResponse<object>.Fail("Giờ lọc phải theo định dạng HH:mm.", System.Net.HttpStatusCode.BadRequest));
        return Result(await service.CohortsAsync(new CohortDiscoveryFilter(mentorId, level, intensity, weekday, from, to, sessionsPerWeek, skillFocus), ct));
    }

    private static bool TryParseLocalTime(string? value, out TimeOnly? time)
    {
        time = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (!TimeOnly.TryParseExact(value.Trim(), ["HH:mm", "H:mm"], System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var parsed)) return false;
        time = parsed;
        return true;
    }
    [HttpGet("cohorts/{cohortId:int}/entitlements"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> CohortEntitlements(int cohortId, CancellationToken ct) => Result(await entitlements.ListForCohortAsync(cohortId, ct));
    [HttpPost("cohorts/{cohortId:int}/entitlements"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> GrantCohortEntitlement(int cohortId, GrantCohortEntitlementRequest r, CancellationToken ct) => Result(await entitlements.GrantAsync(cohortId, r, ct));
    [HttpPost("entitlements/{entitlementId:int}/revoke"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> RevokeCohortEntitlement(int entitlementId, RevokeCohortEntitlementRequest r, CancellationToken ct) => Result(await entitlements.RevokeAsync(entitlementId, r, ct));
    [HttpGet("my-entitlements"), Authorize(Roles = "Learner")]
    public async Task<IActionResult> MyEntitlements(CancellationToken ct) => Result(await entitlements.MyEntitlementsAsync(ct));
    [HttpPost("cohorts"), Authorize(Roles = "Admin")]
    [RequestSizeLimit(110L * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 110L * 1024 * 1024)]
    public async Task<IActionResult> CreateCohort(CancellationToken ct)
    {
        if (!Request.HasFormContentType)
        {
            CreateAdminCohortRequest? jsonRequest;
            try
            {
                jsonRequest = await JsonSerializer.DeserializeAsync<CreateAdminCohortRequest>(
                    Request.Body, CohortPayloadJsonOptions, ct);
            }
            catch (JsonException)
            {
                return BadRequest(ApiResponse<object>.Fail("Dữ liệu tạo lớp học không hợp lệ."));
            }

            if (jsonRequest is null)
                return BadRequest(ApiResponse<object>.Fail("Dữ liệu tạo lớp học không hợp lệ."));

            return Result(await service.CreateAdminCohortAsync(jsonRequest, ct));
        }

        var form = await Request.ReadFormAsync(ct);
        var payload = form["payload"].FirstOrDefault();
        var preparationZip = form.Files.GetFile("preparationZip");

        if (preparationZip is null
            || !Path.GetExtension(preparationZip.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase)
            || preparationZip.Length is <= 0 or > CohortPreparationZipService.MaxCohortZipBytes)
        {
            return BadRequest(ApiResponse<object>.Fail("Vui lòng tải lên tệp tài liệu chuẩn bị hợp lệ (tối đa 100 MB)."));
        }

        CreateAdminCohortRequest? request;
        try
        {
            request = string.IsNullOrWhiteSpace(payload)
                ? null
                : JsonSerializer.Deserialize<CreateAdminCohortRequest>(payload, CohortPayloadJsonOptions);
        }
        catch (JsonException)
        {
            return BadRequest(ApiResponse<object>.Fail("Dữ liệu tạo lớp học không hợp lệ."));
        }

        if (request is null)
            return BadRequest(ApiResponse<object>.Fail("Dữ liệu tạo lớp học không hợp lệ."));

        await using var buffer = new MemoryStream();
        await preparationZip.CopyToAsync(buffer, ct);
        if (!CohortPreparationZipService.IsValidZip(buffer))
            return BadRequest(ApiResponse<object>.Fail("Tệp ZIP tài liệu chuẩn bị không hợp lệ, rỗng hoặc vượt giới hạn giải nén."));

        return Result(await service.CreateAdminCohortAsync(
            request,
            ct,
            async (cohortId, token) =>
            {
                buffer.Position = 0;
                var up = await preparationZips.UploadValidatedForNewCohortAsync(cohortId, buffer, token);
                return up.IsSuccess ? null : (up.ErrorMessage ?? "Không thể lưu tài liệu chuẩn bị cho lớp học.");
            }));
    }
    [HttpPost("cohorts/mentor-candidates"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> CohortMentorCandidates(AdminCohortMentorCandidatesRequest r, CancellationToken ct)
        => Result(await service.AdminCohortMentorCandidatesAsync(r, ct));
    [HttpGet("cohort-mentor-invitations"), Authorize(Roles = "Admin,Mentor")]
    public async Task<IActionResult> CohortMentorInvitations([FromQuery] int? cohortId, CancellationToken ct)
        => Result(await service.CohortMentorInvitationsAsync(cohortId, ct));
    [HttpPost("cohorts/{cohortId:int}/mentor-invitations"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> InviteCohortMentor(int cohortId, InviteCohortMentorRequest r, CancellationToken ct)
        => Result(await service.InviteCohortMentorAsync(cohortId, r, ct));
    [HttpPost("cohort-mentor-invitations/{invitationId:int}/accept"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> AcceptCohortMentorInvitation(int invitationId, CancellationToken ct)
        => Result(await service.AcceptCohortMentorInvitationAsync(invitationId, ct));
    [HttpPost("cohort-mentor-invitations/{invitationId:int}/cancel"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> CancelCohortMentorInvitation(int invitationId, CancellationToken ct)
        => Result(await service.CancelCohortMentorInvitationAsync(invitationId, ct));
    [HttpPost("cohorts/{cohortId:int}/mentor-change-requests"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> RequestCohortMentorChange(int cohortId, RequestCohortMentorChangeRequest r, CancellationToken ct)
        => Result(await service.RequestCohortMentorChangeAsync(cohortId, r, ct));
    /// <summary>Giáo viên báo bận và gửi yêu cầu xin dạy thay cho một buổi học cụ thể.</summary>
    [ClassRecordWrite(ClassRecordSource.Cohort, "cohortId")]
    [HttpPost("cohorts/{cohortId:int}/sessions/{sessionId:int}/substitute-request"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> RequestSessionSubstitute(int cohortId, int sessionId, RequestSessionSubstituteRequest r, CancellationToken ct)
        => Result(await service.RequestSessionSubstituteAsync(cohortId, sessionId, r, ct));
    /// <summary>Danh sách yêu cầu dạy thay theo từng buổi học (Admin xem tất cả; Mentor xem yêu cầu liên quan).</summary>
    [HttpGet("session-substitute-requests"), Authorize(Roles = "Admin,Mentor")]
    public async Task<IActionResult> SessionSubstituteRequests([FromQuery] string? status, CancellationToken ct)
        => Result(await service.SessionSubstituteRequestsAsync(status, ct));
    /// <summary>Admin kiểm tra danh sách Giáo viên đủ cấp độ và đang trống đúng khung giờ của buổi học cần dạy thay.</summary>
    [HttpGet("cohorts/{cohortId:int}/sessions/{sessionId:int}/substitute-candidates"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> SessionSubstituteCandidates(int cohortId, int sessionId, CancellationToken ct)
        => Result(await service.SessionSubstituteCandidatesAsync(cohortId, sessionId, ct));
    /// <summary>Admin phân công Giáo viên trống lịch dạy thay cho đúng buổi học đó.</summary>
    [ClassRecordWrite(ClassRecordSource.Cohort, "cohortId")]
    [HttpPost("cohorts/{cohortId:int}/sessions/{sessionId:int}/substitute-assign"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> AssignSessionSubstitute(int cohortId, int sessionId, AssignSessionSubstituteRequest r, CancellationToken ct)
        => Result(await service.AssignSessionSubstituteAsync(cohortId, sessionId, r, ct));
    /// <summary>Admin từ chối yêu cầu xin dạy thay của một buổi học cụ thể.</summary>
    [ClassRecordWrite(ClassRecordSource.Cohort, "cohortId")]
    [HttpPost("cohorts/{cohortId:int}/sessions/{sessionId:int}/substitute-reject"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> RejectSessionSubstitute(int cohortId, int sessionId, RejectSessionSubstituteRequest r, CancellationToken ct)
        => Result(await service.RejectSessionSubstituteAsync(cohortId, sessionId, r, ct));
    /// <summary>
    /// Admin xem trước xung đột lịch dạy của Mentor (trùng giờ, thời gian nghỉ, giới hạn ngày/tuần) cho các khung giờ đã chọn.
    /// Chỉ mang tính tham khảo; khi lưu/công bố lớp hệ thống vẫn kiểm tra lại trong giao dịch.
    /// </summary>
    [HttpPost("cohorts/schedule-preview"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> CohortSchedulePreview(CohortSchedulePreviewRequest r, CancellationToken ct)
        => Result(await service.CohortSchedulePreviewAsync(r, ct));
    [ClassRecordWrite(ClassRecordSource.Cohort, "id")]
    [HttpPut("cohorts/{id:int}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateCohort(int id, SaveStudyCohort r, CancellationToken ct) => Result(await service.SaveCohortAsync(id, r, ct));
    [HttpGet("catalog")]
    public async Task<IActionResult> Catalog(CancellationToken ct) => Result(await service.CatalogAsync(ct));
    [HttpGet("admin-catalog"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> AdminCatalog(CancellationToken ct) => Result(await service.AdminCatalogAsync(ct));
    [HttpGet("mentors"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Mentors(CancellationToken ct) => Result(await service.MentorsAsync(ct));
    /// <summary>Admin xem tổng quan lịch trống và lịch đã xếp của toàn bộ Giáo viên trong hệ thống theo tuần/khoảng ngày.</summary>
    [HttpGet("mentors/availability-overview"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> MentorAvailabilityOverview(
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        [FromQuery] string? level,
        [FromQuery] int? mentorId,
        CancellationToken ct)
        => Result(await service.AdminMentorAvailabilityOverviewAsync(fromUtc, toUtc, level, mentorId, ct));
    [HttpPost("certificates"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> CreateCertificate(SaveCourseCertificate r, CancellationToken ct) => Result(await service.SaveCertificateAsync(null, r, ct));
    [HttpPut("certificates/{id:int}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> SaveCertificate(int id, SaveCourseCertificate r, CancellationToken ct) => Result(await service.SaveCertificateAsync(id, r, ct));
    [HttpPost("certificates/{id:int}/reorder"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> ReorderCertificate(int id, ReorderCourseCatalogRequest r, CancellationToken ct) => Result(await service.ReorderCertificateAsync(id, r, ct));
    [HttpPost("levels"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> CreateLevel(SaveCourseLevel r, CancellationToken ct) => Result(await service.SaveLevelAsync(null, r, ct));
    [HttpPut("levels/{id:int}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> SaveLevel(int id, SaveCourseLevel r, CancellationToken ct) => Result(await service.SaveLevelAsync(id, r, ct));
    [HttpPost("levels/{id:int}/reorder"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> ReorderLevel(int id, ReorderCourseCatalogRequest r, CancellationToken ct) => Result(await service.ReorderLevelAsync(id, r, ct));
    [HttpGet("plans")]
    public async Task<IActionResult> Plans(CancellationToken ct) => Result(await service.PlansAsync(ct));
    [HttpPost("plans"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(SaveCoursePlan r, CancellationToken ct) => Result(await service.SavePlanAsync(null, r, ct));
    [HttpPut("plans/{id:int}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Save(int id, SaveCoursePlan r, CancellationToken ct) => Result(await service.SavePlanAsync(id, r, ct));
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => Result(await service.CoursesAsync(ct));
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Detail(int id, CancellationToken ct) => Result(await service.DetailAsync(id, ct));
    [HttpPost("purchase"), Authorize(Roles = "Learner")]
    public async Task<IActionResult> Purchase(PurchaseCourse r, CancellationToken ct) => Result(await service.PurchaseAsync(r, ct));
    [HttpPost("cohorts/{cohortId:int}/enroll"), Authorize(Roles = "Learner")]
    public async Task<IActionResult> EnrollCohort(int cohortId, EnrollCohortRequest r, CancellationToken ct)
        => Result(await service.EnrollCohortAsync(cohortId, r, ct));
    [HttpPost("{id:int}/cancel-pending-enrollment"), Authorize(Roles = "Learner")]
    public async Task<IActionResult> CancelPendingEnrollment(int id, CancellationToken ct)
        => Result(await service.CancelPendingEnrollmentAsync(id, ct));
    /// <summary>Đối soát trạng thái thanh toán đơn khóa học với PayOS (truy vấn server-to-server; redirect phía client không phải bằng chứng). Học viên: đơn của mình; Admin: mọi đơn.</summary>
    [HttpPost("{id:int}/payment/reconcile"), Authorize(Roles = "Learner,Admin")]
    public async Task<IActionResult> ReconcilePayment(int id, CancellationToken ct)
        => Result(await service.ReconcileCoursePaymentAsync(id, ct));
    [HttpPost("{id:int}/cancel-enrollment"), Authorize(Roles = "Learner,Admin")]
    public async Task<IActionResult> CancelCohortEnrollment(int id, CancelCohortEnrollmentRequest? r, CancellationToken ct)
        => Result(await service.CancelCohortEnrollmentAsync(id, r, ct));
    [ClassRecordWrite(ClassRecordSource.Enrollment, "id")]
    [HttpPost("{id:int}/sessions/{sessionId:int}/attendance"), Authorize(Roles = "Admin,Mentor")]
    public async Task<IActionResult> Attendance(int id, int sessionId, ConfirmCourseAttendance r, CancellationToken ct) => Result(await service.AttendanceAsync(id, sessionId, r, ct));
    [HttpPost("{id:int}/complete"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Complete(int id, CancellationToken ct) => Result(await service.CompleteAsync(id, ct));
    [HttpPost("{id:int}/retake"), Authorize(Roles = "Learner"), RequestSizeLimit(11000000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> RequestRetake(int id, [FromForm] DateTime examDate,
        [FromForm] DateTime resultPublishedAt, IFormFile? evidence, CancellationToken ct,
        [FromForm] string? reason = null)
        => Result(await service.RequestRetakeAsync(id, examDate, resultPublishedAt, evidence, ct, reason));
    [HttpPost("{id:int}/retake/{requestId:int}/review"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Review(int id, int requestId, ReviewCourseRetake r, CancellationToken ct)
        => Result(await service.ReviewRetakeAsync(id, requestId, r, ct));
    [HttpPost("{id:int}/retake/{requestId:int}/support-plan"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> SaveRetakeSupportPlan(int id, int requestId, SaveRetakeSupportPlan r, CancellationToken ct)
        => Result(await service.SaveRetakeSupportPlanAsync(id, requestId, r, ct));
    /// <summary>Tải hoặc xem tài liệu giới thiệu / đề cương gắn với lớp nhóm (đã kiểm tra quyền theo vai trò).</summary>
    [HttpGet("cohorts/{cohortId:int}/attachments/{index:int}"), Authorize(Roles = "Admin,Learner,Mentor")]
    public async Task<IActionResult> CohortAttachment(
        int cohortId,
        int index,
        [FromServices] IFileStorageService fileStorageService,
        [FromServices] IHttpClientFactory httpClientFactory,
        [FromQuery] bool download = false,
        CancellationToken ct = default)
    {
        var meta = await service.GetAuthorizedCohortAttachmentAsync(cohortId, index, ct);
        if (!meta.IsSuccess || meta.Result is null)
            return StatusCode(meta.StatusCode, meta);

        return await ProposalAttachmentStreamHelper.StreamAttachmentAsync(
            this, fileStorageService, httpClientFactory, meta.Result, download, ct);
    }

    /// <summary>Xem trước cấu trúc tài liệu giới thiệu / đề cương gắn với lớp nhóm.</summary>
    [HttpGet("cohorts/{cohortId:int}/attachments/{index:int}/preview"), Authorize(Roles = "Admin,Learner,Mentor")]
    public async Task<IActionResult> CohortAttachmentPreview(
        int cohortId,
        int index,
        [FromServices] IFileStorageService fileStorageService,
        [FromServices] IHttpClientFactory httpClientFactory,
        CancellationToken ct = default)
    {
        var meta = await service.GetAuthorizedCohortAttachmentAsync(cohortId, index, ct);
        if (!meta.IsSuccess || meta.Result is null)
            return StatusCode(meta.StatusCode, meta);

        return await ProposalAttachmentStreamHelper.PreviewAttachmentAsync(
            this, fileStorageService, httpClientFactory, meta.Result, ct);
    }

    /// <summary>Xem trước điều kiện thay mentor cho các buổi còn lại của lớp.</summary>
    [HttpGet("cohorts/{cohortId:int}/mentor-replacement/preview"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> PreviewMentorReplacement(int cohortId, [FromQuery] int mentorId, [FromQuery] int? fromSessionNumber, CancellationToken ct)
        => Result(await service.PreviewMentorReplacementAsync(cohortId, mentorId, fromSessionNumber, ct));
    /// <summary>Admin gửi lời mời mentor mới; mentor xác nhận trước khi thay các buổi còn lại.</summary>
    [HttpPost("cohorts/{cohortId:int}/mentor-replacement"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> ReplaceCohortMentor(int cohortId, ReplaceCohortMentorRequest r, CancellationToken ct)
        => Result(await service.ReplaceCohortMentorAsync(cohortId, r, ct));
    /// <summary>Lịch sử phân công cố vấn chính của lớp.</summary>
    [HttpGet("cohorts/{cohortId:int}/mentor-assignments"), Authorize(Roles = "Admin,Mentor")]
    public async Task<IActionResult> MentorAssignments(int cohortId, CancellationToken ct) => Result(await service.MentorAssignmentsAsync(cohortId, ct));
    /// <summary>
    /// Mentor chính của lớp (hoặc Admin) gửi yêu cầu dời toàn bộ lịch lớp chưa có học viên thêm N tuần (giữ nguyên thứ/giờ và số buổi)
    /// hoặc hủy lớp trống. Gửi lại cùng mã chống trùng trả về đúng yêu cầu cũ; mỗi lớp chỉ có một yêu cầu đang chờ.
    /// </summary>
    [ClassRecordWrite(ClassRecordSource.Cohort, "cohortId")]
    [HttpPost("cohorts/{cohortId:int}/schedule-requests"), Authorize(Roles = "Admin,Mentor")]
    public async Task<IActionResult> CreateCohortScheduleRequest(int cohortId, CreateCohortScheduleRequest r, CancellationToken ct)
        => Result(await service.CreateCohortScheduleRequestAsync(cohortId, r, ct));
    /// <summary>Lịch sử yêu cầu dời/hủy của một lớp kèm xem trước hiện tại (Admin hoặc Mentor chính của lớp).</summary>
    [HttpGet("cohorts/{cohortId:int}/schedule-requests"), Authorize(Roles = "Admin,Mentor")]
    public async Task<IActionResult> CohortScheduleRequests(int cohortId, CancellationToken ct)
        => Result(await service.CohortScheduleRequestsAsync(cohortId, ct));
    /// <summary>Hàng đợi yêu cầu dời/hủy lớp cho Admin, lọc theo trạng thái (Pending/Approved/Rejected/Withdrawn).</summary>
    [HttpGet("cohort-schedule-requests"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> CohortScheduleRequestQueue([FromQuery] string? status, CancellationToken ct)
        => Result(await service.CohortScheduleRequestQueueAsync(status, ct));
    /// <summary>
    /// Xem trước việc dời toàn bộ lớp thêm N tuần: điều kiện (mã lỗi), giao dịch chặn, giờ mới của từng buổi,
    /// báo cáo trùng lịch dạy chuẩn của Mentor và hạn đăng ký mới. Không ghi dữ liệu.
    /// </summary>
    [HttpGet("cohorts/{cohortId:int}/shift-preview"), Authorize(Roles = "Admin,Mentor")]
    public async Task<IActionResult> CohortShiftPreview(int cohortId, [FromQuery] int weeks = 1, CancellationToken ct = default)
        => Result(await service.CohortShiftPreviewAsync(cohortId, weeks, ct));
    /// <summary>Admin duyệt yêu cầu dời/hủy lớp; kiểm tra lại toàn bộ điều kiện và trùng lịch trong một giao dịch.</summary>
    [HttpPost("cohort-schedule-requests/{requestId:int}/approve"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> ApproveCohortScheduleRequest(int requestId, ApproveCohortScheduleRequest r, CancellationToken ct)
        => Result(await service.ApproveCohortScheduleRequestAsync(requestId, r, ct));
    /// <summary>Admin từ chối yêu cầu dời/hủy lớp (bắt buộc nhập lý do).</summary>
    [HttpPost("cohort-schedule-requests/{requestId:int}/reject"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> RejectCohortScheduleRequest(int requestId, RejectCohortScheduleRequest r, CancellationToken ct)
        => Result(await service.RejectCohortScheduleRequestAsync(requestId, r, ct));
    /// <summary>Người gửi rút yêu cầu dời/hủy lớp đang chờ.</summary>
    [HttpPost("cohort-schedule-requests/{requestId:int}/withdraw"), Authorize(Roles = "Admin,Mentor")]
    public async Task<IActionResult> WithdrawCohortScheduleRequest(int requestId, CancellationToken ct)
        => Result(await service.WithdrawCohortScheduleRequestAsync(requestId, ct));
    /// <summary>Giáo viên tự hủy lớp đang tuyển sinh khi chưa có học viên xác nhận và không có giữ chỗ thanh toán đang hoạt động.</summary>
    [HttpPost("cohorts/{cohortId:int}/cancel-recruiting"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> MentorCancelRecruitingCohort(int cohortId, [FromBody] CancelCohortEnrollmentRequest? request, CancellationToken ct)
        => Result(await service.MentorCancelRecruitingCohortAsync(cohortId, request, ct));
    [HttpGet("{id:int}/retake/{requestId:int}/evidence"), Authorize(Roles = "Admin,Learner")]
    public async Task<IActionResult> Evidence(int id, int requestId, [FromQuery] bool download = false, CancellationToken ct = default)
    {
        var file = await service.EvidenceAsync(id, requestId, ct);
        return ProposalAttachmentStreamHelper.StreamPrivateVerificationResult(
            this, file, $"minh-chung-thi-jlpt-{id}-{requestId}", download);
    }
    /// <summary>Học viên đánh giá cố vấn của khóa học sau khi đã có ít nhất một buổi học được ghi nhận có mặt.</summary>
    [HttpPost("{courseId:int}/mentor-reviews"), Authorize(Roles = "Learner")]
    public async Task<IActionResult> CreateCohortMentorReview(int courseId, CreateCohortMentorReviewRequest r, CancellationToken ct)
        => Result(await service.CreateCohortMentorReviewAsync(courseId, r, ct));
    /// <summary>Học viên cập nhật đánh giá cố vấn của chính mình trong khóa học.</summary>
    [HttpPut("{courseId:int}/mentor-reviews/{reviewId:int}"), Authorize(Roles = "Learner")]
    public async Task<IActionResult> UpdateCohortMentorReview(int courseId, int reviewId, UpdateCohortMentorReviewRequest r, CancellationToken ct)
        => Result(await service.UpdateCohortMentorReviewAsync(courseId, reviewId, r, ct));
    /// <summary>Danh sách đánh giá cố vấn của một khóa học (Học viên sở hữu, Admin hoặc Cố vấn tham gia giảng dạy).</summary>
    /// <summary>Lớp đã hoàn thành mà Học viên còn có thể đánh giá Giáo viên (CTA tùy chọn ở "Lớp của tôi").</summary>
    [HttpGet("mentor-review-prompts"), Authorize(Roles = "Learner")]
    public async Task<IActionResult> MentorReviewPrompts(CancellationToken ct)
        => Result(await service.MentorReviewPromptsAsync(ct));
    [HttpGet("{courseId:int}/mentor-reviews"), Authorize(Roles = "Admin,Learner,Mentor")]
    public async Task<IActionResult> CohortMentorReviews(int courseId, CancellationToken ct)
        => Result(await service.CohortMentorReviewsAsync(courseId, ct));
    /// <summary>Tổng hợp điểm trung bình, số lượt đánh giá và tối đa 20 nhận xét công khai gần nhất của cố vấn (ẩn danh tính học viên).</summary>
    [HttpGet("cohorts/{cohortId:int}/mentor-reviews"), Authorize(Roles = "Admin,Mentor")]
    public async Task<IActionResult> CohortClassMentorReviews(int cohortId, CancellationToken ct)
        => Result(await service.CohortClassMentorReviewsAsync(cohortId, ct));
    [HttpGet("mentors/{mentorId:int}/cohort-review-summary")]
    public async Task<IActionResult> MentorCohortReviewSummary(int mentorId, CancellationToken ct)
        => Result(await service.MentorCohortReviewSummaryAsync(mentorId, ct));
    /// <summary>Học viên gửi khiếu nại kèm minh chứng tùy chọn cho khóa học hoặc đơn thanh toán cần xem xét.</summary>
    [HttpPost("{courseId:int}/complaints"), Authorize(Roles = "Learner"), RequestSizeLimit(11000000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> CreateCohortComplaint(
        int courseId,
        [FromForm] string category,
        [FromForm] string message,
        [FromForm] Guid idempotencyKey,
        [FromForm] int? mentorId,
        [FromForm] bool refundReviewRequested = false,
        [FromForm] string? title = null,
        [FromForm] int? courseSessionId = null,
        IFormFile? evidence = null,
        CancellationToken ct = default)
        => Result(await service.CreateCohortComplaintAsync(courseId, category, message, mentorId, refundReviewRequested, idempotencyKey, evidence, title, courseSessionId, ct));
    /// <summary>Danh sách khiếu nại khóa học theo phạm vi người dùng (Admin: toàn bộ; Học viên: của mình; Cố vấn: nhắm tới mình, ẩn thông tin thanh toán).</summary>
    [HttpGet("complaints"), Authorize(Roles = "Admin,Learner,Mentor")]
    public async Task<IActionResult> CohortComplaints([FromQuery] string? status, CancellationToken ct)
        => Result(await service.CohortComplaintsAsync(status, ct));
    /// <summary>Chi tiết khiếu nại khóa học theo phạm vi người dùng (trả về 404 nếu ngoài phạm vi).</summary>
    [HttpGet("complaints/{id:int}"), Authorize(Roles = "Admin,Learner,Mentor")]
    public async Task<IActionResult> CohortComplaintDetail(int id, CancellationToken ct)
        => Result(await service.CohortComplaintDetailAsync(id, ct));
    /// <summary>Cố vấn được nêu trong khiếu nại gửi phản hồi (không áp dụng cho khiếu nại thanh toán/ghi danh).</summary>
    [HttpPost("complaints/{id:int}/mentor-response"), Authorize(Roles = "Mentor")]
    public async Task<IActionResult> RespondCohortComplaint(int id, RespondCohortComplaintRequest r, CancellationToken ct)
        => Result(await service.RespondCohortComplaintAsync(id, r, ct));
    /// <summary>Admin ra quyết định giải quyết hoặc từ chối khiếu nại (bắt buộc nhập nội dung quyết định).</summary>
    [HttpPost("complaints/{id:int}/decision"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> DecideCohortComplaint(int id, DecideCohortComplaintRequest r, CancellationToken ct)
        => Result(await service.DecideCohortComplaintAsync(id, r, ct));
    /// <summary>Tải tệp minh chứng riêng tư của khiếu nại khóa học (Admin hoặc Học viên sở hữu; không lưu cache).</summary>
    [HttpGet("complaints/{id:int}/evidence"), Authorize(Roles = "Admin,Learner,Mentor")]
    public async Task<IActionResult> CohortComplaintEvidence(int id, [FromQuery] bool download = false, CancellationToken ct = default)
    {
        var file = await service.CohortComplaintEvidenceAsync(id, ct);
        return ProposalAttachmentStreamHelper.StreamPrivateVerificationResult(
            this, file, $"minh-chung-khieu-nai-{id}", download);
    }
    [HttpPost("complaints/{id:int}/workflow"), Authorize(Roles = "Admin,Learner"), RequestSizeLimit(11000000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> ComplaintWorkflow(int id, [FromForm] ComplaintWorkflowRequest request, CancellationToken ct)
        => Result(await service.CohortComplaintWorkflowAsync(id, request, ct));

    [HttpGet("complaints/{id:int}/evidence/{eventId:int}"), Authorize(Roles = "Admin,Learner")]
    public async Task<IActionResult> ComplaintSupplementEvidence(int id, int eventId, [FromQuery] bool download = false, CancellationToken ct = default)
        => ProposalAttachmentStreamHelper.StreamPrivateVerificationResult(this,
            await service.CohortComplaintSupplementEvidenceAsync(id, eventId, ct), $"khieu-nai-{id}-{eventId}", download);
    /// <summary>Báo cáo tổng kết quá trình học và hoàn thành khóa học nội bộ (không phải chứng chỉ JLPT chính thức).</summary>
    [HttpGet("{courseId:int}/completion-summary"), Authorize(Roles = "Admin,Learner,Mentor")]
    public async Task<IActionResult> CourseCompletionSummary(int courseId, CancellationToken ct)
        => Result(await service.CourseCompletionSummaryAsync(courseId, ct));
}
