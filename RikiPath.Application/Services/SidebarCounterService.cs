using System.Net;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Helpers;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Sidebar;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

/// <summary>
/// Centralized, role-aware sidebar action/due counter service backed by live DB aggregations.
/// Every EF query executes sequentially on the scoped UnitOfWork DbContext and enforces strict RBAC
/// and ownership filtering from <see cref="IClaimService"/>.
/// </summary>
public sealed class SidebarCounterService(
    IUnitOfWork unitOfWork,
    IClaimService claimService) : ISidebarCounterService
{
    private static long lastServerVersionMs;

    private static long NextServerVersionMs()
    {
        while (true)
        {
            var previous = Interlocked.Read(ref lastServerVersionMs);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var next = Math.Max(nowMs, previous + 1);
            if (Interlocked.CompareExchange(ref lastServerVersionMs, next, previous) == previous)
                return next;
        }
    }

    public async Task<ApiResponse<SidebarCountersResponse>> GetMyCountersAsync(
        CancellationToken cancellationToken = default)
    {
        var actor = claimService.GetUserClaim();
        return await GetForUserAsync(actor.Id, actor.Role, cancellationToken);
    }

    public async Task<ApiResponse<SidebarCountersResponse>> GetForUserAsync(
        int userId, Role role, CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
            return ApiResponse<SidebarCountersResponse>.Fail("Phiên đăng nhập không hợp lệ.", HttpStatusCode.Unauthorized);

        var userExists = await unitOfWork.UserAccounts.Query()
            .AsNoTracking()
            .AnyAsync(u => u.Id == userId && !u.IsDeleted && u.Role == role, cancellationToken);
        if (!userExists)
            return ApiResponse<SidebarCountersResponse>.Fail("Tài khoản không còn hiệu lực hoặc vai trò đã thay đổi.", HttpStatusCode.Unauthorized);

        var utcNow = DateTime.UtcNow;
        var response = new SidebarCountersResponse
        {
            Role = role.ToString(),
            UpdatedAtUtc = utcNow,
            ServerVersionMs = NextServerVersionMs(),
            Counters = [],
        };

        // Execute queries sequentially: IUnitOfWork repositories share one scoped DbContext.
        switch (role)
        {
            case Role.Learner:
                await PopulateLearnerCountersAsync(userId, utcNow, response, cancellationToken);
                break;

            case Role.Mentor:
                await PopulateMentorCountersAsync(userId, utcNow, response, cancellationToken);
                break;

            case Role.Admin:
                await PopulateAdminCountersAsync(utcNow, response, cancellationToken);
                break;

            case Role.ContentAuthor:
                await PopulateContentAuthorCountersAsync(userId, response, cancellationToken);
                break;

            default:
                return ApiResponse<SidebarCountersResponse>.Fail("Vai trò không được hỗ trợ.", HttpStatusCode.Forbidden);
        }

        return ApiResponse<SidebarCountersResponse>.Success(response);
    }

    private async Task PopulateLearnerCountersAsync(
        int userId,
        DateTime utcNow,
        SidebarCountersResponse response,
        CancellationToken ct)
    {
        var pref = await unitOfWork.UserSrsPreferences.Query()
            .AsNoTracking()
            .Where(p => p.UserId == userId && !p.IsDeleted)
            .Select(p => new { p.DailyNewLimit, p.TimezoneId })
            .FirstOrDefaultAsync(ct);

        var dailyNewLimit = pref?.DailyNewLimit ?? 20;
        var timezoneId = string.IsNullOrWhiteSpace(pref?.TimezoneId) ? "Asia/Ho_Chi_Minh" : pref!.TimezoneId;
        var studyToday = SrsSchedulingHelper.GetStudyDateInZone(utcNow, timezoneId);
        var historyWindowStartUtc = studyToday.AddDays(-1);

        var recentNewReviewTimes = await unitOfWork.ReviewHistories.Query()
            .AsNoTracking()
            .Where(h => h.ReviewCard.UserId == userId
                && !h.IsDeleted
                && h.PreviousState == SrsLearningState.New
                && h.ReviewedAt >= historyWindowStartUtc)
            .Select(h => h.ReviewedAt)
            .ToListAsync(ct);

        var reviewedNewToday = recentNewReviewTimes
            .Count(reviewedAt => SrsSchedulingHelper.GetStudyDateInZone(reviewedAt, timezoneId) == studyToday);

        var dueGroups = await unitOfWork.ReviewCards.Query()
            .AsNoTracking()
            .Where(c => c.UserId == userId
                && !c.IsDeleted
                && c.Status == SrsCardStatus.Active
                && c.Mode == ReviewMode.Recognition
                && c.NextReviewDate <= utcNow)
            .GroupBy(c => c.LearningState == SrsLearningState.New)
            .Select(g => new { IsNew = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var dueNewCount = dueGroups.Where(g => g.IsNew).Sum(g => g.Count);
        var dueNonNewCount = dueGroups.Where(g => !g.IsNew).Sum(g => g.Count);
        var actionableDueCount = SrsSchedulingHelper.ComputeActionableDueCount(
            dueNonNewCount,
            dueNewCount,
            dailyNewLimit,
            reviewedNewToday);

        var nextFutureDueRaw = await unitOfWork.ReviewCards.Query()
            .AsNoTracking()
            .Where(c => c.UserId == userId
                && !c.IsDeleted
                && c.Status == SrsCardStatus.Active
                && c.Mode == ReviewMode.Recognition
                && c.NextReviewDate > utcNow)
            .OrderBy(c => c.NextReviewDate)
            .Select(c => (DateTime?)c.NextReviewDate)
            .FirstOrDefaultAsync(ct);

        DateTime? nextDueUtc = nextFutureDueRaw.HasValue
            ? DateTime.SpecifyKind(nextFutureDueRaw.Value, DateTimeKind.Utc)
            : null;

        var remainingNewBudget = Math.Max(0, dailyNewLimit - reviewedNewToday);
        if (dueNewCount > remainingNewBudget)
        {
            var nextDayResetUtc = SrsSchedulingHelper.GetNextStudyDayStartUtc(utcNow, timezoneId);
            nextDueUtc = nextDueUtc.HasValue && nextDueUtc.Value < nextDayResetUtc
                ? nextDueUtc
                : nextDayResetUtc;
        }

        response.NextDueAtUtc = nextDueUtc;

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "learner.srs_due",
            Count = Math.Max(0, actionableDueCount),
            Kind = SidebarCounterKind.DueItems,
            Metadata = new Dictionary<string, object?>
            {
                ["dueNonNew"] = dueNonNewCount,
                ["dueNew"] = dueNewCount,
                ["dailyNewLimit"] = dailyNewLimit,
                ["reviewedNewToday"] = reviewedNewToday,
                ["nextDueAtUtc"] = nextDueUtc,
            },
        });

        // Only homework the learner can still act on: past-due homework no longer accepts submissions.
        var homeworkNowUtc = DateTime.UtcNow;
        var pendingHomework = await unitOfWork.HomeworkAssignments.Query()
            .AsNoTracking()
            .CountAsync(item => !item.IsDeleted
                && item.LearnerId == userId
                && item.Status == "Assigned"
                && (item.DueAt == null || item.DueAt > homeworkNowUtc)
                && (item.Submission == null || item.Submission.IsDeleted)
                && (item.StudyCourseId == null || unitOfWork.StudyCourses.Query().Any(c =>
                    c.Id == item.StudyCourseId
                    && c.Status != "Cancelled"
                    && c.Status != "PendingPayment")),
                ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "learner.homework_pending",
            Count = Math.Max(0, pendingHomework),
            Kind = SidebarCounterKind.PendingUserAction,
        });
    }

    private async Task PopulateMentorCountersAsync(
        int mentorId,
        DateTime utcNow,
        SidebarCountersResponse response,
        CancellationToken ct)
    {
        var pendingAttendanceSessions = await unitOfWork.StudyCohorts.Query()
            .AsNoTracking()
            .Where(c => c.Status != "Cancelled"
                && c.Status != "Draft"
                && (c.Status == "Completed"
                    || c.EnrollmentClosedAtUtc != null
                    || (c.EnrollmentClosesAtUtc != null && c.EnrollmentClosesAtUtc <= utcNow)
                    || (c.EnrollmentClosesAtUtc == null && c.StartsAt <= utcNow)))
            .SelectMany(c => c.Sessions)
            // Công việc "Điểm danh bổ sung": buổi đã thực sự kết thúc (lifecycle Completed) nhưng còn học viên
            // hợp lệ chưa có kết quả. Tự hết khi Mentor bổ sung đủ; không dựa vào giờ dự kiến.
            .Where(s => s.Availability.MentorId == mentorId
                && !s.Availability.IsDeleted
                && s.Status == "Completed"
                && unitOfWork.StudyCourses.Query().Any(e =>
                    e.CohortId == s.CohortId
                    && (e.PaymentStatus == "Paid" || e.PaymentStatus == "PartiallyRefunded")
                    && (e.Status == "Ready" || e.Status == "Active" || e.Status == "Completed")
                    && e.Sessions.Any(cs => cs.AvailabilityId == s.AvailabilityId && cs.Status == "Scheduled")
                    && !e.Sessions.Any(cs => cs.AvailabilityId == s.AvailabilityId
                        && (cs.Status == "Present" || cs.Status == "Absent" || cs.Status == "ExcusedAbsent" || cs.Status == "Completed"))))
            .CountAsync(ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "mentor.cohort_attendance_pending",
            Count = Math.Max(0, pendingAttendanceSessions),
            Kind = SidebarCounterKind.ActionRequired,
        });

        var homeworkToGrade = await unitOfWork.HomeworkAssignments.Query()
            .AsNoTracking()
            .CountAsync(item => !item.IsDeleted
                // Same ownership rule as HomeworkService.AssignmentsFor: current class Mentor only.
                && (item.CohortId != null
                    ? item.Cohort != null && item.Cohort.MentorId == mentorId
                    : item.MentorId == mentorId)
                && item.Status == "Submitted"
                && item.PublishedFeedbackAtUtc == null
                && item.Submission != null
                && !item.Submission.IsDeleted
                && (item.Submission.GradingResult == null || item.Submission.GradingResult.IsDeleted),
                ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "mentor.homework_to_grade",
            Count = Math.Max(0, homeworkToGrade),
            Kind = SidebarCounterKind.ActionRequired,
        });

        // The proposal workflow is read-only; new teaching requests are invitations.
        var pendingCohortInvitations = await unitOfWork.StudyCohortMentorInvitations.Query()
            .AsNoTracking()
            .CountAsync(x => x.MentorId == mentorId && x.Status == StudyCohortMentorInvitation.Pending, ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "mentor.proposals_action_required",
            Count = 0,
            Kind = SidebarCounterKind.ActionRequired,
        });
        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "mentor.cohort_invitations_pending", Count = pendingCohortInvitations,
            Kind = SidebarCounterKind.ActionRequired,
        });

        var feedbackPending = await unitOfWork.CohortLearningFeedback.Query().AsNoTracking()
            .CountAsync(f => f.Course.Cohort != null && f.Course.Cohort.MentorId == mentorId && f.Response == null, ct);
        response.Counters.Add(new SidebarCounterItemDto {
            Key = "mentor.learning_feedback_awaiting_response", Count = feedbackPending, Kind = SidebarCounterKind.ActionRequired,
        });
        var complaintsAwaitingResponse = await unitOfWork.CohortComplaints.Query()
            .AsNoTracking()
            .CountAsync(c => c.MentorId == mentorId
                && c.MentorAccessGrantedAtUtc != null
                && c.Category != CohortComplaint.CategoryPaymentEnrollment
                && (c.Status == CohortComplaint.Open || c.Status == CohortComplaint.UnderReview || c.Status == CohortComplaint.NeedsInformation)
                && c.MentorRespondedAtUtc == null,
                ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "mentor.complaints_awaiting_response",
            Count = Math.Max(0, complaintsAwaitingResponse),
            Kind = SidebarCounterKind.ActionRequired,
        });

        var profileNeedsAction = await unitOfWork.MentorProfiles.Query()
            .AsNoTracking()
            .AnyAsync(p => !p.IsDeleted
                && p.MentorId == mentorId
                && (p.VerificationStatus == MentorVerificationStatus.ChangesRequested
                    || p.VerificationStatus == MentorVerificationStatus.Rejected),
                ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "mentor.profile_action_required",
            Count = profileNeedsAction ? 1 : 0,
            Kind = SidebarCounterKind.PendingUserAction,
        });
    }

    private async Task PopulateAdminCountersAsync(
        DateTime utcNow,
        SidebarCountersResponse response,
        CancellationToken ct)
    {
        var paymentReviewCourses = await unitOfWork.StudyCourses.Query()
            .AsNoTracking()
            .CountAsync(x => x.Status == "PaymentReview", ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "admin.payments_review",
            Count = Math.Max(0, paymentReviewCourses),
            Kind = SidebarCounterKind.ActionRequired,
        });

        var retakeRequests = await unitOfWork.StudyCourses.Query()
            .AsNoTracking()
            .SelectMany(c => c.RetakeRequests)
            .CountAsync(r => r.Status == "Pending", ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "admin.retake_requests",
            Count = Math.Max(0, retakeRequests),
            Kind = SidebarCounterKind.ActionRequired,
        });

        var pendingProposals = 0;

        // Exclude slots owned by a proposal so 1 proposal with multiple sessions is never counted multiple times.
        var pendingStandaloneSlots = await unitOfWork.MentorAvailabilities.Query()
            .AsNoTracking()
            .CountAsync(x => !x.IsDeleted
                && x.TeachingProposalId == null
                && !x.IsApproved
                && x.RejectedAt == null
                && x.StartTime > utcNow
                && !unitOfWork.StudyCohorts.Query().Any(c => c.Sessions.Any(s => s.AvailabilityId == x.Id)),
                ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "admin.mentor_schedules",
            Count = Math.Max(0, pendingProposals),
            Kind = SidebarCounterKind.ActionRequired,
            Metadata = new Dictionary<string, object?>
            {
                ["pendingProposals"] = pendingProposals,
                ["pendingStandaloneSlots"] = pendingStandaloneSlots,
            },
        });
        var mentorChangeRequests = await unitOfWork.StudyCohortMentorInvitations.Query().AsNoTracking()
            .CountAsync(x => x.Status == StudyCohortMentorInvitation.ChangeRequested
                || (x.Status == StudyCohortMentorInvitation.Declined && x.Cohort.Status == "Draft"), ct);
        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "admin.cohort_mentor_changes", Count = mentorChangeRequests,
            Kind = SidebarCounterKind.ActionRequired,
        });

        var pendingCohortScheduleRequests = await unitOfWork.CohortScheduleRequests.Query()
            .AsNoTracking()
            .CountAsync(x => x.Status == CohortScheduleRequest.Pending, ct);

        var pendingSlotCancelRequests = await unitOfWork.MentorAvailabilities.Query()
            .AsNoTracking()
            .CountAsync(x => !x.IsDeleted
                && x.CancelRequestedAt != null
                && x.CancelRejectedAt == null
                && x.StartTime > utcNow,
                ct);

        var pendingSlotChangeRequests = await unitOfWork.MentorAvailabilities.Query()
            .AsNoTracking()
            .CountAsync(x => !x.IsDeleted
                && x.ChangeRequestedAt != null
                && x.ChangeResolution == null
                && x.StartTime > utcNow,
                ct);

        var pendingCourseScheduleRequests = await unitOfWork.CourseScheduleRequests.Query()
            .AsNoTracking()
            .CountAsync(x => x.Status == "Pending", ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "admin.schedule_requests",
            Count = Math.Max(0, pendingCohortScheduleRequests)
                + Math.Max(0, pendingSlotCancelRequests)
                + Math.Max(0, pendingSlotChangeRequests)
                + Math.Max(0, pendingCourseScheduleRequests),
            Kind = SidebarCounterKind.ActionRequired,
            Metadata = new Dictionary<string, object?>
            {
                ["cohortScheduleRequests"] = pendingCohortScheduleRequests,
                ["slotCancelRequests"] = pendingSlotCancelRequests,
                ["slotChangeRequests"] = pendingSlotChangeRequests,
                ["courseScheduleRequests"] = pendingCourseScheduleRequests,
            },
        });

        var pendingTransfers = await unitOfWork.CohortTransferRequests.Query()
            .AsNoTracking()
            .CountAsync(x => x.Status == CohortTransferRequest.Pending, ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "admin.cohort_transfers",
            Count = Math.Max(0, pendingTransfers),
            Kind = SidebarCounterKind.ActionRequired,
        });

        var decidableComplaints = await unitOfWork.CohortComplaints.Query()
            .AsNoTracking()
            .CountAsync(x => x.Status == CohortComplaint.Open || x.Status == CohortComplaint.UnderReview, ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "admin.complaints",
            Count = Math.Max(0, decidableComplaints),
            Kind = SidebarCounterKind.ActionRequired,
        });

        var pendingVerifications = await unitOfWork.MentorProfiles.Query()
            .AsNoTracking()
            .CountAsync(x => !x.IsDeleted
                && x.VerificationStatus == MentorVerificationStatus.Pending
                && !x.Mentor.IsDeleted,
                ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "admin.mentor_verifications",
            Count = Math.Max(0, pendingVerifications),
            Kind = SidebarCounterKind.ActionRequired,
        });

        var pendingApprovalRequests = await unitOfWork.ContentApprovalRequests.Query()
            .AsNoTracking()
            .CountAsync(x => !x.IsDeleted && x.Status == ContentApprovalStatus.PendingReview, ct);

        var pendingSrsTemplates = await unitOfWork.SrsCardTemplates.Query()
            .AsNoTracking()
            .CountAsync(x => !x.IsDeleted && x.Status == ContentStatus.PendingReview, ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "admin.content_review",
            Count = Math.Max(0, pendingApprovalRequests) + Math.Max(0, pendingSrsTemplates),
            Kind = SidebarCounterKind.ActionRequired,
            Metadata = new Dictionary<string, object?>
            {
                ["approvalRequests"] = pendingApprovalRequests,
                ["srsTemplates"] = pendingSrsTemplates,
            },
        });
    }

    private async Task PopulateContentAuthorCountersAsync(
        int authorId,
        SidebarCountersResponse response,
        CancellationToken ct)
    {
        var manualChanges = await unitOfWork.ContentApprovalRequests.Query()
            .AsNoTracking()
            .CountAsync(r => !r.IsDeleted
                && r.SubmittedByUserId == authorId
                && (r.Status == ContentApprovalStatus.Rejected || r.Status == ContentApprovalStatus.ChangesRequested)
                && (r.EntityType == ImportEntityType.Kanji
                    || r.EntityType == ImportEntityType.Vocabulary
                    || r.EntityType == ImportEntityType.Grammar
                    || r.EntityType == ImportEntityType.PracticeExercise),
                ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "author.manual_changes_required",
            Count = Math.Max(0, manualChanges),
            Kind = SidebarCounterKind.PendingUserAction,
        });

        var srsTemplateChanges = await unitOfWork.SrsCardTemplates.Query()
            .AsNoTracking()
            .CountAsync(t => !t.IsDeleted
                && t.SubmittedByUserId == authorId
                && (t.Status == ContentStatus.ChangesRequested || t.Status == ContentStatus.Rejected),
                ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "author.srs_templates_changes_required",
            Count = Math.Max(0, srsTemplateChanges),
            Kind = SidebarCounterKind.PendingUserAction,
        });

        var lessonChanges = await unitOfWork.ContentApprovalRequests.Query()
            .AsNoTracking()
            .CountAsync(r => !r.IsDeleted
                && r.SubmittedByUserId == authorId
                && r.EntityType == ImportEntityType.Lesson
                && (r.Status == ContentApprovalStatus.Rejected || r.Status == ContentApprovalStatus.ChangesRequested),
                ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "author.lessons_changes_required",
            Count = Math.Max(0, lessonChanges),
            Kind = SidebarCounterKind.PendingUserAction,
        });

        var ownedExamIds = unitOfWork.ContentBankItems.Query().AsNoTracking()
            .Where(item => !item.IsDeleted && item.OwnerUserId == authorId &&
                (item.EntityType == ImportEntityType.MockTest || item.EntityType == ImportEntityType.PracticeSet) &&
                item.TargetEntityId.HasValue)
            .Select(item => item.TargetEntityId!.Value);
        var managedExamChanges = await unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
            .CountAsync(r => !r.IsDeleted && r.SubmittedByUserId == authorId &&
                (r.EntityType == ImportEntityType.MockTest || r.EntityType == ImportEntityType.PracticeSet) &&
                r.TargetEntityId.HasValue && ownedExamIds.Contains(r.TargetEntityId.Value) &&
                (r.Status == ContentApprovalStatus.ChangesRequested || r.Status == ContentApprovalStatus.Rejected), ct);

        var legacyExamChanges = await unitOfWork.ContentApprovalRequests.Query()
            .AsNoTracking()
            .CountAsync(r => !r.IsDeleted
                && r.SubmittedByUserId == authorId
                && r.EntityType == ImportEntityType.MockTest
                && r.TargetEntityId == null
                && (r.Status == ContentApprovalStatus.Rejected || r.Status == ContentApprovalStatus.ChangesRequested),
                ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "author.exams_changes_required",
            Count = Math.Max(0, managedExamChanges) + Math.Max(0, legacyExamChanges),
            Kind = SidebarCounterKind.PendingUserAction,
        });

        var standaloneQuestionChanges = await unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
            .CountAsync(r => !r.IsDeleted && r.SubmittedByUserId == authorId &&
                r.EntityType == ImportEntityType.QuestionBank &&
                (r.Status == ContentApprovalStatus.ChangesRequested || r.Status == ContentApprovalStatus.Rejected), ct);

        var passageChanges = await unitOfWork.ContentApprovalRequests.Query().AsNoTracking()
            .CountAsync(r => !r.IsDeleted && r.SubmittedByUserId == authorId &&
                r.EntityType == ImportEntityType.Passage &&
                (r.Status == ContentApprovalStatus.ChangesRequested || r.Status == ContentApprovalStatus.Rejected), ct);

        response.Counters.Add(new SidebarCounterItemDto
        {
            Key = "author.question_bank_changes_required",
            Count = Math.Max(0, standaloneQuestionChanges) + Math.Max(0, passageChanges),
            Kind = SidebarCounterKind.PendingUserAction,
        });
    }
}
