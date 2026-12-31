using System.Net;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.StudyCourses;
using RikiPath.Application.Responses;
using RikiPath.Domain;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed partial class StudyCourseService
{
    // Ghi danh đã chuyển lớp ("Transferred") hoặc chưa kích hoạt / bị hoàn tất giải phóng chỗ ở lớp nguồn.
    private static bool ReservesSeat(StudyCourse c, DateTime now) => (c.PaymentStatus is "Paid" or "PartiallyRefunded"
            && c.Status != "PaymentReview"
            && c.Status != "Cancelled"
            && c.Status != "Transferred"
            && c.Status != "PendingPayment"
            && c.Status != "PaymentExpired"
            && c.Status != "PaymentFailed")
        || (c.PaymentStatus == "Pending" && c.PaymentExpiresAt > now);

    // Trạng thái thanh toán hiển thị dùng chung cho chi tiết khóa học và danh sách lớp.
    internal static string PaymentStateOf(StudyCourse c, DateTime now) => c.PaymentStatus switch
    {
        "Pending" => c.PaymentExpiresAt > now ? "AwaitingPayment" : "Expired",
        "Expired" => "Expired",
        "Failed" => "Failed",
        "Paid" => c.Status == "PaymentReview" ? "PaidUnderReview" : "Confirmed",
        "PartiallyRefunded" => "PartiallyRefunded",
        "Refunded" => "Refunded",
        "Cancelled" => "Cancelled",
        _ => c.PaymentStatus
    };

    private static DateTime EnrollmentCutoffUtc(StudyCohort cohort, MentorGroupPolicy? _ = null)
    {
        if (cohort.EnrollmentClosesAtUtc.HasValue)
            return cohort.EnrollmentClosesAtUtc.Value;

        var first = cohort.Sessions.Where(s => s.Availability.IsApproved && !s.Availability.IsDeleted
                && s.Availability.RejectedAt == null)
            .OrderBy(s => s.Availability.StartTime).FirstOrDefault();
        return first is null ? cohort.StartsAt : first.Availability.StartTime;
    }

    private async Task<bool> HasLearnerConflictAsync(int learnerId, IReadOnlyList<MentorAvailability> proposed, int excludeId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var courses = await uow.StudyCourses.Query().Where(e => e.Id != excludeId && e.LearnerId == learnerId
            && e.Status != "Cancelled"
            && e.Status != "PaymentReview"
            && e.Status != "Transferred"
            && (e.PaymentStatus == "Paid" || e.PaymentStatus == "PartiallyRefunded" || (e.PaymentStatus == "Pending" && e.PaymentExpiresAt > now)))
            .Include(e => e.Sessions).Include(e => e.Cohort).ThenInclude(g => g!.Sessions).ThenInclude(s => s.Availability)
            .AsSplitQuery().ToListAsync(ct);
        foreach (var e in courses)
        {
            if (e.Sessions.Any(s => s.Status == "Scheduled" && proposed.Any(p =>
                s.ScheduledAt < p.EndTime && s.ScheduledAt.AddMinutes(e.SessionMinutes) > p.StartTime))) return true;
            if (e.PaymentStatus == "Pending" && e.Cohort is not null && e.Cohort.Sessions.Any(s => proposed.Any(p =>
                s.Availability.StartTime < p.EndTime && s.Availability.EndTime > p.StartTime))) return true;
        }
        return false;
    }

    public Task<ApiResponse<object>> CohortsAsync(CancellationToken ct) => CohortsAsync(null, ct);

    public Task<ApiResponse<object>> CohortsAsync(CohortDiscoveryFilter? filter, CancellationToken ct) => Run(async () =>
    {
        var now = DateTime.UtcNow;
        if (filter is not null)
        {
            Require(filter.Weekday is null or >= 0 and <= 6, "Thứ trong tuần phải từ 0 (Chủ nhật) đến 6 (Thứ 7).");
            Require(filter.SessionsPerWeek is null or >= 1 and <= 84, "Số buổi mỗi tuần phải là số nguyên dương hợp lệ.");
            Require(!filter.FromTime.HasValue || !filter.ToTime.HasValue || filter.FromTime <= filter.ToTime,
                "Giờ bắt đầu lọc phải trước hoặc bằng giờ kết thúc.");
        }
        if (Actor.Role == Role.Learner && enrollmentDeadlines is not null)
        {
            await enrollmentDeadlines.ProcessAllPastCutoffCohortsAsync(ct);
        }
        var mentorFilter = filter?.MentorId;
        IQueryable<StudyCohort> query = uow.StudyCohorts.Query().Include(x => x.GroupPolicy)
            .Include(x => x.Mentor).Include(x => x.Sessions).ThenInclude(x => x.Availability).ThenInclude(x => x.GroupPolicy)
            .Include(x => x.Sessions).ThenInclude(x => x.Availability).ThenInclude(x => x.Mentor)
            .Include(x => x.Enrollments).ThenInclude(e => e.Sessions)
            .AsSplitQuery();
        if (Actor.Role is Role.Admin or Role.Mentor)
        {
            query = query.Include(x => x.Enrollments).ThenInclude(e => e.Learner);
        }
        query = query.Where(x =>
            (Actor.Role == Role.Admin && x.Status != "Draft")
            || (Actor.Role == Role.Mentor && x.Status != "Draft" && (x.MentorId == Actor.Id
                || x.Sessions.Any(s => s.Availability != null && !s.Availability.IsDeleted
                    && s.Availability.IsApproved && s.Availability.RejectedAt == null
                    && s.Availability.MentorId == Actor.Id)))
            || (Actor.Role != Role.Admin && Actor.Role != Role.Mentor && x.Status == "Published" && x.StartsAt > now));
        if (mentorFilter.HasValue) query = query.Where(x => x.MentorId == mentorFilter.Value);
        var rows = await query.OrderBy(x => x.StartsAt).ToListAsync(ct);
        var busyMentorIds = await uow.StudyCohorts.Query().AsNoTracking()
            // "Busy" = actually teaching now (Mentor connected), not merely having an open session.
            .SelectMany(c => c.Sessions).Where(s => s.Status == "InProgress" && s.ActualStartedAtUtc != null)
            .Select(s => s.Availability.MentorId).Distinct().ToListAsync(ct);
        if (filter is not null) rows = rows.Where(x => MatchesDiscoveryFilter(x, filter)).ToList();
        var policy = await EffectiveGroupPolicyAsync(now, ct);
        if (Actor.Role != Role.Admin && Actor.Role != Role.Mentor)
        {
            rows = rows.Where(x =>
            {
                if (!string.Equals(x.Status, "Published", StringComparison.OrdinalIgnoreCase)
                    || x.StartsAt <= now
                    || EnrollmentCutoffUtc(x, policy) <= now)
                {
                    return false;
                }
                var approvedStarts = x.Sessions
                    .Where(s => s.Availability is not null && s.Availability.IsApproved && !s.Availability.IsDeleted && s.Availability.RejectedAt == null)
                    .Select(s => s.Availability.StartTime)
                    .ToList();
                return approvedStarts.Count > 0 && approvedStarts.Min() > now;
            }).ToList();
        }
        var proposalIds = rows.Where(x => x.SourceProposalId.HasValue)
            .Select(x => x.SourceProposalId!.Value)
            .Distinct()
            .ToList();
        var linkedProposals = proposalIds.Count == 0
            ? new Dictionary<int, (string? CourseObjective, int CourseDurationWeeks, string? OptionalAttachmentsJson)>()
            : await uow.MentorTeachingProposals.Query().AsNoTracking()
                .Where(p => proposalIds.Contains(p.Id))
                .Select(p => new { p.Id, p.CourseObjective, p.CourseDurationWeeks, p.OptionalAttachmentsJson })
                .ToDictionaryAsync(p => p.Id, p => (p.CourseObjective, p.CourseDurationWeeks, p.OptionalAttachmentsJson), ct);
        var roomIds = rows
            .SelectMany(x => x.Sessions)
            .Select(s => s.Availability.RoomId)
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();
        var attendanceByRoom = roomIds.Count == 0 || uow.MentorAttendanceRecords is null
            ? new Dictionary<Guid, List<MentorAttendanceRecord>>()
            : (await uow.MentorAttendanceRecords.Query().AsNoTracking()
                .Where(r => roomIds.Contains(r.RoomId))
                .ToListAsync(ct))
                .GroupBy(r => r.RoomId)
                .ToDictionary(g => g.Key, g => g.ToList());
        var mentorIds = rows.Select(x => x.MentorId).Distinct().ToList();
        var includeMentorWorkHistory = Actor.Role == Role.Mentor || Actor.Role == Role.Admin;
        var rescheduledHistoryRows = !includeMentorWorkHistory || mentorIds.Count == 0
            ? []
            : await uow.MentorAvailabilities.Query().AsNoTracking()
                .Where(a => mentorIds.Contains(a.MentorId)
                    && a.IsDeleted
                    && a.ChangeResolution != null
                    && a.ChangeResolution.Contains("sang khung giờ mới"))
                .OrderBy(a => a.StartTime)
                .Select(a => new
                {
                    a.Id,
                    a.MentorId,
                    a.TeachingProposalId,
                    a.StartTime,
                    a.EndTime,
                    a.ChangeResolution,
                })
                .ToListAsync(ct);
        var rescheduledHistoryByMentor = rescheduledHistoryRows
            .GroupBy(a => a.MentorId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var mentorRatings = mentorIds.Count == 0 || uow.CohortMentorReviews is null
            ? new Dictionary<int, (double AverageRating, int ReviewCount)>()
            : (await RikiPath.Application.Helpers.CohortReviewRatingQuery.Valid(uow.CohortMentorReviews.Query().AsNoTracking())
                .Where(r => mentorIds.Contains(r.MentorId) && !r.IsHidden)
                .GroupBy(r => r.MentorId)
                .Select(g => new { MentorId = g.Key, Average = g.Average(r => (double)r.Rating), Count = g.Count() })
                .ToListAsync(ct))
                .ToDictionary(x => x.MentorId, x => (AverageRating: Math.Round(x.Average, 2), ReviewCount: x.Count));
        return rows.Select(x =>
        {
            var effectiveCapacity = x.CapacitySnapshot is int snapCap && snapCap > 0 ? snapCap : x.Capacity;
            var confirmedEnrollments = x.Enrollments
                .Where(c => c.PaymentStatus is "Paid" or "PartiallyRefunded"
                    && c.Status is "Ready" or "Active" or "Completed")
                .GroupBy(c => c.LearnerId)
                .Select(g => g.OrderByDescending(c => c.Id).First())
                .ToList();
            var confirmedLearnerIds = confirmedEnrollments.Select(c => c.LearnerId).ToHashSet();
            var confirmedEnrolledCount = confirmedEnrollments.Count;
            var activeHoldEnrollments = x.Enrollments
                .Where(c => c.PaymentStatus == "Pending"
                    && c.Status == "PendingPayment"
                    && c.PaymentExpiresAt > now
                    && !confirmedLearnerIds.Contains(c.LearnerId))
                .GroupBy(c => c.LearnerId)
                .Select(g => g.OrderByDescending(c => c.Id).First())
                .OrderByDescending(c => c.Id)
                .ToList();
            var pendingHoldCount = activeHoldEnrollments.Count;
            var enrolledCount = confirmedEnrolledCount + pendingHoldCount;
            var seatsAvailable = Math.Max(0, effectiveCapacity - enrolledCount);
            var isMentorView = Actor.Role == Role.Mentor;
            var effectivePrice = x.TotalTuitionSnapshot ?? 0m;
            var cohortPolicy = x.GroupPolicy
                ?? x.Sessions.Select(s => s.Availability.GroupPolicy).FirstOrDefault(p => p is not null)
                ?? policy;
            var hasMentorRating = mentorRatings.TryGetValue(x.MentorId, out var mentorRating);
            var hasAnyCompletedSession = confirmedEnrollments
                .SelectMany(c => c.Sessions)
                .Any(cs => cs.Status is "Present" or "Absent" or "ExcusedAbsent" or "Completed");
            // Nguồn tài chính chính thức chỉ tổng hợp từ các giao dịch thanh toán thực tế của lớp (loại giữ chỗ, thất bại, hủy, miễn phí và trùng lặp).
            var monetaryOrders = x.Enrollments
                .Where(c => c.Amount > 0 && !c.RetakeOfId.HasValue && !c.TransferredFromCourseId.HasValue)
                .GroupBy(c => c.Id)
                .Select(g => g.First())
                .ToList();
            var settledOrders = monetaryOrders
                .Where(c => c.Status != "PaymentReview"
                    && c.PaymentStatus is "Paid" or "PartiallyRefunded" or "Refunded")
                .ToList();
            var grossCollectedAmount = settledOrders.Sum(c => c.Amount);
            var totalRefundedAmount = settledOrders.Sum(c => c.PaymentStatus switch
            {
                "Refunded" => c.RefundedAmount > 0 ? Math.Min(c.RefundedAmount, c.Amount) : c.Amount,
                "PartiallyRefunded" => Math.Clamp(c.RefundedAmount, 0m, c.Amount),
                _ => 0m,
            });
            var netCollectedAmount = Math.Max(0m, grossCollectedAmount - totalRefundedAmount);
            var paidTransactionsCount = settledOrders.Count(c => c.PaymentStatus is "Paid" or "PartiallyRefunded");
            var refundedTransactionsCount = settledOrders.Count(c => c.PaymentStatus is "Refunded" or "PartiallyRefunded");

            var requiresEntitlement = x.GroupPolicyId.HasValue || x.Sessions.Any(s => s.Availability.GroupPolicyId.HasValue);
            var decision = !requiresEntitlement
                ? new GroupEnrollmentEntitlementDecision(true, RequiresCheckout: true)
                : (groupEntitlementContract ?? new GroupEnrollmentEntitlementContract(uow))
                    .EvaluateGroupEnrollment(x, Actor.Id, null);
            var myEnrollment = Actor.Role == Role.Learner
                ? x.Enrollments.FirstOrDefault(c => c.LearnerId == Actor.Id && ReservesSeat(c, now))
                : null;
            var enrollmentClosesAtUtc = EnrollmentCutoffUtc(x, policy);
            var withinScheduleWindow = x.Status == "Published"
                && !x.EnrollmentClosedAtUtc.HasValue
                && enrollmentClosesAtUtc > now
                && (!x.Sessions.Any() || x.Sessions.Min(s => s.Availability.StartTime) > now);
            var hasApprovedEntitlement = requiresEntitlement && decision.IsAuthorized && !decision.RequiresCheckout;
            var proposalMeta = x.SourceProposalId.HasValue
                && linkedProposals.TryGetValue(x.SourceProposalId.Value, out var foundProposalMeta)
                ? foundProposalMeta
                : default;
            var hasProposalMeta = x.SourceProposalId.HasValue
                && linkedProposals.ContainsKey(x.SourceProposalId.Value);
            var parsedAttachments = hasProposalMeta
                ? DeserializeCohortProposalAttachments(proposalMeta.OptionalAttachmentsJson)
                : [];
            var statusNormalized = x.Status?.Trim() ?? string.Empty;
            var isCohortActiveOrPublished = !string.Equals(statusNormalized, "Cancelled", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(statusNormalized, "Draft", StringComparison.OrdinalIgnoreCase);
            var isEnrollmentClosed = string.Equals(statusNormalized, "Completed", StringComparison.OrdinalIgnoreCase)
                || x.EnrollmentClosedAtUtc.HasValue
                || hasAnyCompletedSession
                || enrollmentClosesAtUtc <= now
                || x.StartsAt <= now;
            var isWorkScheduleEligible = isCohortActiveOrPublished;
            var isWorkspaceOpen = isCohortActiveOrPublished
                && confirmedEnrolledCount >= 1
                && isEnrollmentClosed
                && !withinScheduleWindow;
            var isPrimaryMentor = isMentorView && x.MentorId == Actor.Id;
            var isSubstituteCohort = isMentorView && x.MentorId != Actor.Id;
            var mayJoinClassRoom = isWorkspaceOpen && (isPrimaryMentor
                || Actor.Role == Role.Learner && confirmedEnrollments.Any(c => c.LearnerId == Actor.Id
                    && c.Status is "Ready" or "Active"));
            var nextJoinableSession = x.Sessions
                .Where(s => s.Availability != null && s.Availability.IsApproved && !s.Availability.IsDeleted
                    && s.Availability.RejectedAt == null)
                .OrderBy(s => s.Number)
                .FirstOrDefault(s => s.Status is null or "Scheduled" or "InProgress");
            var canJoinSessionNumber = nextJoinableSession is not null
                && !x.Sessions.Any(s => s.Status == "InProgress" && s.Id != nextJoinableSession.Id)
                && !x.Sessions.Any(s => s.Number < nextJoinableSession.Number
                    && s.Availability != null && s.Availability.IsApproved && !s.Availability.IsDeleted
                    && s.Availability.RejectedAt == null
                    && s.Status is not ("Completed" or "Cancelled" or "Rescheduled"));
            return new
            {
                x.Id,
                x.Name,
                x.MentorId,
                IsSubstituteCohort = isSubstituteCohort,
                MentorName = $"{x.Mentor.FirstName} {x.Mentor.LastName}".Trim(),
                MentorAvatarUrl = x.Mentor.AvatarUrl,
                MentorRatingAverage = hasMentorRating && mentorRating.ReviewCount > 0 ? mentorRating.AverageRating : (double?)null,
                MentorReviewCount = hasMentorRating ? mentorRating.ReviewCount : 0,
                x.CreatedAtUtc,
                x.StartsAt,
                x.EndsAt,
                Capacity = effectiveCapacity,
                x.CapacitySnapshot,
                x.PolicyVersionSnapshot,
                x.SourceProposalId,
                CourseObjective = hasProposalMeta ? proposalMeta.CourseObjective : null,
                CourseDurationWeeks = x.CourseDurationWeeks > 0
                    ? x.CourseDurationWeeks
                    : (hasProposalMeta && proposalMeta.CourseDurationWeeks > 0 ? proposalMeta.CourseDurationWeeks : 1),
                CancellationReason = x.CancellationReason,
                CancelledAtUtc = x.CancelledAtUtc,
                Attachments = parsedAttachments
                    .Where(a => !string.IsNullOrWhiteSpace(a.Name))
                    .Select((a, idx) => new
                    {
                        a.Name,
                        Url = (string?)null,
                        a.ContentType,
                        a.SizeBytes,
                        Index = idx,
                    }).ToList(),
                x.Status,
                x.Revision,
                x.Level,
                x.SkillFocus,
                CertificateName = "JLPT",
                TotalSessions = x.Sessions.Count,
                SessionMinutes = x.Sessions.Count == 0 ? 0 : (int)(x.Sessions[0].Availability.EndTime - x.Sessions[0].Availability.StartTime).TotalMinutes,
                SessionsPerWeek = SchedulePatternOf(x).Select(s => s.Weekday).Distinct().Count(),
                TotalTeachingHours = Math.Round(x.Sessions.Sum(s => (s.Availability.EndTime - s.Availability.StartTime).TotalMinutes) / 60d, 1),
                SchedulePattern = SchedulePatternOf(x),
                EnrollmentClosesAtUtc = enrollmentClosesAtUtc,
                EnrollmentOpensAtUtc = x.EnrollmentOpensAtUtc,
                EnrollmentClosedAtUtc = x.EnrollmentClosedAtUtc,
                IsEnrollmentWindowOpen = withinScheduleWindow,
                IsFull = effectiveCapacity > 0 && confirmedEnrolledCount >= effectiveCapacity,
                IsAllSeatsHeld = effectiveCapacity > 0 && confirmedEnrolledCount < effectiveCapacity && seatsAvailable == 0 && pendingHoldCount > 0,
                EnrolledCount = enrolledCount,
                ConfirmedEnrolledCount = confirmedEnrolledCount,
                PendingHoldCount = pendingHoldCount,
                ActiveHoldCourses = Actor.Role is Role.Mentor or Role.Admin
                    ? activeHoldEnrollments.Select(c => (object)new
                    {
                        c.Id,
                        c.LearnerId,
                        LearnerName = c.Learner is null ? string.Empty : $"{c.Learner.FirstName} {c.Learner.LastName}".Trim(),
                        LearnerAvatarUrl = c.Learner?.AvatarUrl,
                        PaymentExpiresAt = c.PaymentExpiresAt,
                    }).ToList()
                    : new List<object>(),
                CheckoutHoldMinutes = isMentorView ? 0 : cohortPolicy.CheckoutHoldMinutes,
                CanSelfCancelRecruiting = false,
                IsWorkScheduleEligible = isWorkScheduleEligible,
                IsWorkspaceOpen = isWorkspaceOpen,
                CanAssignHomework = isMentorView && isWorkspaceOpen
                    && statusNormalized != "Completed"
                    && statusNormalized != "Cancelled"
                    && confirmedEnrollments.Any(c => c.Status == "Active"),
                CanCloseEnrollment = isMentorView
                    && x.Status == "Published" && !x.EnrollmentClosedAtUtc.HasValue && confirmedEnrolledCount > 0,
                RequiresEntitlement = false,
                HasApprovedEntitlement = hasApprovedEntitlement,
                EntitlementReference = decision.IsAuthorized ? decision.EntitlementReference : null,
                // Thanh toán PayOS là đường ghi danh chuẩn; thiếu quyền Admin cấp không còn chặn ghi danh.
                EntitlementStatusMessage = (string?)null,
                CheckoutMode = hasApprovedEntitlement ? "AdminEntitlement" : "PayOS",
                MyEnrollmentCourseId = myEnrollment?.Id,
                MyEnrollmentStatus = myEnrollment?.Status,
                MyEnrollmentPaymentState = myEnrollment is null ? null : PaymentStateOf(myEnrollment, now),
                MyEnrollmentPaymentExpiresAtUtc = myEnrollment is not null && myEnrollment.PaymentStatus == "Pending" && myEnrollment.PaymentExpiresAt > now
                    ? myEnrollment.PaymentExpiresAt
                    : (DateTime?)null,
                EnrollmentOpen = withinScheduleWindow && seatsAvailable > 0 && myEnrollment is null,
                Price = isMentorView ? 0m : effectivePrice,
                TuitionPerLearner = isMentorView ? 0m : effectivePrice,
                TotalCollectedAmount = isMentorView ? 0m : netCollectedAmount,
                GrossCollectedAmount = isMentorView ? 0m : grossCollectedAmount,
                TotalRefundedAmount = isMentorView ? 0m : totalRefundedAmount,
                PaidTransactionsCount = isMentorView ? 0 : paidTransactionsCount,
                RefundedTransactionsCount = isMentorView ? 0 : refundedTransactionsCount,
                TuitionPerSession = isMentorView ? (decimal?)null : x.TuitionPerSessionSnapshot,
                TuitionPolicyVersionSnapshot = isMentorView ? (int?)null : x.TuitionPolicyVersionSnapshot,
                SeatsAvailable = seatsAvailable,
                Sessions = x.Sessions
                    .Where(s => s.Availability != null && s.Availability.IsApproved && !s.Availability.IsDeleted && s.Availability.RejectedAt == null)
                    .OrderBy(s => s.Number)
                    .Select(s =>
                    {
                        var roomRecords = s.Availability.RoomId != Guid.Empty && attendanceByRoom.TryGetValue(s.Availability.RoomId, out var recs)
                            ? recs
                            : [];
                        var mentorJoinedAtUtc = roomRecords
                            .Where(r => r.Role == "Mentor" && r.FirstJoinedAtUtc.HasValue)
                            .Select(r => r.FirstJoinedAtUtc)
                            .OrderBy(d => d)
                            .FirstOrDefault();
                        // Số học viên chưa có kết quả điểm danh của buổi (chỉ có nghĩa sau khi buổi thực sự bắt đầu).
                        var isSlotMentor = isMentorView && s.Availability.MentorId == Actor.Id;
                        var canJoinThisSession = isWorkspaceOpen && canJoinSessionNumber
                            && nextJoinableSession!.Id == s.Id
                            && s.Availability.RoomId != Guid.Empty
                            && (isMentorView ? isSlotMentor : mayJoinClassRoom);
                        var substituteStatus = ResolveSubstituteStatus(s.Availability);
                        var isSubstitutePending = substituteStatus == "Pending";
                        var sessionMentorName = s.Availability.Mentor is null
                            ? $"{x.Mentor.FirstName} {x.Mentor.LastName}".Trim()
                            : $"{s.Availability.Mentor.FirstName} {s.Availability.Mentor.LastName}".Trim();
                        var pendingAttendanceCount = isMentorView && s.Status is "InProgress" or "Completed"
                            ? confirmedEnrollments.Count(c => !c.Sessions.Any(cs => cs.AvailabilityId == s.AvailabilityId
                                && cs.Status is "Present" or "Absent" or "ExcusedAbsent" or "Completed"))
                            : 0;
                        return new
                        {
                            s.Id,
                            s.Status,
                            LifecycleStatus = s.Status ?? "Unknown",
                            CanJoinRoom = canJoinThisSession,
                            s.ActualStartedAtUtc,
                            s.ActualEndedAtUtc,
                            s.HasRecording,
                            MissingRecordingReason = Actor.Role == Role.Admin ? s.MissingRecordingReason : null,
                            // Kết thúc buổi không còn bị chặn bởi điểm danh thiếu: kết quả đã lưu được chốt,
                            // phần còn thiếu chuyển thành công việc "Điểm danh bổ sung".
                            CanEnd = isSlotMentor && isWorkspaceOpen && s.Status == "InProgress",
                            CanMarkAttendance = isSlotMentor && isWorkspaceOpen
                                && s.Status == "InProgress",
                            // A completed class locks its learning records: no supplementary attendance afterwards.
                            CanSupplementAttendance = isSlotMentor && isWorkspaceOpen
                                && !string.Equals(statusNormalized, "Completed", StringComparison.OrdinalIgnoreCase)
                                && s.Status == "Completed" && pendingAttendanceCount > 0,
                            PendingAttendanceCount = pendingAttendanceCount,
                            s.Number,
                            s.AvailabilityId,
                            s.Availability.RoomId,
                            ScheduledAt = s.Availability.StartTime,
                            s.Availability.StartTime,
                            s.Availability.EndTime,
                            SessionStartedAtUtc = s.ActualStartedAtUtc,
                            MentorJoinedAtUtc = mentorJoinedAtUtc,
                            IsSessionLive = s.Status == "InProgress",
                            SessionCompleted = s.Status == "Completed",
                            SessionMentorId = s.Availability.MentorId,
                            SessionMentorName = sessionMentorName,
                            IsSubstituted = s.Availability.MentorId != x.MentorId,
                            IsMyTeachingSession = isSlotMentor,
                            SubstituteStatus = substituteStatus,
                            SubstituteRequestPending = isSubstitutePending,
                            SubstituteRequestReason = s.Availability.ChangeRequestReason,
                            SubstituteRequestedAtUtc = AsUtc(s.Availability.ChangeRequestedAt),
                            SubstituteResolution = s.Availability.ChangeResolution,
                            CanRequestSubstitute = isSlotMentor
                                && StudyCohortStatuses.IsActiveOperational(statusNormalized)
                                && (s.Status is null or "Scheduled")
                                && s.ActualStartedAtUtc is null
                                && s.Availability.StartTime > now
                                && !isSubstitutePending,
                        };
                    }),
                RescheduledHistorySessions = !includeMentorWorkHistory || string.Equals(statusNormalized, "Cancelled", StringComparison.OrdinalIgnoreCase)
                    ? Enumerable.Empty<object>()
                    : (rescheduledHistoryByMentor.TryGetValue(x.MentorId, out var mentorMovedSlots)
                        ? mentorMovedSlots
                            .Where(a => (x.SourceProposalId.HasValue && a.TeachingProposalId == x.SourceProposalId.Value)
                                || (!string.IsNullOrEmpty(a.ChangeResolution)
                                    && (a.ChangeResolution.Contains($"lớp #{x.Id} ")
                                        || a.ChangeResolution.Contains($"lớp #{x.Id})")
                                        || a.ChangeResolution.Contains($"của lớp {x.Name} sang khung giờ mới"))))
                            .Select(a => (object)new
                            {
                                AvailabilityId = a.Id,
                                StartTime = a.StartTime,
                                EndTime = a.EndTime,
                                ChangeResolution = a.ChangeResolution,
                            })
                        : Enumerable.Empty<object>())
            };
        }).ToList();
    });

    public async Task<ApiResponse<RikiPath.Application.Requests.MentorScheduling.ProposalAttachmentDto>> GetAuthorizedCohortAttachmentAsync(
        int cohortId, int attachmentIndex, CancellationToken ct)
    {
        var cohort = await uow.StudyCohorts.Query().AsNoTracking()
            .Where(x => x.Id == cohortId)
            .Select(x => new { x.Id, x.MentorId, x.Status, x.SourceProposalId })
            .FirstOrDefaultAsync(ct);
        if (cohort is null || !cohort.SourceProposalId.HasValue)
        {
            return ApiResponse<RikiPath.Application.Requests.MentorScheduling.ProposalAttachmentDto>.NotFound(
                "Không tìm thấy tài liệu của lớp học.", "COHORT_ATTACHMENT_NOT_FOUND");
        }

        var isAuthorized = Actor.Role switch
        {
            Role.Admin => true,
            Role.Mentor => (cohort.Status != "Draft" && cohort.MentorId == Actor.Id)
                || cohort.Status is StudyCohortStatuses.Published or StudyCohortStatuses.Teaching or StudyCohortStatuses.Completed
                || await uow.StudyCohortMentorInvitations.Query().AsNoTracking().AnyAsync(
                    i => i.CohortId == cohortId && i.MentorId == Actor.Id
                        && (i.Status == StudyCohortMentorInvitation.Pending
                            || i.Status == StudyCohortMentorInvitation.Accepted),
                    ct),
            Role.Learner => cohort.Status is StudyCohortStatuses.Published or StudyCohortStatuses.Teaching or StudyCohortStatuses.Completed
                || await uow.StudyCourses.Query().AsNoTracking()
                    .AnyAsync(c => c.CohortId == cohortId && c.LearnerId == Actor.Id && c.Status != "Cancelled", ct),
            _ => false,
        };

        if (!isAuthorized)
        {
            return ApiResponse<RikiPath.Application.Requests.MentorScheduling.ProposalAttachmentDto>.Fail(
                "Bạn không có quyền truy cập tài liệu của lớp học này.",
                HttpStatusCode.Forbidden,
                "COHORT_ATTACHMENT_FORBIDDEN");
        }

        var json = await uow.MentorTeachingProposals.Query().AsNoTracking()
            .Where(p => p.Id == cohort.SourceProposalId.Value)
            .Select(p => p.OptionalAttachmentsJson)
            .FirstOrDefaultAsync(ct);
        var attachments = DeserializeCohortProposalAttachments(json)
            .Where(a => !string.IsNullOrWhiteSpace(a.Name))
            .ToList();

        if (attachmentIndex < 0 || attachmentIndex >= attachments.Count)
        {
            return ApiResponse<RikiPath.Application.Requests.MentorScheduling.ProposalAttachmentDto>.NotFound(
                "Không tìm thấy tài liệu đính kèm.", "COHORT_ATTACHMENT_NOT_FOUND");
        }

        return ApiResponse<RikiPath.Application.Requests.MentorScheduling.ProposalAttachmentDto>.Success(attachments[attachmentIndex]);
    }

    private static readonly System.Text.Json.JsonSerializerOptions CohortProposalJsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static List<RikiPath.Application.Requests.MentorScheduling.ProposalAttachmentDto> DeserializeCohortProposalAttachments(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<RikiPath.Application.Requests.MentorScheduling.ProposalAttachmentDto>>(json, CohortProposalJsonOpts) ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    public Task<ApiResponse<object>> SaveCohortAsync(int? id, SaveStudyCohort r, CancellationToken ct) => Run(() =>
    {
        Admin();
        // Creation goes through the Admin invitation flow; published schedules use dedicated change workflows.
        if (!id.HasValue)
        {
            Rule(false, "LEGACY_MANUAL_COHORT_DISABLED",
                "Hãy dùng trang Tạo lịch & lớp học để tạo lớp và mời Giáo viên.",
                HttpStatusCode.Conflict);
        }
        else
        {
            Rule(false, "COHORT_SCHEDULE_LOCKED_BY_PROPOSAL",
                "Không thể chỉnh sửa trực tiếp lớp đã tạo. Vui lòng sử dụng quy trình dời lịch, đổi giáo viên hoặc hủy lớp chuyên biệt.",
                HttpStatusCode.Conflict);
        }

        return Task.FromResult<object>(new { Id = id ?? 0 });
    });

    private static readonly Lazy<TimeZoneInfo> CohortBusinessZone =
        new(() => TimeZoneInfo.FindSystemTimeZoneById(RikiPath.Domain.MentorScheduling.MentorSlotPolicy.BusinessTimeZoneId));

    private static DateTime LocalTime(DateTime utc)
        => TimeZoneInfo.ConvertTimeFromUtc(MentorTeachingConflictService.Utc(utc), CohortBusinessZone.Value);

    // Mẫu lịch học theo giờ Việt Nam: các cặp (thứ, giờ bắt đầu, giờ kết thúc) khác nhau.
    internal static string WeekdayLabelOf(DayOfWeek day) => day == DayOfWeek.Sunday ? "Chủ nhật" : $"Thứ {(int)day + 1}";

    private static List<CohortSchedulePatternItem> SchedulePatternOf(StudyCohort cohort)
        => cohort.Sessions
            .Select(s => (Start: LocalTime(s.Availability.StartTime), End: LocalTime(s.Availability.EndTime)))
            .Select(x => new CohortSchedulePatternItem((int)x.Start.DayOfWeek, WeekdayLabelOf(x.Start.DayOfWeek),
                x.Start.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                x.End.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)))
            .Distinct()
            .OrderBy(x => (x.Weekday + 6) % 7).ThenBy(x => x.LocalStart, StringComparer.Ordinal)
            .ToList();

    internal sealed record CohortSchedulePatternItem(int Weekday, string WeekdayLabel, string LocalStart, string LocalEnd);

    private static bool MatchesDiscoveryFilter(StudyCohort x, CohortDiscoveryFilter f)
    {
        if (f.MentorId.HasValue && x.MentorId != f.MentorId.Value) return false;
        if (!string.IsNullOrWhiteSpace(f.Level)
            && !string.Equals(x.Level, f.Level.Trim(), StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(f.SkillFocus))
        {
            var normalizedFocus = CohortSkillFocuses.Normalize(f.SkillFocus);
            var cohortFocus = CohortSkillFocuses.Normalize(x.SkillFocus);
            if (normalizedFocus is not null
                && !string.Equals(cohortFocus, normalizedFocus, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        if (f.SessionsPerWeek.HasValue && SchedulePatternOf(x).Select(s => s.Weekday).Distinct().Count() != f.SessionsPerWeek.Value) return false;
        if (f.Weekday.HasValue || f.FromTime.HasValue || f.ToTime.HasValue)
        {
            // Có ít nhất một buổi (giờ Việt Nam) đúng thứ được lọc và bắt đầu trong khung giờ [fromTime, toTime].
            var match = x.Sessions.Select(s => LocalTime(s.Availability.StartTime)).Any(s =>
            {
                var t = TimeOnly.FromDateTime(s);
                return (!f.Weekday.HasValue || (int)s.DayOfWeek == f.Weekday.Value)
                    && (!f.FromTime.HasValue || t >= f.FromTime.Value)
                    && (!f.ToTime.HasValue || t <= f.ToTime.Value);
            });
            if (!match) return false;
        }
        return true;
    }

    // Xem trước (Admin): báo cáo xung đột lịch dạy của Mentor cho các khung giờ đã chọn; không ghi dữ liệu.
    public Task<ApiResponse<object>> CohortSchedulePreviewAsync(CohortSchedulePreviewRequest r, CancellationToken ct) => Run(async () =>
    {
        Admin();
        Require(r is not null && r.MentorId > 0 && r.AvailabilityIds is { Count: > 0 and <= 500 }
            && r.AvailabilityIds.Distinct().Count() == r.AvailabilityIds.Count, "Vui lòng chọn Giáo viên và các khung giờ không trùng nhau.");
        var slots = await uow.MentorAvailabilities.Query().AsNoTracking()
            .Where(x => r!.AvailabilityIds.Contains(x.Id) && x.MentorId == r.MentorId && !x.IsDeleted && x.RejectedAt == null)
            .OrderBy(x => x.StartTime).Select(x => new { x.Id, x.StartTime, x.EndTime }).ToListAsync(ct);
        Require(slots.Count == r!.AvailabilityIds.Count, "Có khung giờ không tồn tại hoặc không thuộc Giáo viên đã chọn.");
        return await TeachingConflicts.CheckAsync(r.MentorId,
            slots.Select((s, i) => new ProposedTeachingInterval(s.StartTime, s.EndTime, i + 1)).ToList(),
            new TeachingConflictOptions { ExcludeCohortId = r.CohortId, ExcludeAvailabilityIds = r.AvailabilityIds }, ct);
    });

    private void AddCohortSessions(StudyCourse c, StudyCohort cohort)
    {
        c.MentorId = cohort.MentorId; c.StartsAt = cohort.StartsAt; c.EndsAt = cohort.EndsAt;
        c.Status = "Active";
        foreach (var s in cohort.Sessions)
            c.Sessions.Add(new() { Number = s.Number, ScheduledAt = s.Availability.StartTime,
                AvailabilityId = s.AvailabilityId, MeetingUrl = $"/meeting-room/{s.Availability.RoomId}" });
    }
}
