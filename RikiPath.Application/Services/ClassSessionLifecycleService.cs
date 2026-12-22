using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Common;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed class ClassSessionLifecycleService(IUnitOfWork uow, IClaimService claims,
    ICohortEnrollmentDeadlineService deadlines,
    ICohortSessionLearningMaterialsService learningMaterials,
    ISidebarCounterNotifier? counters = null) : IClassSessionLifecycleService
{
    private sealed class LifecycleConflict(
        string message,
        HttpStatusCode statusCode = HttpStatusCode.Conflict,
        string? errorCode = null) : Exception(message)
    {
        public HttpStatusCode StatusCode { get; } = statusCode;
        public string? ErrorCode { get; } = errorCode;
    }

    private const int MaxMissingRecordingReasonLength = 500;
    private static bool Paid(StudyCourse c) => c.PaymentStatus is "Paid" or "PartiallyRefunded"
        && c.Status is "Ready" or "Active" or "Completed";

    public async Task<ApiResponse<object>> CloseEnrollmentAsync(int cohortId, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor) throw new UnauthorizedAccessException();
        var result = await deadlines.CloseEarlyAsync(cohortId, actor.Id, ct);
        if (result.Processed)
            return ApiResponse<object>.Success(result);

        return result.Outcome switch
        {
            "DeferredActiveHolds" => ApiResponse<object>.Fail(
                "Đang có học viên giữ chỗ chờ thanh toán; vui lòng thử chốt tuyển sinh lại sau vài phút khi giao dịch hoàn tất hoặc hết hạn.",
                HttpStatusCode.Conflict,
                "COHORT_ACTIVE_HOLDS"),
            "ConfirmedLearnerRequired" => ApiResponse<object>.Fail(
                "Cần ít nhất 1 học viên đã xác nhận thanh toán mới có thể đóng tuyển sinh sớm.",
                HttpStatusCode.Conflict,
                "COHORT_CONFIRMED_LEARNER_REQUIRED"),
            _ => ApiResponse<object>.Fail(result.Outcome, HttpStatusCode.Conflict)
        };
    }

    public Task<ApiResponse<object>> StartFromMeetingAsync(int cohortId, int sessionId, int mentorUserId, CancellationToken ct)
        => TransitionAsync(cohortId, sessionId, start: true, actorId: mentorUserId, ct: ct);

    public Task<ApiResponse<object>> EndAsync(
        int cohortId, int sessionId, CancellationToken ct, string? missingRecordingReason = null)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor) throw new UnauthorizedAccessException();
        var normalizedReason = missingRecordingReason?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedReason)) normalizedReason = null;
        if (missingRecordingReason?.Any(char.IsControl) == true
            || normalizedReason is { Length: > MaxMissingRecordingReasonLength })
            return Task.FromResult(ApiResponse<object>.Fail(
                "Lý do chưa ghi hình phải tối đa 500 ký tự và không chứa ký tự điều khiển.",
                HttpStatusCode.BadRequest,
                "MISSING_RECORDING_REASON_INVALID"));

        return TransitionAsync(cohortId, sessionId, start: false, actorId: actor.Id, ct: ct,
            missingRecordingReason: normalizedReason);
    }

    // Kết quả đã ghi nhận (kể cả trạng thái cũ Vắng có phép / dữ liệu lịch sử "Completed") — không đánh đồng "Scheduled" với Vắng mặt.
    internal static bool IsMarkedStatus(string? status) => status is "Present" or "Absent" or "ExcusedAbsent" or "Completed";

    private static bool HasMarkedResult(StudyCourse enrollment, int availabilityId)
        => enrollment.Sessions.Any(s => s.AvailabilityId == availabilityId && IsMarkedStatus(s.Status));

    private static string AttendanceLabel(string? status) => status switch
    {
        "Present" => "Có mặt",
        "Absent" => "Vắng mặt",
        "ExcusedAbsent" => "Vắng có phép",
        "Scheduled" or null => "Chưa điểm danh",
        { } other => other
    };

    public async Task<ApiResponse<object>> SaveAttendanceAsync(int cohortId, int sessionId,
        RikiPath.Application.Requests.StudyCourses.SaveClassAttendance request, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor) throw new UnauthorizedAccessException();
        var items = request?.Items ?? [];
        if (items.Count == 0)
            return ApiResponse<object>.Fail("Chưa chọn kết quả điểm danh nào.", HttpStatusCode.BadRequest);
        // "Scheduled" = clear a result back to "Chưa điểm danh" (live session only, never for locked results).
        if (items.Any(i => i is null || i.Status is not ("Present" or "Absent" or "Scheduled")))
            return ApiResponse<object>.Fail("Trạng thái điểm danh không hợp lệ.", HttpStatusCode.BadRequest);
        if (items.Select(i => i.CourseId).Distinct().Count() != items.Count)
            return ApiResponse<object>.Fail("Danh sách điểm danh có học viên bị trùng.", HttpStatusCode.BadRequest);

        object? result = null;
        List<int> recipients = [];
        try
        {
            await uow.ExecuteInTransactionAsync(async token =>
            {
                // Cùng khóa lớp với Kết thúc buổi học để tránh ghi điểm danh song song với thao tác chốt.
                await uow.StudyCourses.LockCohortAsync(cohortId, token);
                var cohort = await uow.StudyCohorts.Query()
                    .Include(c => c.Sessions).ThenInclude(s => s.Availability)
                    .Include(c => c.Enrollments).ThenInclude(e => e.Sessions)
                    .AsSplitQuery().SingleOrDefaultAsync(c => c.Id == cohortId, token);
                if (cohort is null) throw new LifecycleConflict("Không tìm thấy lớp học.");
                if (cohort.Status == "Completed") throw new LifecycleConflict(ClassRecordLock.Message);
                var session = cohort.Sessions.SingleOrDefault(s => s.Id == sessionId);
                if (session is null) throw new LifecycleConflict("Buổi học không hợp lệ.");
                // Mentor thực dạy của khung giờ chịu trách nhiệm điểm danh (giữ đúng sau khi thay Giáo viên).
                if (session.Availability.MentorId != actor.Id) throw new UnauthorizedAccessException();
                if (cohort.Status is "Draft" or "Cancelled" || !cohort.EnrollmentClosedAtUtc.HasValue)
                    throw new LifecycleConflict("Lớp học chưa được chốt.");
                if (session.Availability.IsDeleted || !session.Availability.IsApproved || session.Availability.RejectedAt.HasValue
                    || session.Status is "Cancelled" or "Rescheduled")
                    throw new LifecycleConflict("Buổi học đã hủy hoặc đã đổi lịch; chỉ điểm danh tại buổi học thay thế hợp lệ.");
                var supplement = session.Status == "Completed";
                if (session.Status != "InProgress" && !supplement)
                    throw new LifecycleConflict("Chỉ được điểm danh khi buổi học đang diễn ra.");

                var now = DateTime.UtcNow;
                var sessionStart = session.ActualStartedAtUtc ?? session.Availability.StartTime;
                var changed = 0;
                foreach (var item in items)
                {
                    var enrollment = cohort.Enrollments.SingleOrDefault(e => e.Id == item.CourseId);
                    var eligible = enrollment is not null
                        && ((Paid(enrollment))
                            || (enrollment.Status == "Transferred" && enrollment.TransferredAtUtc.HasValue
                                && sessionStart < enrollment.TransferredAtUtc));
                    if (!eligible) throw new LifecycleConflict("Học viên không thuộc danh sách ghi danh hợp lệ của lớp.");
                    var learnerSession = enrollment!.Sessions
                        .Where(s => s.AvailabilityId == session.AvailabilityId)
                        .OrderByDescending(s => s.Attempt).FirstOrDefault();
                    if (learnerSession is null) throw new LifecycleConflict("Học viên không có buổi học này trong lịch chính thức.");
                    var previous = learnerSession.Status;
                    if (previous == item.Status) continue;
                    if (supplement)
                    {
                        if (previous != "Scheduled")
                            throw new LifecycleConflict("Kết quả điểm danh đã được chốt; vui lòng gửi yêu cầu điều chỉnh để Quản trị viên đối soát.");
                        if (item.Status == "Scheduled")
                            throw new LifecycleConflict("Điểm danh bổ sung cần chọn Có mặt hoặc Vắng mặt.");
                    }
                    else if (previous is not ("Scheduled" or "Present" or "Absent"))
                    {
                        throw new LifecycleConflict("Kết quả điểm danh của học viên này đã được ghi nhận theo quy trình cũ và không thể thay đổi.");
                    }
                    learnerSession.Status = item.Status;
                    var cleared = item.Status == "Scheduled";
                    // Clearing removes the confirmation (no fake timestamp); the audit entry keeps the history.
                    learnerSession.ConfirmedById = cleared ? null : actor.Id;
                    learnerSession.ConfirmedAt = cleared ? null : now;
                    enrollment.Audit.Add(new CourseAuditEntry
                    {
                        CourseId = enrollment.Id, ActorId = actor.Id, At = now,
                        Action = supplement ? "AttendanceSupplemented" : "Attendance",
                        Detail = supplement
                            ? $"Buổi {learnerSession.Number} (lần {learnerSession.Attempt}): bổ sung {AttendanceLabel(item.Status)}; khóa ngay sau khi lưu."
                            : $"Buổi {learnerSession.Number} (lần {learnerSession.Attempt}): {AttendanceLabel(previous)} → {AttendanceLabel(item.Status)}."
                    });
                    changed++;
                }
                if (changed > 0) cohort.Revision++;
                var pending = cohort.Enrollments.Where(Paid).Count(e => !HasMarkedResult(e, session.AvailabilityId));
                recipients = cohort.Enrollments.Where(e => items.Any(i => i.CourseId == e.Id)).Select(e => e.LearnerId)
                    .Append(actor.Id).Distinct().ToList();
                await uow.SaveChangesAsync(token);
                result = new { SessionId = session.Id, session.Status, Saved = changed, PendingAttendanceCount = pending, Supplement = supplement };
            }, ct);
            if (counters is not null && recipients.Count > 0)
            {
                await counters.NotifyUsersAsync(recipients, "cohort_attendance_marked", ct);
                await counters.NotifyAdminsAsync("cohort_attendance_marked", ct);
            }
            return ApiResponse<object>.Success(result!);
        }
        catch (LifecycleConflict ex) { return ApiResponse<object>.Fail(ex.Message, HttpStatusCode.Conflict); }
    }

    private static RikiPath.Application.Responses.MentorMeetings.ClassSessionEndResult BuildEndResult(
        StudyCohort cohort, StudyCohortSession session, int pending, bool alreadyCompleted, StudyCohortSession? next = null)
    {
        var required = ClassSessionOpening.RequiredInOrder(cohort);
        next ??= required.FirstOrDefault(s => s.Status == "InProgress");
        return new(session.Id, session.Status, session.ActualStartedAtUtc, session.ActualEndedAtUtc, pending,
            cohort.Id, session.Number, session.Availability.RoomId, next?.Id, next?.Number,
            cohort.Status == "Completed", required.Count(s => s.Status == "Completed"), required.Count, alreadyCompleted);
    }

    private async Task<ApiResponse<object>> TransitionAsync(
        int cohortId,
        int sessionId,
        bool start,
        int actorId,
        CancellationToken ct,
        string? missingRecordingReason = null)
    {
        object? result = null;
        List<int> recipients = [];
        var pendingAttendance = 0;
        StudyCohortSession? nextOpened = null;
        try
        {
            await uow.ExecuteInTransactionAsync(async token =>
            {
                nextOpened = null;
                await uow.StudyCourses.LockCohortAsync(cohortId, token);
                var cohort = await uow.StudyCohorts.Query()
                    .Include(c => c.Sessions).ThenInclude(s => s.Availability)
                    .Include(c => c.Enrollments).ThenInclude(e => e.Sessions)
                    .AsSplitQuery().SingleOrDefaultAsync(c => c.Id == cohortId, token);
                if (cohort is null) throw new LifecycleConflict("Không tìm thấy lớp học.");
                var session = cohort.Sessions.SingleOrDefault(s => s.Id == sessionId);
                if (session is null || session.Availability is null)
                    throw new LifecycleConflict("Buổi học không hợp lệ.");
                // Mentor thực dạy của buổi (kể cả Giáo viên dạy thay 1 buổi) có quyền bắt đầu và kết thúc buổi đó.
                if (session.Availability.MentorId != actorId) throw new UnauthorizedAccessException();
                await uow.StudyCourses.LockScheduleAsync(actorId, actorId, token);
                if (cohort.Status is "Draft" or "Cancelled" || !cohort.EnrollmentClosedAtUtc.HasValue)
                    throw new LifecycleConflict("Lớp học chưa được chốt.");
                var roster = cohort.Enrollments.Where(Paid).ToList();
                if (roster.Count == 0) throw new LifecycleConflict("Lớp chưa có ghi danh hợp lệ.");
                if (session.Availability.IsDeleted || !session.Availability.IsApproved
                    || session.Availability.RejectedAt.HasValue || session.Status is "Cancelled" or "Rescheduled")
                    throw new LifecycleConflict("Buổi học không hợp lệ.");
                if (start)
                {
                    // Joining the room never opens or completes anything by itself: the session is opened by the system
                    // (enrollment close / previous session end). The first real Mentor connection only records the actual
                    // teaching start time used for audit/KPI — opening a session does not imply teaching happened.
                    if (cohort.Status == "Completed" || session.Status == "Completed")
                        throw new LifecycleConflict("Buổi học đã hoàn thành.");
                    if (session.Status == "InProgress" && session.ActualStartedAtUtc.HasValue)
                    {
                        // Re-join / reconnect: teaching start already recorded.
                        result = new { session.Id, session.Status };
                        return;
                    }
                    if (!await learningMaterials.HasPreparedAsync(cohortId, sessionId, token))
                        throw new LifecycleConflict("Giáo viên cần chọn bài học trước khi bắt đầu buổi học.");
                    if (session.Status != "InProgress")
                    {
                        // Legacy data (class closed before auto-open existed): open through the shared rule, never out of order.
                        var opened = ClassSessionOpening.OpenNextSession(cohort);
                        if (opened is null || opened.Id != session.Id)
                            throw new LifecycleConflict("Buổi học chưa được mở.");
                    }
                    // Teaching-conflict guard: the Mentor cannot be actually teaching another class right now.
                    if (await uow.StudyCohorts.Query().AnyAsync(c => c.Sessions.Any(s => s.Id != session.Id
                        && s.Status == "InProgress" && s.ActualStartedAtUtc != null && s.Availability.MentorId == actorId), token))
                        throw new LifecycleConflict("Giáo viên đang giảng dạy một buổi học khác.");
                    session.ActualStartedAtUtc = DateTime.UtcNow;
                }
                else
                {
                    if (session.Status == "Completed")
                    {
                        // Idempotent: a second (or concurrent, serialized by the class lock) end request changes nothing.
                        result = BuildEndResult(cohort, session, 0, alreadyCompleted: true);
                        return;
                    }
                    if (session.Status != "InProgress")
                        throw new LifecycleConflict("Buổi học chưa được mở.");
                    if (!session.HasRecording && missingRecordingReason is null)
                        throw new LifecycleConflict(
                            "Cần ghi rõ lý do kết thúc buổi học khi chưa có bản ghi.",
                            HttpStatusCode.BadRequest,
                            "MISSING_RECORDING_REASON_REQUIRED");
                    // Buổi cuối cùng sẽ khóa vĩnh viễn hồ sơ lớp (Completed) -> bắt buộc chốt đủ điểm danh
                    // toàn bộ các buổi hợp lệ trước khi kết thúc buổi cuối để không khóa điểm danh bổ sung & quyền xét ôn lại JLPT.
                    var required = ClassSessionOpening.RequiredInOrder(cohort);
                    var isFinalRequiredSession = required.Count > 0 && required.All(s => s.Id == session.Id || s.Status == "Completed");
                    if (isFinalRequiredSession)
                    {
                        var incompleteSessions = required
                            .Select(s => new
                            {
                                s.Number,
                                Pending = roster.Count(c =>
                                    c.Sessions.Any(cs => cs.AvailabilityId == s.AvailabilityId)
                                    && !HasMarkedResult(c, s.AvailabilityId))
                            })
                            .Where(x => x.Pending > 0)
                            .ToList();
                        if (incompleteSessions.Count > 0)
                        {
                            var detail = string.Join(", ", incompleteSessions.Select(x => $"buổi {x.Number} ({x.Pending} học viên)"));
                            throw new LifecycleConflict(
                                $"Chưa thể kết thúc buổi học cuối và chốt hoàn thành lớp vì còn học viên chưa điểm danh: {detail}. Vui lòng hoàn tất điểm danh trước khi kết thúc buổi cuối.");
                        }
                    }
                    // Kết thúc buổi tự động chốt toàn bộ kết quả đã lưu (khóa theo ActualEndedAtUtc).
                    // Với các buổi chưa phải buổi cuối, học viên chưa có kết quả giữ "Chưa điểm danh" — không tự gán Vắng mặt — và Mentor được bổ sung sau.
                    pendingAttendance = roster.Count(c =>
                        c.Sessions.Any(cs => cs.AvailabilityId == session.AvailabilityId)
                        && !HasMarkedResult(c, session.AvailabilityId));
                    session.MissingRecordingReason = session.HasRecording ? null : missingRecordingReason;
                    session.Status = "Completed";
                    session.ActualEndedAtUtc = DateTime.UtcNow;
                    if (required.Count > 0 && required.All(s => s.Status == "Completed"))
                    {
                        cohort.Status = "Completed";
                        foreach (var enrollment in roster)
                        {
                            enrollment.Status = "Completed";
                            enrollment.CompletedAt = session.ActualEndedAtUtc;
                            enrollment.Audit.Add(new CourseAuditEntry { CourseId = enrollment.Id, Action = "Completed",
                                Detail = "Hoàn thành đầy đủ buổi học của lớp; mở quyền đánh giá Giáo viên theo điều kiện tham gia.", At = DateTime.UtcNow });
                        }
                    }
                    else
                    {
                        // Auto-open the next valid required session (in order; at most one open per class).
                        nextOpened = ClassSessionOpening.OpenNextSession(cohort);
                    }
                }
                cohort.Revision++;
                var completedNotificationRecipients = roster.Select(c => c.LearnerId).Append(cohort.MentorId).Distinct().ToList();
                recipients = completedNotificationRecipients.Append(session.Availability.MentorId).Distinct().ToList();
                if (!start && cohort.Status == "Completed")
                {
                    // Notify once for the completed course, not for each started/completed session.
                    uow.AddMentorOutboxEvent(new MentorOutboxEvent
                    {
                        EventKey = $"class-session:{session.Id}:CohortCompleted", AggregateType = "StudyCohort",
                        AggregateId = cohort.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        EventType = "CohortLearningNotification", EventVersion = 1,
                        PayloadJson = JsonSerializer.Serialize(new { Notifications = completedNotificationRecipients.Select(id => new {
                            UserId = id, Title = "Khóa học đã hoàn thành",
                            Message = id == cohort.MentorId
                                ? $"{NotificationDisplayNormalizer.ClassSubject(cohort.Name)} đã hoàn thành toàn bộ buổi học."
                                : $"{NotificationDisplayNormalizer.ClassSubject(cohort.Name)} đã hoàn thành toàn bộ buổi học; bạn có thể làm bài đánh giá cuối khóa và đánh giá Giáo viên.",
                            Type = "CohortCompleted",
                            LinkUrl = id == cohort.MentorId ? $"/mentor-study-courses/{cohort.Id}/" : $"/my-courses/{roster.First(c => c.LearnerId == id).Id}/?section=competency&tab=progress"
                        }) }), CreatedAtUtc = DateTime.UtcNow, AvailableAtUtc = DateTime.UtcNow
                    });
                }
                if (!start && pendingAttendance > 0)
                {
                    // Một công việc duy nhất cho mỗi buổi (EventKey unique); actionable count tự hết khi bổ sung đủ.
                    uow.AddMentorOutboxEvent(new MentorOutboxEvent
                    {
                        EventKey = $"class-session:{session.Id}:AttendancePending", AggregateType = "StudyCohort",
                        AggregateId = cohort.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        EventType = "CohortLearningNotification", EventVersion = 1,
                        PayloadJson = JsonSerializer.Serialize(new { Notifications = new[] { new {
                            UserId = session.Availability.MentorId, Title = "Chưa hoàn tất điểm danh",
                            Message = $"{NotificationDisplayNormalizer.ClassSubject(cohort.Name)} — buổi {session.Number} còn {pendingAttendance} học viên chưa được điểm danh.",
                            Type = "AttendancePending",
                            LinkUrl = $"/mentor-study-courses/{cohort.Id}/?section=attendance&session={session.Number}"
                        } } }), CreatedAtUtc = DateTime.UtcNow, AvailableAtUtc = DateTime.UtcNow
                    });
                }
                await uow.SaveChangesAsync(token);
                result = start
                    ? new { session.Id, session.Status, session.ActualStartedAtUtc, session.ActualEndedAtUtc }
                    : BuildEndResult(cohort, session, pendingAttendance, alreadyCompleted: false, nextOpened);
            }, ct);
            if (counters is not null && recipients.Count > 0)
            {
                await counters.NotifyUsersAsync(recipients, "class_session_lifecycle", ct);
                await counters.NotifyAdminsAsync("class_session_lifecycle", ct);
            }
            return ApiResponse<object>.Success(result!);
        }
        catch (LifecycleConflict ex) { return ApiResponse<object>.Fail(ex.Message, ex.StatusCode, ex.ErrorCode); }
    }
}
