using System.Net;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.StudyCourses;
using RikiPath.Application.Responses;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed partial class StudyCourseService
{
    public Task<ApiResponse<object>> CohortComplaintWorkflowAsync(int complaintId, ComplaintWorkflowRequest request, CancellationToken ct) => Run(async () =>
    {
        var actor = Actor;
        var message = request.Message?.Trim() ?? "";
        Rule(message.Length <= 2000, "COMPLAINT_MESSAGE_TOO_LONG", "Nội dung tối đa 2000 ký tự.");
        if (request.Evidence is { } file)
            Rule(request.Action == "Supplement" && file.Length > 0 && file.Length <= 10 * 1024 * 1024
                && file.ContentType is "application/pdf" or "image/png" or "image/jpeg",
                "COMPLAINT_EVIDENCE_INVALID", "Minh chứng phải là PDF/PNG/JPG tối đa 10 MB.");
        object result = new { };
        List<int> notifyIds = [];
        await uow.ExecuteInTransactionAsync(async token => {
            var item = await ComplaintDetails.Include(c => c.Course).ThenInclude(c => c.Sessions).ThenInclude(s => s.Availability)
                .SingleOrDefaultAsync(c => c.Id == complaintId, token);
            Rule(item is not null, "COMPLAINT_NOT_FOUND", "Không tìm thấy khiếu nại.", HttpStatusCode.NotFound);
            Rule(actor.Role == Role.Admin || (actor.Role == Role.Learner && item!.LearnerId == actor.Id),
                "COMPLAINT_FORBIDDEN", "Bạn không có quyền xử lý khiếu nại này.", HttpStatusCode.Forbidden);
            Rule(item!.Revision == request.ExpectedRevision, "COMPLAINT_STALE", "Khiếu nại vừa thay đổi; vui lòng tải lại.", HttpStatusCode.Conflict);
            Rule(item.Status is CohortComplaint.Open or CohortComplaint.UnderReview or CohortComplaint.NeedsInformation,
                "COMPLAINT_ALREADY_DECIDED", "Khiếu nại đã kết thúc.", HttpStatusCode.Conflict);
            var notificationTitle = "Khiếu nại đã được cập nhật";
            switch (request.Action)
            {
                case "Accept":
                    Admin(); Rule(item.Status == CohortComplaint.Open, "COMPLAINT_ALREADY_ACCEPTED", "Khiếu nại đã được tiếp nhận.", HttpStatusCode.Conflict);
                    item.Status = CohortComplaint.UnderReview;
                    notificationTitle = "Khiếu nại của bạn đã được tiếp nhận"; notifyIds.Add(item.LearnerId); break;
                case "RequestInformation":
                    Admin(); Rule(message.Length > 0, "COMPLAINT_MESSAGE_REQUIRED", "Nhập thông tin cần bổ sung.");
                    item.Status = CohortComplaint.NeedsInformation;
                    notificationTitle = "Khiếu nại cần bổ sung thông tin"; notifyIds.Add(item.LearnerId); break;
                case "RequestMentorResponse":
                    Admin(); Rule(message.Length > 0, "COMPLAINT_MESSAGE_REQUIRED", "Nhập nội dung được phép chia sẻ với Giáo viên.");
                    item.MentorId ??= item.Course.MentorId ?? item.Cohort?.MentorId;
                    Rule(item.MentorId.HasValue && InvolvedMentorIdsOf(item.Course).Contains(item.MentorId.Value)
                        && item.Category != CohortComplaint.CategoryPaymentEnrollment && !item.RefundReviewRequested,
                        "COMPLAINT_MENTOR_RESPONSE_NOT_ALLOWED", "Khiếu nại này không có yêu cầu giải trình phù hợp.");
                    item.MentorDisclosure = message; item.MentorAccessGrantedAtUtc = DateTime.UtcNow;
                    item.MentorEvidenceAllowed = request.ShareEvidence;
                    item.MentorResponse = null; item.MentorRespondedAtUtc = null;
                    item.Status = CohortComplaint.UnderReview;
                    notificationTitle = "Quản trị viên yêu cầu giải trình khiếu nại"; notifyIds.Add(item.MentorId!.Value); break;
                case "Supplement":
                    Rule(actor.Role == Role.Learner && item.LearnerId == actor.Id && item.Status == CohortComplaint.NeedsInformation,
                        "COMPLAINT_SUPPLEMENT_NOT_ALLOWED", "Chỉ bổ sung khi Quản trị viên yêu cầu.", HttpStatusCode.Forbidden);
                    Rule(message.Length > 0, "COMPLAINT_MESSAGE_REQUIRED", "Nhập thông tin bổ sung.");
                    item.Status = CohortComplaint.UnderReview;
                    notificationTitle = "Học viên đã bổ sung thông tin khiếu nại"; break;
                case "Withdraw":
                    Rule(actor.Role == Role.Learner && item.LearnerId == actor.Id, "COMPLAINT_FORBIDDEN", "Bạn chỉ được rút khiếu nại của mình.", HttpStatusCode.Forbidden);
                    item.Status = CohortComplaint.Withdrawn;
                    notificationTitle = "Học viên đã rút khiếu nại"; break;
                default: Rule(false, "COMPLAINT_ACTION_INVALID", "Thao tác không hợp lệ."); break;
            }
            item.Revision++;
            AddComplaintEvent(item, actor.Id, actor.Role, request.Action == "RequestMentorResponse" ? "MentorRequested" : request.Action, message);
            if (request.Evidence is { } evidence) {
                await using var stream = evidence.OpenReadStream();
                item.History.Last().EvidenceUrl = (await storage.UploadPrivateVerificationAsync(stream, evidence.ContentType, actor.Id, token)).Url;
            }
            if (actor.Role == Role.Learner)
                notifyIds = await uow.UserAccounts.Query().Where(u => u.Role == Role.Admin && !u.IsDeleted).Select(u => u.Id).ToListAsync(token);
            var notificationType = request.Action switch {
                "RequestInformation" => "CohortComplaintInformationRequested",
                "RequestMentorResponse" => "CohortComplaintMentorRequested",
                _ => actor.Role == Role.Learner ? "CohortComplaint" : "CohortComplaintUpdate"
            };
            QueueNotifications($"cohort-complaint:{item.Id}:workflow:{item.Revision}", "CohortComplaint", item.Id.ToString(),
                notifyIds.Select(id => (id, notificationTitle, notificationTitle, notificationType,
                    (string?)(actor.Role == Role.Learner ? $"/admin/study-courses?complaintId={item.Id}" :
                        id == item.LearnerId ? $"/my-courses/{item.CourseId}/?section=support&complaintId={item.Id}" : $"/mentor-study-courses/{item.CohortId}/?section=support&complaintId={item.Id}"))));
            await uow.SaveChangesAsync(token);
            result = ComplaintView(item, actor.Role);
        }, ct);
        await NotifyAdminsCounterAsync("cohort_complaint_updated", ct);
        await NotifyUsersCounterAsync(notifyIds.Append(actor.Id), "cohort_complaint_updated", ct);
        return result;
    });

    public async Task<PrivateVerificationReadResult?> CohortComplaintSupplementEvidenceAsync(int complaintId, int eventId, CancellationToken ct)
    {
        var item = await ComplaintDetails.AsNoTracking().SingleOrDefaultAsync(c => c.Id == complaintId, ct);
        if (item is null || (Actor.Role != Role.Admin && !(Actor.Role == Role.Learner && item.LearnerId == Actor.Id))) return null;
        var evidence = item.History.SingleOrDefault(h => h.Id == eventId)?.EvidenceUrl;
        return evidence is null ? null : await storage.OpenPrivateVerificationAsync(evidence, ct);
    }
}
