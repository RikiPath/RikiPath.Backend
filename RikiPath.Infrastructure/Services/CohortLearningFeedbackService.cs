using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using RikiPath.Application;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.StudyCourses;
using RikiPath.Application.Responses;
using RikiPath.Application.Services;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Infrastructure.Services;

public sealed class CohortLearningFeedbackService(AppDbContext db, IUnitOfWork uow, IClaimService claims,
    IFileStorageService storage, ISidebarCounterNotifier counters) : ICohortLearningFeedbackService
{
    private static readonly HashSet<string> Topics = ["Method", "Pace", "Content", "Materials", "Homework", "Interaction", "Schedule", "Other"];
    private IQueryable<CohortLearningFeedback> Details => db.Set<CohortLearningFeedback>()
        .Include(f => f.Course).ThenInclude(c => c.Cohort).Include(f => f.Learner).Include(f => f.CourseSession);
    private bool CanRead(CohortLearningFeedback f) => claims.GetUserClaim().Role switch {
        Role.Learner => f.LearnerId == claims.GetUserClaim().Id,
        Role.Mentor => f.Course.Cohort?.MentorId == claims.GetUserClaim().Id,
        _ => false
    };
    private static object View(CohortLearningFeedback f) => new {
        f.Id, f.CourseId, CohortId = f.Course.CohortId, f.CourseSessionId, SessionNumber = f.CourseSession?.Number, f.Topic, f.Message,
        LearnerName = (f.Learner.FirstName + " " + f.Learner.LastName).Trim(),
        HasEvidence = f.EvidenceUrl != null, f.Response, f.RespondedAtUtc, f.CreatedAtUtc, f.Revision,
        Status = f.Response is null ? "AwaitingResponse" : "Responded"
    };
    private void Queue(string key, int recipient, string title, int courseId, int cohortId, int feedbackId, bool mentor)
        => uow.AddMentorOutboxEvent(new MentorOutboxEvent {
            EventKey = key, AggregateType = "CohortLearningFeedback", AggregateId = feedbackId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            EventType = "CohortLearningNotification", EventVersion = 1,
            PayloadJson = JsonSerializer.Serialize(new { Notifications = new[] { new {
                UserId = recipient, Title = title, Message = title, Type = mentor ? "LearningFeedbackPending" : "LearningFeedbackReplied",
                LinkUrl = mentor ? $"/mentor-study-courses/{cohortId}/?section=support&feedbackId={feedbackId}" : $"/my-courses/{courseId}/?section=review&feedbackId={feedbackId}"
            } } }), CreatedAtUtc = DateTime.UtcNow, AvailableAtUtc = DateTime.UtcNow
        });

    public async Task<ApiResponse<object>> ListAsync(int cohortId, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role is not (Role.Mentor or Role.Learner)) throw new UnauthorizedAccessException();
        var rows = await Details.AsNoTracking().Where(f => f.Course.CohortId == cohortId
            && ((actor.Role == Role.Learner && f.LearnerId == actor.Id)
                || (actor.Role == Role.Mentor && f.Course.Cohort!.MentorId == actor.Id)))
            .OrderByDescending(f => f.Id).ToListAsync(ct);
        return ApiResponse<object>.Success(rows.Select(View).ToList());
    }

    public async Task<ApiResponse<object>> CreateAsync(int courseId, CreateLearningFeedbackRequest request, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Learner) throw new UnauthorizedAccessException();
        var message = request.Message?.Trim() ?? "";
        if (!Topics.Contains(request.Topic) || message.Length is < 1 or > 2000 || request.IdempotencyKey == Guid.Empty)
            return ApiResponse<object>.Fail("Chủ đề, nội dung góp ý hoặc mã chống gửi trùng không hợp lệ.");
        if (request.Evidence is { } file && (file.Length <= 0 || file.Length > 10 * 1024 * 1024
            || file.ContentType is not ("application/pdf" or "image/png" or "image/jpeg")))
            return ApiResponse<object>.Fail("Minh chứng phải là PDF/PNG/JPG tối đa 10 MB.");
        object? result = null;
        int mentorId = 0;
        try {
        await uow.ExecuteInTransactionAsync(async token => {
            await uow.StudyCourses.LockAsync(courseId, token);
            var course = await db.StudyCourses.Include(c => c.Cohort).Include(c => c.Sessions)
                .SingleOrDefaultAsync(c => c.Id == courseId && c.LearnerId == actor.Id, token);
            if (course is null) throw new UnauthorizedAccessException();
            var existing = await Details.SingleOrDefaultAsync(f => f.LearnerId == actor.Id && f.IdempotencyKey == request.IdempotencyKey, token);
            if (existing is not null) {
                if (existing.CourseId != courseId || existing.Topic != request.Topic || existing.Message != message
                    || existing.CourseSessionId != request.CourseSessionId) { result = ApiResponse<object>.Conflict("Mã gửi trùng không khớp nội dung góp ý."); return; }
                result = View(existing); return;
            }
            if (course.Cohort is null || course.Cohort.EnrollmentClosedAtUtc is null
                || course.Cohort.Status is "Draft" or "Cancelled" or "Completed"
                || course.PaymentStatus is not ("Paid" or "PartiallyRefunded")
                || course.Status is not ("Ready" or "Active"))
            { result = null; return; }
            if (request.CourseSessionId.HasValue && !course.Sessions.Any(s => s.Id == request.CourseSessionId)) return;
            var f = new CohortLearningFeedback { CourseId = courseId, LearnerId = actor.Id,
                MentorId = course.Cohort.MentorId, CourseSessionId = request.CourseSessionId,
                Topic = request.Topic, Message = message, IdempotencyKey = request.IdempotencyKey, CreatedAtUtc = DateTime.UtcNow };
            if (request.Evidence is { } evidence) {
                await using var stream = evidence.OpenReadStream();
                f.EvidenceUrl = (await storage.UploadPrivateVerificationAsync(stream, evidence.ContentType, actor.Id, token)).Url;
            }
            db.Add(f);
            await db.SaveChangesAsync(token);
            mentorId = course.Cohort.MentorId;
            Queue($"learning-feedback:{f.Id}:created", mentorId, "Bạn có góp ý mới từ học viên", courseId, course.Cohort.Id, f.Id, true);
            await db.SaveChangesAsync(token);
            var saved = await Details.SingleAsync(x => x.Id == f.Id, token);
            result = View(saved);
        }, ct);
        } catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) {
            return ApiResponse<object>.Conflict("Yêu cầu đã được ghi nhận hoặc mã gửi trùng đang được dùng. Vui lòng tải lại.");
        }
        if (result is ApiResponse<object> conflict) return conflict;
        if (mentorId > 0) await counters.NotifyUsersAsync([mentorId], "learning_feedback", ct);
        return result is null ? ApiResponse<object>.Conflict("Lớp chưa mở hoặc buổi học liên quan không hợp lệ.") : ApiResponse<object>.Success(result);
    }

    public async Task<ApiResponse<object>> ReplyAsync(int id, LearningFeedbackReplyRequest request, CancellationToken ct)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor) throw new UnauthorizedAccessException();
        var response = request.Response?.Trim() ?? "";
        if (response.Length is < 1 or > 2000) return ApiResponse<object>.Fail("Phản hồi từ 1 đến 2000 ký tự.");
        object? result = null;
        ApiResponse<object>? blocked = null;
        int recipient = 0;
        try {
            await uow.ExecuteInTransactionAsync(async token => {
                var f = await Details.SingleOrDefaultAsync(f => f.Id == id, token);
                if (f is null || !CanRead(f)) throw new UnauthorizedAccessException();
                if (f.Course.Cohort?.Status == "Completed")
                {
                    blocked = ApiResponse<object>.Fail(ClassRecordLock.Message, HttpStatusCode.Conflict, ClassRecordLock.ErrorCode);
                    return;
                }
                if (f.Response == response) { result = View(f); return; }
                if (f.Response is not null || f.Revision != request.ExpectedRevision) return;
                f.Response = response; f.RespondedById = actor.Id; f.RespondedAtUtc = DateTime.UtcNow; f.Revision++;
                recipient = f.LearnerId;
                Queue($"learning-feedback:{f.Id}:replied", recipient, "Giáo viên đã phản hồi góp ý của bạn", f.CourseId, f.Course.CohortId!.Value, f.Id, false);
                await db.SaveChangesAsync(token); result = View(f);
            }, ct);
        } catch (DbUpdateConcurrencyException) { return ApiResponse<object>.Conflict("Góp ý vừa thay đổi; vui lòng tải lại."); }
        if (blocked is not null) return blocked;
        if (recipient > 0) await counters.NotifyUsersAsync([recipient, actor.Id], "learning_feedback", ct);
        return result is null ? ApiResponse<object>.Conflict("Góp ý đã được phản hồi hoặc vừa thay đổi.") : ApiResponse<object>.Success(result);
    }

    public async Task<PrivateVerificationReadResult?> EvidenceAsync(int id, CancellationToken ct)
    {
        var f = await Details.AsNoTracking().SingleOrDefaultAsync(f => f.Id == id, ct);
        return f is not null && CanRead(f) && f.EvidenceUrl is not null
            ? await storage.OpenPrivateVerificationAsync(f.EvidenceUrl, ct) : null;
    }
}
