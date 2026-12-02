using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Application.EmailTemplates;
using RikiPath.Application.Helpers;
using RikiPath.Application.IClients;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.StudyCourses;
using RikiPath.Application.Responses;
using RikiPath.Domain;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed partial class StudyCourseService(IUnitOfWork uow, IClaimService claims, IPaymentGatewayClient payments,
    IFileStorageService storage, AppSettings settings, IJlptExamSource? examSource = null,
    IGroupEnrollmentEntitlementContract? groupEntitlementContract = null,
    IMentorGroupPolicyService? groupPolicies = null,
    IMentorTeachingConflictService? teachingConflicts = null,
    IMentorLearnerSkillProfileService? skillProfiles = null,
    IEmailService? emailService = null,
    IEmailTemplateService? emailTemplates = null,
    ILogger<StudyCourseService>? logger = null,
    ICohortEnrollmentDeadlineService? enrollmentDeadlines = null,
    ISidebarCounterNotifier? sidebarNotifier = null) : IStudyCourseService
{
    private ClaimDTO Actor => claims.GetUserClaim();
    private Task NotifyAdminsCounterAsync(string reason, CancellationToken ct)
        => sidebarNotifier?.NotifyAdminsAsync(reason, ct) ?? Task.CompletedTask;
    private Task NotifyUsersCounterAsync(IEnumerable<int> userIds, string reason, CancellationToken ct)
        => sidebarNotifier?.NotifyUsersAsync(userIds, reason, ct) ?? Task.CompletedTask;
    private sealed class CourseRuleException(string message, HttpStatusCode status = HttpStatusCode.BadRequest, string? code = null) : Exception(message)
    {
        public HttpStatusCode Status { get; } = status;
        public string? Code { get; } = code;
    }
    // Quy tắc nghiệp vụ có mã lỗi miền ổn định (dùng cho chuyển lớp/thay Mentor).
    private static void Rule(bool condition, string code, string message, HttpStatusCode status = HttpStatusCode.UnprocessableEntity)
    {
        if (!condition) throw new CourseRuleException(message, status, code);
    }
    private static void Require(bool condition, string message, HttpStatusCode status = HttpStatusCode.BadRequest)
    {
        if (!condition) throw new CourseRuleException(message, status);
    }
    private static void RequireConflict(bool condition, string message) => Require(condition, message, HttpStatusCode.Conflict);
    private void Admin() { if (Actor.Role != Role.Admin) throw new UnauthorizedAccessException(); }
    private void Learner(StudyCourse c) { if (Actor.Role != Role.Learner || c.LearnerId != Actor.Id) throw new UnauthorizedAccessException(); }
    private void Teacher(StudyCourse c) { if (Actor.Role != Role.Mentor || (c.MentorId ?? c.Cohort?.MentorId) != Actor.Id) throw new UnauthorizedAccessException(); }
    private void CanRead(StudyCourse c)
    {
        if (Actor.Role != Role.Admin && !(Actor.Role == Role.Learner && c.LearnerId == Actor.Id)
            && !(Actor.Role == Role.Mentor && (c.MentorId ?? c.Cohort?.MentorId) == Actor.Id)) throw new UnauthorizedAccessException();
    }
    private static bool HasConfirmedCourseAccess(StudyCourse c)
        => c.PaymentStatus is "Paid" or "PartiallyRefunded"
           && c.Status is "Ready" or "Active" or "Completed" or "Transferred";

    private static bool CanJoinCohortSession(StudyCourse course, int? availabilityId)
    {
        var cohort = course.Cohort;
        if (!availabilityId.HasValue || cohort is null || !HasConfirmedCourseAccess(course) || course.Status is "Completed" or "Transferred"
            || cohort.EnrollmentClosedAtUtc is null || cohort.Status is "Draft" or "Cancelled" or "Completed")
            return false;

        var validSessions = cohort.Sessions
            .Where(s => s.Availability is not null && s.Availability.IsApproved && !s.Availability.IsDeleted
                && s.Availability.RejectedAt == null)
            .OrderBy(s => s.Number)
            .ToList();
        var nextSession = validSessions.FirstOrDefault(s => s.Status is null or "Scheduled" or "InProgress");
        return nextSession is not null && nextSession.AvailabilityId == availabilityId
            && nextSession.Availability.RoomId != Guid.Empty
            && !validSessions.Any(s => s.Status == "InProgress" && s.Id != nextSession.Id)
            && !validSessions.Any(s => s.Number < nextSession.Number
                && s.Status is not ("Completed" or "Cancelled" or "Rescheduled"));
    }

    private static bool IsActiveRosterEnrollment(StudyCourse c)
        => c.PaymentStatus is "Paid" or "PartiallyRefunded"
           && c.Status is "Ready" or "Active" or "Completed";

    private static bool IsActivePendingHold(StudyCourse c, DateTime nowUtc)
        => c.PaymentStatus == "Pending"
           && c.Status == "PendingPayment"
           && c.PaymentExpiresAt > nowUtc;

    private static bool IsVisibleInLearnerCourseList(StudyCourse c, DateTime nowUtc)
        => IsActivePendingHold(c, nowUtc) || HasConfirmedCourseAccess(c) || (c.Status == "PaymentReview" && c.PaymentStatus == "Paid");

    private static List<StudyCourse> FilterAndDeduplicateRosterCourses(
        IEnumerable<StudyCourse> source,
        Role actorRole,
        DateTime nowUtc)
    {
        var eligible = actorRole switch
        {
            Role.Mentor => source.Where(c => IsActiveRosterEnrollment(c)
                || (c.CohortId.HasValue && IsActivePendingHold(c, nowUtc))),
            Role.Admin => source.Where(c => IsActiveRosterEnrollment(c) || IsActivePendingHold(c, nowUtc)),
            _ => source.Where(c => IsVisibleInLearnerCourseList(c, nowUtc)),
        };

        int PriorityOf(StudyCourse c)
        {
            if (IsActiveRosterEnrollment(c)) return 0;
            if (HasConfirmedCourseAccess(c)) return 1;
            return 2;
        }

        var result = new List<StudyCourse>();
        var cohortGroups = new Dictionary<(int CohortId, int LearnerId), StudyCourse>();

        foreach (var course in eligible)
        {
            if (!course.CohortId.HasValue)
            {
                result.Add(course);
                continue;
            }

            var key = (course.CohortId.Value, course.LearnerId);
            if (!cohortGroups.TryGetValue(key, out var existing))
            {
                cohortGroups[key] = course;
                continue;
            }

            var existingPriority = PriorityOf(existing);
            var candidatePriority = PriorityOf(course);
            if (candidatePriority < existingPriority || (candidatePriority == existingPriority && course.Id > existing.Id))
            {
                cohortGroups[key] = course;
            }
        }

        result.AddRange(cohortGroups.Values);
        return result
            .OrderBy(PriorityOf)
            .ThenByDescending(c => c.Id)
            .ToList();
    }

    private async Task TryVoidPaymentLinkBestEffortAsync(long orderCode, string reason, CancellationToken ct)
    {
        try
        {
            await payments.CancelPaymentLinkAsync(orderCode, reason, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Best-effort PayOS link cancellation failed for order {OrderCode}", orderCode);
        }
    }
    private IQueryable<StudyCourse> Details => uow.StudyCourses.Query().Include(x => x.CertificateLevel)
        .Include(x => x.Learner).Include(x => x.Mentor).Include(x => x.Cohort).ThenInclude(c => c!.Sessions)
            .ThenInclude(s => s.Availability).Include(x => x.GroupPolicy)
        .Include(x => x.Sessions).Include(x => x.Homework).Include(x => x.RetakeRequests).Include(x => x.Audit).AsSplitQuery();
    private void Audit(StudyCourse c, string action, string detail)
        => c.Audit.Add(new() { ActorId = Actor.Id, Action = action, Detail = detail });
    private static void AuditVerifiedPayment(StudyCourse c, string action, string detail)
        => c.Audit.Add(new() { ActorId = 0, Action = action, Detail = detail });
    private static void Active(StudyCourse c) => Require(c.Status == "Active" && c.PaymentStatus is "Paid" or "PartiallyRefunded", "Khóa chưa hoạt động hoặc đã chốt dữ liệu.");

    private async Task<ApiResponse<object>> Run(Func<Task<object>> action)
    {
        try { return ApiResponse<object>.Success(await action()); }
        catch (UnauthorizedAccessException) { return ApiResponse<object>.Fail("Bạn không có quyền thực hiện thao tác này.", HttpStatusCode.Forbidden); }
        catch (CourseRuleException ex) { return ex.Code is null ? ApiResponse<object>.Fail(ex.Message, ex.Status) : ApiResponse<object>.Fail(ex.Message, ex.Status, ex.Code); }
        catch (PaymentGatewayException ex)
        {
            logger?.LogWarning(ex, "PayOS gateway call failed during StudyCourse operation: {Failure} ({ProviderCode})", ex.Failure, ex.ProviderCode);
            return ApiResponse<object>.Fail(
                string.IsNullOrWhiteSpace(ex.Message) ? "Cổng thanh toán PayOS tạm thời không phản hồi. Vui lòng thử lại sau ít phút." : ex.Message,
                HttpStatusCode.BadGateway,
                "PAYMENT_GATEWAY_ERROR");
        }
        catch (DbUpdateConcurrencyException) { return ApiResponse<object>.Fail("Dữ liệu vừa thay đổi. Hãy tải lại.", HttpStatusCode.Conflict); }
        catch (DbUpdateException ex) when (SqlStateOf(ex) == "23505")
        { return ApiResponse<object>.Fail("Yêu cầu đã được xử lý hoặc dữ liệu bị trùng. Vui lòng tải lại.", HttpStatusCode.Conflict, "DUPLICATE_REQUEST"); }
        catch (DbUpdateException ex) when (SqlStateOf(ex) == "23P01")
        { return ApiResponse<object>.Fail("Lịch dạy bị trùng với lịch đã xác nhận. Vui lòng chọn khung giờ khác.", HttpStatusCode.Conflict, "MENTOR_SCHEDULE_CONFLICT"); }
        catch (DbUpdateException) { return ApiResponse<object>.Fail("Yêu cầu ghi danh bị xung đột dữ liệu hoặc vượt sức chứa.", HttpStatusCode.Conflict); }
    }
    private static string? SqlStateOf(Exception ex)
    {
        for (var e = ex.InnerException; e is not null; e = e.InnerException)
            if (e is System.Data.Common.DbException db && !string.IsNullOrEmpty(db.SqlState)) return db.SqlState;
        return null;
    }
    // Kiểm tra trùng lịch dạy chuẩn duy nhất; ném lỗi miền 409 với thông điệp đầu tiên.
    private IMentorTeachingConflictService TeachingConflicts => teachingConflicts ??= new MentorTeachingConflictService(uow, groupPolicies);
    private async Task EnsureNoTeachingConflictAsync(int mentorId, IReadOnlyList<ProposedTeachingInterval> proposed,
        TeachingConflictOptions? options, CancellationToken ct)
    {
        var report = await TeachingConflicts.CheckAsync(mentorId, proposed, options, ct);
        if (!report.IsValid) throw new CourseRuleException(report.First!.Message, HttpStatusCode.Conflict, report.First.Code);
    }
    private Task<ApiResponse<object>> Change(
        int id,
        Func<StudyCourse, Task<object>> change,
        CancellationToken ct,
        Func<Task>? postCommit = null) => Run(async () =>
    {
        object result = new { };
        await uow.ExecuteInTransactionAsync(async token =>
        {
            var locked = await uow.StudyCourses.LockAsync(id, token);
            Require(locked is not null, "Không tìm thấy khóa học.");
            var course = await Details.SingleAsync(x => x.Id == id, token);
            CanRead(course);
            result = await change(course);
            await uow.SaveChangesAsync(token);
        }, ct);
        if (postCommit is not null)
            await postCommit();
        return result;
    });

    public Task<ApiResponse<object>> CatalogAsync(CancellationToken ct) => Run(async () =>
        await uow.CertificateLevels.Query().Include(x => x.CertificateType)
            .Where(x => !x.IsDeleted && !x.CertificateType.IsDeleted && x.CertificateType.IsActive).OrderBy(x => x.SortOrder)
            .Select(x => new { x.Id, x.Code, x.Description, CertificateType = x.CertificateType.Name }).ToListAsync(ct));

    public Task<ApiResponse<object>> PlansAsync(CancellationToken ct) => Run(async () =>
    {
        if (Actor.Role != Role.Admin) return (object)new List<object>();
        var policy = await EffectiveGroupPolicyAsync(DateTime.UtcNow, ct);
        _ = policy;
        var rows = await uow.StudyCoursePlans.Query().Include(x => x.CertificateLevel)
            .Where(x => !x.CertificateLevel.IsDeleted && !x.CertificateLevel.CertificateType.IsDeleted)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.Name, x.CertificateLevelId, Level = x.CertificateLevel.Code,
                x.DurationMonths, x.SessionsPerWeek, x.SessionMinutes, x.TotalSessions, x.RetakeClaimDays,
                x.Price, x.IsPublished, x.Revision, x.SessionType, x.Capacity, x.TargetExamDate }).ToListAsync(ct);
        return rows.Select(x => new
        {
            x.Id, x.Name, x.CertificateLevelId, x.Level, x.DurationMonths, x.SessionsPerWeek, x.SessionMinutes, x.TotalSessions,
            x.RetakeClaimDays, x.Price, x.IsPublished, x.Revision, x.SessionType, x.Capacity, x.TargetExamDate,
            TotalTeachingHours = TotalTeachingHoursOf(x.TotalSessions, x.SessionMinutes)
        }).ToList();
    });

    internal static decimal? TotalTeachingHoursOf(int? totalSessions, int? sessionMinutes)
        => totalSessions.HasValue && sessionMinutes.HasValue ? totalSessions.Value * sessionMinutes.Value / 60m : null;

    private async Task<MentorGroupPolicy> EffectiveGroupPolicyAsync(DateTime atUtc, CancellationToken ct)
    {
        if (groupPolicies is null)
            return DefaultGroupPolicy();
        var effective = await groupPolicies.GetEffectiveAsync(atUtc, ct);
        Rule(effective is not null, "GROUP_POLICY_UNAVAILABLE",
            "Hệ thống chưa có chính sách lớp học nhóm đang có hiệu lực. Vui lòng liên hệ Quản trị viên.",
            HttpStatusCode.ServiceUnavailable);
        return effective!;
    }

    internal static MentorGroupPolicy DefaultGroupPolicy() => new()
    {
        Version = 0, MaxLearners = 4, SessionMinutes = 90, RestMinutes = 15,
        MinimumPreparationDays = 1, MinimumPublishedEnrollmentDays = 7,
        CancellationLeadHours = 24, ReschedulingLeadHours = 24, MentorReplacementLeadHours = 24,
        CheckoutHoldMinutes = 10, HomeworkDeadlineDays = 7, PlacementAttemptLimit = 2,
        RemediationCompletionThresholdPercent = 90m, RemediationThresholdComparison = ">", KpiReportingPeriodDays = 30
    };

    public Task<ApiResponse<object>> SavePlanAsync(int? id, SaveCoursePlan r, CancellationToken ct) => Run(() =>
    {
        Admin();
        // Keep historical plans readable for Admin; new classes are created directly.
        Rule(false, "LEGACY_MANUAL_COURSE_PLAN_DISABLED",
            "Lớp học mới được tạo trực tiếp theo lịch và học phí do Quản trị viên nhập; không còn tạo gói lớp nhóm.",
            HttpStatusCode.Conflict);
        return Task.FromResult<object>(new { Id = id ?? 0 });
    });

    public Task<ApiResponse<object>> CoursesAsync(CancellationToken ct) => Run(async () =>
    {
        var actor = Actor;
        var nowUtc = DateTime.UtcNow;
        var courses = await Details.Where(x => actor.Role == Role.Admin ||
            (actor.Role == Role.Learner && x.LearnerId == actor.Id)
            || (actor.Role == Role.Mentor && (x.Cohort != null ? x.Cohort.MentorId == actor.Id : x.MentorId == actor.Id)))
            .OrderByDescending(x => x.Id).ToListAsync(ct);
        var isLearner = actor.Role == Role.Learner;
        var isMentor = actor.Role == Role.Mentor;
        courses = FilterAndDeduplicateRosterCourses(courses, actor.Role, nowUtc);
        var retaken = await uow.StudyCourses.Query().Where(x => x.RetakeOfId.HasValue).Select(x => x.RetakeOfId!.Value).ToListAsync(ct);
        var cohortCourseIds = courses.Where(c => c.CohortId.HasValue).Select(c => c.Id).ToList();
        var cohortAssignmentsByCourse = cohortCourseIds.Count == 0
            ? new Dictionary<int, List<HomeworkAssignment>>()
            : (await uow.HomeworkAssignments.Query().AsNoTracking()
                .Include(h => h.Submission)
                .Where(h => !h.IsDeleted && h.StudyCourseId.HasValue && cohortCourseIds.Contains(h.StudyCourseId.Value))
                .ToListAsync(ct))
                .GroupBy(h => h.StudyCourseId!.Value)
                .ToDictionary(g => g.Key, g => g.ToList());
        var fallbackPolicy = cohortCourseIds.Count > 0 && courses.Any(c => c.GroupPolicy is null) && groupPolicies is not null
            ? await groupPolicies.GetEffectiveAsync(nowUtc, ct)
            : null;
        var distinctCohortIds = courses
            .Where(c => c.CohortId.HasValue)
            .Select(c => c.CohortId!.Value)
            .Distinct()
            .ToList();
        var cohortMetaById = await LoadCohortLifecycleMetaAsync(distinctCohortIds, nowUtc, ct);
        return courses.Select(c =>
        {
            var canSeeInternal = isLearner
                ? HasConfirmedCourseAccess(c)
                : (!isMentor || IsActiveRosterEnrollment(c));
            return View(
                c,
                canSeeInternal && retaken.Contains(c.Id),
                canSeeInternal ? (c.GroupPolicy ?? (c.CohortId.HasValue ? fallbackPolicy : null)) : null,
                canSeeInternal && c.CohortId.HasValue ? cohortAssignmentsByCourse.GetValueOrDefault(c.Id) : null,
                includeInternalDetails: canSeeInternal,
                includeFinancialDetails: !isMentor,
                includeHoldDetails: isMentor && c.CohortId.HasValue && IsActivePendingHold(c, nowUtc),
                cohortMeta: c.CohortId.HasValue ? cohortMetaById.GetValueOrDefault(c.CohortId.Value) : null,
                includeAdminLearnerStatus: Actor.Role == Role.Admin);
        }).ToList();
    });

    public Task<ApiResponse<object>> DetailAsync(int id, CancellationToken ct) => Run(async () =>
    {
        var c = await Details.SingleOrDefaultAsync(x => x.Id == id, ct);
        Require(c is not null, "Không tìm thấy khóa học."); CanRead(c!);
        if (Actor.Role == Role.Learner)
        {
            Rule(HasConfirmedCourseAccess(c!), "PAYMENT_REQUIRED",
                "Vui lòng hoàn tất thanh toán để truy cập không gian lớp học.",
                HttpStatusCode.Forbidden);
        }
        else if (Actor.Role == Role.Mentor)
        {
            Rule(IsActiveRosterEnrollment(c!), "ENROLLMENT_NOT_CONFIRMED",
                "Chỉ được xem hồ sơ học viên đã ghi danh hợp lệ.",
                HttpStatusCode.Forbidden);
        }
        var effectivePolicy = c!.GroupPolicy;
        List<HomeworkAssignment>? cohortAssignments = null;
        CohortLifecycleMeta? cohortMeta = null;
        if (c.CohortId.HasValue)
        {
            var nowUtc = DateTime.UtcNow;
            effectivePolicy ??= groupPolicies is null
                ? null
                : await groupPolicies.GetEffectiveAsync(c.StartsAt ?? c.Cohort?.StartsAt ?? nowUtc, ct);
            cohortAssignments = await uow.HomeworkAssignments.Query().AsNoTracking()
                .Include(h => h.Submission)
                .Where(h => !h.IsDeleted && h.StudyCourseId == c.Id)
                .ToListAsync(ct);
            var cohortMetaById = await LoadCohortLifecycleMetaAsync([c.CohortId.Value], nowUtc, ct);
            cohortMeta = cohortMetaById.GetValueOrDefault(c.CohortId.Value);
            if ((Actor.Role == Role.Learner || Actor.Role == Role.Mentor)
                && cohortMeta is not null
                && !cohortMeta.CohortIsWorkspaceOpen)
            {
                Rule(false, "WORKSPACE_NOT_OPEN",
                    "Lớp học chưa mở. Bạn có thể xem thông tin lớp trước nhé.",
                    HttpStatusCode.Conflict);
            }
        }
        return View(
            c,
            await uow.StudyCourses.Query().AnyAsync(x => x.RetakeOfId == id, ct),
            effectivePolicy,
            cohortAssignments,
            includeInternalDetails: true,
            includeFinancialDetails: Actor.Role != Role.Mentor,
            cohortMeta: cohortMeta,
            includeAdminLearnerStatus: Actor.Role == Role.Admin);
    });

    private sealed record CohortLifecycleMeta(
        string? CohortStatus,
        int? CohortCapacity,
        int CohortConfirmedEnrolledCount,
        DateTime? CohortEnrollmentClosesAtUtc,
        DateTime? CohortEnrollmentClosedAtUtc,
        bool CohortIsWorkspaceOpen,
        int? CohortCourseDurationWeeks,
        DateTime? CohortFirstSessionStartUtc,
        string? CohortCancellationReason,
        DateTime? CohortCancelledAtUtc);

    private async Task<Dictionary<int, CohortLifecycleMeta>> LoadCohortLifecycleMetaAsync(
        IReadOnlyCollection<int> cohortIds,
        DateTime nowUtc,
        CancellationToken ct)
    {
        if (cohortIds.Count == 0)
            return new Dictionary<int, CohortLifecycleMeta>();

        var cohorts = await uow.StudyCohorts.Query().AsNoTracking()
            .Include(x => x.GroupPolicy)
            .Include(x => x.Enrollments).ThenInclude(e => e.Sessions)
            .Include(x => x.Sessions).ThenInclude(s => s.Availability).ThenInclude(a => a.GroupPolicy)
            .AsSplitQuery()
            .Where(x => cohortIds.Contains(x.Id))
            .ToListAsync(ct);

        if (cohorts.Count == 0)
            return new Dictionary<int, CohortLifecycleMeta>();

        var proposalIds = cohorts
            .Where(x => x.SourceProposalId.HasValue)
            .Select(x => x.SourceProposalId!.Value)
            .Distinct()
            .ToList();

        var proposalWeeksById = proposalIds.Count == 0
            ? new Dictionary<int, int>()
            : await uow.MentorTeachingProposals.Query().AsNoTracking()
                .Where(p => proposalIds.Contains(p.Id) && p.CourseDurationWeeks > 0)
                .ToDictionaryAsync(p => p.Id, p => p.CourseDurationWeeks, ct);

        var fallbackPolicy = cohorts.Any(x => x.GroupPolicy is null) && groupPolicies is not null
            ? await groupPolicies.GetEffectiveAsync(nowUtc, ct)
            : null;

        var result = new Dictionary<int, CohortLifecycleMeta>(cohorts.Count);
        foreach (var x in cohorts)
        {
            var effectiveCapacity = x.CapacitySnapshot is int snapCap && snapCap > 0 ? snapCap : x.Capacity;
            var confirmedEnrollments = x.Enrollments
                .Where(c => c.PaymentStatus is "Paid" or "PartiallyRefunded"
                    && c.Status is "Ready" or "Active" or "Completed")
                .ToList();
            var confirmedCount = confirmedEnrollments
                .Select(c => c.LearnerId)
                .Distinct()
                .Count();

            var cohortPolicy = x.GroupPolicy
                ?? x.Sessions.Select(s => s.Availability.GroupPolicy).FirstOrDefault(p => p is not null)
                ?? fallbackPolicy;

            var enrollmentClosesAtUtc = EnrollmentCutoffUtc(x, fallbackPolicy);
            var firstSessionStartUtc = x.Sessions
                .Where(s => s.Availability is not null
                    && s.Availability.IsApproved
                    && !s.Availability.IsDeleted
                    && s.Availability.RejectedAt == null)
                .OrderBy(s => s.Availability.StartTime)
                .Select(s => (DateTime?)s.Availability.StartTime)
                .FirstOrDefault() ?? x.StartsAt;

            var hasAnyCompletedSession = confirmedEnrollments
                .SelectMany(c => c.Sessions)
                .Any(cs => cs.Status is "Present" or "Absent" or "ExcusedAbsent" or "Completed");
            var isCohortActiveOrPublished = !string.Equals(x.Status, "Cancelled", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(x.Status, "Draft", StringComparison.OrdinalIgnoreCase);
            var isEnrollmentClosed = string.Equals(x.Status, "Completed", StringComparison.OrdinalIgnoreCase)
                || x.EnrollmentClosedAtUtc.HasValue
                || hasAnyCompletedSession
                || enrollmentClosesAtUtc <= nowUtc
                || firstSessionStartUtc <= nowUtc
                || x.StartsAt <= nowUtc;
            var isWorkspaceOpen = isCohortActiveOrPublished && confirmedCount >= 1 && isEnrollmentClosed;

            var courseDurationWeeks = x.CourseDurationWeeks > 0
                ? x.CourseDurationWeeks
                : (x.SourceProposalId.HasValue
                    && proposalWeeksById.TryGetValue(x.SourceProposalId.Value, out var pw)
                    && pw > 0
                    ? pw
                    : 1);

            result[x.Id] = new CohortLifecycleMeta(
                CohortStatus: x.Status,
                CohortCapacity: effectiveCapacity,
                CohortConfirmedEnrolledCount: confirmedCount,
                CohortEnrollmentClosesAtUtc: enrollmentClosesAtUtc,
                CohortEnrollmentClosedAtUtc: x.EnrollmentClosedAtUtc,
                CohortIsWorkspaceOpen: isWorkspaceOpen,
                CohortCourseDurationWeeks: courseDurationWeeks,
                CohortFirstSessionStartUtc: firstSessionStartUtc,
                CohortCancellationReason: x.CancellationReason,
                CohortCancelledAtUtc: x.CancelledAtUtc);
        }

        return result;
    }

    private object View(
        StudyCourse c,
        bool retaken,
        MentorGroupPolicy? policy = null,
        IReadOnlyCollection<HomeworkAssignment>? cohortAssignments = null,
        bool includeInternalDetails = true,
        bool includeFinancialDetails = true,
        CohortLifecycleMeta? cohortMeta = null,
        bool includeHoldDetails = false,
        bool includeAdminLearnerStatus = false) => new
    {
        c.Id, c.Name, c.PlanId, c.PlanRevision, c.CohortId, CohortName = c.Cohort?.Name,
        c.SessionType, c.TargetExamDate, c.CertificateLevelId, Level = c.CertificateLevel?.Code,
        c.LearnerId, LearnerName = $"{c.Learner?.FirstName} {c.Learner?.LastName}".Trim(),
        LearnerAvatarUrl = c.Learner?.AvatarUrl,
        LearnerIsActive = includeAdminLearnerStatus && c.Learner is not null ? !c.Learner.IsDeleted : (bool?)null,
        EnrolledAtUtc = c.PaymentConfirmedAtUtc ?? c.CreatedAt,
        c.MentorId, MentorName = $"{c.Mentor?.FirstName} {c.Mentor?.LastName}".Trim(),
        MentorAvatarUrl = c.Mentor?.AvatarUrl,
        CohortStatus = cohortMeta?.CohortStatus ?? c.Cohort?.Status,
        CohortCapacity = cohortMeta?.CohortCapacity ?? c.CapacitySnapshot ?? c.Cohort?.CapacitySnapshot ?? c.Cohort?.Capacity,
        CohortConfirmedEnrolledCount = cohortMeta?.CohortConfirmedEnrolledCount,
        CohortEnrollmentClosesAtUtc = cohortMeta?.CohortEnrollmentClosesAtUtc,
        CohortEnrollmentClosedAtUtc = cohortMeta?.CohortEnrollmentClosedAtUtc ?? c.Cohort?.EnrollmentClosedAtUtc,
        CohortIsWorkspaceOpen = cohortMeta?.CohortIsWorkspaceOpen,
        CohortCourseDurationWeeks = cohortMeta?.CohortCourseDurationWeeks,
        CohortFirstSessionStartUtc = cohortMeta?.CohortFirstSessionStartUtc,
        CohortCancellationReason = cohortMeta?.CohortCancellationReason ?? c.Cohort?.CancellationReason,
        CohortCancelledAtUtc = cohortMeta?.CohortCancelledAtUtc ?? c.Cohort?.CancelledAtUtc,
        c.DurationMonths, c.SessionsPerWeek, c.TotalSessions, c.SessionMinutes,
        Amount = includeFinancialDetails ? c.Amount : 0m,
        Currency = includeFinancialDetails ? c.Currency : null,
        PaymentStatus = (includeFinancialDetails || includeHoldDetails) ? c.PaymentStatus : null,
        RefundedAmount = includeFinancialDetails ? c.RefundedAmount : 0m,
        RefundedAtUtc = includeFinancialDetails ? c.RefundedAtUtc : (DateTime?)null,
        c.Status, c.StartsAt, c.EndsAt, c.CompletedAt, c.RetakeOfId, c.RetakeClaimDays,
        CheckoutUrl = includeFinancialDetails ? c.CheckoutUrl : null,
        PaymentExpiresAt = (includeFinancialDetails || includeHoldDetails) ? c.PaymentExpiresAt : (DateTime?)null,
        PaymentConfirmedAtUtc = includeFinancialDetails ? c.PaymentConfirmedAtUtc : (DateTime?)null,
        PaymentReviewReason = includeFinancialDetails ? c.PaymentReviewReason : null,
        PaymentState = (includeFinancialDetails || includeHoldDetails) ? PaymentStateOf(c, DateTime.UtcNow) : null,
        c.MinimumHomeworkPercent, c.MaximumAbsencePercent,
        Eligibility = includeInternalDetails ? CourseRetakePolicy.Evaluate(c, retaken, policy, cohortAssignments) : null,
        Sessions = includeInternalDetails
            ? c.Sessions.OrderBy(x => x.Number).ThenBy(x => x.Attempt).Select(x => (object)new {
                x.Id, x.Number, x.Attempt, x.AvailabilityId, x.ScheduledAt, x.Status, x.Note, x.MeetingUrl, x.ConfirmedAt,
                ClassSessionId = c.Cohort?.Sessions.FirstOrDefault(s => s.AvailabilityId == x.AvailabilityId)?.Id,
                RoomId = c.Cohort?.Sessions.FirstOrDefault(s => s.AvailabilityId == x.AvailabilityId)?.Availability?.RoomId,
                LifecycleStatus = c.Cohort?.Sessions.FirstOrDefault(s => s.AvailabilityId == x.AvailabilityId)?.Status
                    ?? (c.CohortId.HasValue ? "Unknown" : null),
                ActualStartedAtUtc = c.Cohort?.Sessions.FirstOrDefault(s => s.AvailabilityId == x.AvailabilityId)?.ActualStartedAtUtc,
                ActualEndedAtUtc = c.Cohort?.Sessions.FirstOrDefault(s => s.AvailabilityId == x.AvailabilityId)?.ActualEndedAtUtc,
                EndTime = c.Cohort?.Sessions.FirstOrDefault(s => s.AvailabilityId == x.AvailabilityId)?.Availability?.EndTime,
                // Thời điểm chốt thực tế: kết quả lưu trong buổi chốt khi kết thúc buổi; kết quả bổ sung chốt ngay khi lưu.
                AttendanceLockedAtUtc = AttendanceLockedAt(x, c.Cohort?.Sessions.FirstOrDefault(s => s.AvailabilityId == x.AvailabilityId)),
                CanJoinRoom = CanJoinCohortSession(c, x.AvailabilityId)
            }).ToArray()
            : [],
        Homework = includeInternalDetails
            ? c.Homework.OrderBy(x => x.DueAt).Select(x => (object)new {
                x.Id, x.Title, x.Instructions, x.Required, x.DueAt, x.Submission, x.SubmittedAt, x.Passed, x.ReviewedAt, x.Feedback }).ToArray()
            : [],
        Requests = includeInternalDetails
            ? c.RetakeRequests.OrderByDescending(x => x.Id).Select(x => (object)new {
                x.Id, x.Status, x.ExamDate, x.ResultPublishedAt, x.Reason, x.SubmittedAt, x.ReviewedAt, x.Response,
                x.EligibilitySnapshot, x.MentorSupportPlan, x.MentorSupportPlanAtUtc }).ToArray()
            : [],
        Audit = includeInternalDetails
            ? c.Audit.OrderByDescending(x => x.Id).Select(x => (object)new { x.ActorId, x.Action, x.Detail, x.At }).ToArray()
            : []
    };

    public async Task<ApiResponse<object>> EnrollCohortAsync(int cohortId, EnrollCohortRequest r, CancellationToken ct)
    {
        var confirmedCount = await uow.StudyCohorts.Query().AsNoTracking()
            .Where(x => x.Id == cohortId)
            .Select(x => x.Enrollments.Count(e =>
                (e.PaymentStatus == "Paid" || e.PaymentStatus == "PartiallyRefunded")
                && (e.Status == "Ready" || e.Status == "Active" || e.Status == "Completed")))
            .FirstOrDefaultAsync(ct);
        if (confirmedCount == 0 && enrollmentDeadlines is not null)
        {
            await enrollmentDeadlines.ProcessCohortIfPastCutoffAsync(cohortId, ct);
        }
        if (!await uow.StudyCohorts.Query().AnyAsync(x => x.Id == cohortId, ct))
            return ApiResponse<object>.Fail("Không tìm thấy lớp học.", HttpStatusCode.NotFound);
        return await PurchaseAsync(new PurchaseCourse(null, r.IdempotencyKey, cohortId, r.EntitlementReference), ct);
    }

    public Task<ApiResponse<object>> PurchaseAsync(PurchaseCourse r, CancellationToken ct) => Run(async () =>
    {
        if (Actor.Role != Role.Learner) throw new UnauthorizedAccessException();
        Require(r.IdempotencyKey != Guid.Empty, "Thiếu mã giao dịch.");
        StudyCourse? course = null;
        var resumed = false;
        var entitlementMode = new GroupEnrollmentEntitlementDecision(true, RequiresCheckout: true);
        await uow.ExecuteInTransactionAsync(async token =>
        {
            await uow.StudyCourses.LockPurchaseAsync(Actor.Id, r.IdempotencyKey, token);
            course = await uow.StudyCourses.Query().SingleOrDefaultAsync(x => x.LearnerId == Actor.Id && x.PurchaseKey == r.IdempotencyKey, token);
            if (course is not null)
            {
                RequireConflict(course.CohortId == r.CohortId, "Mã giao dịch đã dùng cho lớp khác.");
                entitlementMode = new GroupEnrollmentEntitlementDecision(true, RequiresCheckout: course.PaymentStatus == "Pending");
                return;
            }
            Rule(r.CohortId.HasValue, "COHORT_REQUIRED", "Chọn lớp học để đăng ký.", HttpStatusCode.Conflict);
            await uow.StudyCourses.LockScheduleAsync(Actor.Id, Actor.Id, token);
            await uow.StudyCourses.LockCohortAsync(r.CohortId!.Value, token);
            var cohort = await uow.StudyCohorts.Query()
                .Include(x => x.GroupPolicy)
                .Include(x => x.Sessions).ThenInclude(x => x.Availability).ThenInclude(x => x.GroupPolicy)
                .Include(x => x.Enrollments).SingleOrDefaultAsync(x => x.Id == r.CohortId.Value, token);
            var now = DateTime.UtcNow;
            const string closedMessage = "Lớp học đã đóng tuyển sinh hoặc đã được hủy.";
            Rule(cohort is not null && cohort.Status == "Published", "COHORT_ENROLLMENT_CLOSED", closedMessage, HttpStatusCode.Conflict);
            var level = await uow.CertificateLevels.Query().AsNoTracking()
                .Where(x => x.Code == cohort!.Level && !x.IsDeleted && !x.CertificateType.IsDeleted && x.CertificateType.IsActive)
                .Select(x => new { x.Id }).FirstOrDefaultAsync(token);
            Rule(level is not null, "COHORT_LEVEL_INVALID", "Cấp độ lớp không còn mở đăng ký.", HttpStatusCode.Conflict);
            int? cohortPolicyId = null;
            int? cohortPolicyVersion = null;
            int? cohortCapacitySnapshot = null;
            DateTime? checkoutExpiresAt = null;
            // Thời gian giữ chỗ do Admin cấu hình trong chính sách hiện hành (mặc định 10 phút).
            var holdPolicy = groupPolicies is null ? null : await groupPolicies.GetEffectiveAsync(DateTime.UtcNow, token);
            var holdMinutes = holdPolicy?.CheckoutHoldMinutes is int configuredHold and > 0 ? configuredHold : 10;
            if (cohort is not null)
            {
                Rule(EnrollmentCutoffUtc(cohort!, holdPolicy) > now, "COHORT_ENROLLMENT_CLOSED", closedMessage, HttpStatusCode.Conflict);
                Rule(!cohort!.Sessions.Any() || cohort.Sessions.Min(s => s.Availability.StartTime) > now,
                    "COHORT_ENROLLMENT_CLOSED", closedMessage, HttpStatusCode.Conflict);
                // Bấm lặp (mã giao dịch mới) khi đơn cũ còn hạn: trả lại đơn đang chờ, không tạo checkout trùng.
                var resumable = cohort.Enrollments
                    .Where(x => x.LearnerId == Actor.Id && x.PaymentStatus == "Pending" && x.PaymentExpiresAt > now)
                    .OrderByDescending(x => x.Id).FirstOrDefault();
                if (resumable is not null)
                {
                    course = resumable;
                    resumed = true;
                    entitlementMode = new GroupEnrollmentEntitlementDecision(true, RequiresCheckout: true);
                    return;
                }
                var policySlots = cohort.Sessions.Where(s => s.Availability.GroupPolicyId.HasValue).Select(s => s.Availability).ToList();
                if (policySlots.Count > 0)
                {
                    var decision = (groupEntitlementContract ?? new GroupEnrollmentEntitlementContract())
                        .EvaluateGroupEnrollment(cohort, Actor.Id, r.EntitlementReference);
                    if (!string.IsNullOrWhiteSpace(r.EntitlementReference))
                        Rule(decision.IsAuthorized, "COHORT_ENTITLEMENT_INVALID",
                            decision.ErrorMessage ?? "Mã quyền ghi danh lớp nhóm không hợp lệ.", HttpStatusCode.Conflict);
                    // Có quyền do Admin cấp -> ghi danh trực tiếp; chưa có -> tạo đơn thanh toán PayOS (giá lấy từ gói trong DB).
                    entitlementMode = decision.IsAuthorized
                        ? decision
                        : new GroupEnrollmentEntitlementDecision(true, RequiresCheckout: true);
                    var policy = policySlots[0].GroupPolicy;
                    if (policy is not null)
                    {
                        Rule((cohort.CapacitySnapshot ?? cohort.Capacity) <= policy.MaxLearners, "COHORT_POLICY_CAPACITY",
                            "Sĩ số lớp vượt giới hạn chính sách hiện hành.", HttpStatusCode.Conflict);
                        cohortPolicyId = policy.Id;
                        cohortPolicyVersion = policy.Version;
                    }
                    else
                    {
                        cohortPolicyId = cohort.GroupPolicyId ?? policySlots[0].GroupPolicyId;
                        cohortPolicyVersion = cohort.PolicyVersionSnapshot;
                    }
                }
                cohortCapacitySnapshot = cohort.CapacitySnapshot is int capSnap && capSnap > 0 ? capSnap : cohort.Capacity;
                Rule(cohort.Sessions.All(s => s.Availability.IsApproved && !s.Availability.IsDeleted && s.Availability.RejectedAt == null && s.Availability.ChangeRequestedAt == null),
                    "COHORT_SCHEDULE_PENDING", "Lịch lớp đang chờ xử lý điều chỉnh.", HttpStatusCode.Conflict);
                var confirmedCount = cohort.Enrollments.Count(x => x.PaymentStatus is "Paid" or "PartiallyRefunded"
                    && x.Status is not ("PaymentReview" or "Cancelled" or "Transferred" or "PendingPayment" or "PaymentExpired" or "PaymentFailed"));
                var reservedCount = cohort.Enrollments.Count(x => ReservesSeat(x, now));
                if (confirmedCount >= cohortCapacitySnapshot)
                    Rule(false, "COHORT_FULL", "Lớp học đã đủ sĩ số.", HttpStatusCode.Conflict);
                else if (reservedCount >= cohortCapacitySnapshot)
                    Rule(false, "COHORT_FULL", "Tất cả chỗ còn lại đang được giữ chờ thanh toán. Vui lòng thử lại sau ít phút.", HttpStatusCode.Conflict);
                Rule(!cohort.Enrollments.Any(x => x.LearnerId == Actor.Id && ReservesSeat(x, now)),
                    "COHORT_ALREADY_ENROLLED", "Bạn đã đăng ký hoặc đang giữ chỗ lớp này.", HttpStatusCode.Conflict);
                Rule(cohort.Sessions.Count > 0 && cohort.Sessions.All(s => s.Availability.EndTime > s.Availability.StartTime),
                    "COHORT_SCHEDULE_INVALID", "Lịch lớp không hợp lệ; Quản trị viên cần kiểm tra lại lớp.", HttpStatusCode.Conflict);
                Rule(!await HasLearnerConflictAsync(Actor.Id, cohort.Sessions.Select(s => s.Availability).ToList(), 0, token),
                    "COHORT_SCHEDULE_CONFLICT", "Bạn đã có lịch hoặc đang giữ chỗ trùng giờ.", HttpStatusCode.Conflict);
                if (entitlementMode.RequiresCheckout)
                {
                    // Giữ chỗ không được kéo dài quá mốc khóa đăng ký của lớp.
                    var cutoff = EnrollmentCutoffUtc(cohort, holdPolicy);
                    Rule(cutoff - now >= TimeSpan.FromMinutes(2), "COHORT_ENROLLMENT_CLOSED",
                        "Lớp sắp khóa đăng ký; không còn đủ thời gian để thanh toán.", HttpStatusCode.Conflict);
                    var hold = now.AddMinutes(holdMinutes);
                    checkoutExpiresAt = hold < cutoff ? hold : cutoff;
                }
            }
            var grantDirectEntitlement = cohort is not null && !entitlementMode.RequiresCheckout;
            var authoritativePrice = cohort?.TotalTuitionSnapshot ?? 0m;
            Require(authoritativePrice > 0 || grantDirectEntitlement, "Học phí lớp học chưa được cấu hình hợp lệ.");
            var orderedSessions = cohort!.Sessions.OrderBy(s => s.Number).ToList();
            var sessionMinutes = (int)(orderedSessions[0].Availability.EndTime - orderedSessions[0].Availability.StartTime).TotalMinutes;
            var sessionsPerWeek = SchedulePatternOf(cohort).Select(s => s.Weekday).Distinct().Count();
            course = new StudyCourse { CohortId = cohort?.Id, MentorId = cohort?.MentorId, StartsAt = cohort?.StartsAt, EndsAt = cohort?.EndsAt,
                SessionType = "Group", LearnerId = Actor.Id, PurchaseKey = r.IdempotencyKey,
                Name = cohort.Name, CertificateLevelId = level!.Id,
                DurationMonths = Math.Max(1, (int)Math.Ceiling(cohort.CourseDurationWeeks / 4d)),
                SessionsPerWeek = sessionsPerWeek, TotalSessions = orderedSessions.Count,
                SessionMinutes = sessionMinutes,
                GroupPolicyId = cohortPolicyId ?? cohort?.GroupPolicyId,
                PolicyVersionSnapshot = cohortPolicyVersion ?? cohort?.PolicyVersionSnapshot,
                CapacitySnapshot = cohortCapacitySnapshot,
                Amount = grantDirectEntitlement ? 0 : authoritativePrice,
                Currency = "VND",
                PaymentStatus = grantDirectEntitlement ? "Paid" : "Pending",
                Status = grantDirectEntitlement ? "Active" : "PendingPayment",
                PaymentReference = entitlementMode.EntitlementReference,
                PaymentExpiresAt = grantDirectEntitlement ? null : checkoutExpiresAt ?? DateTime.UtcNow.AddMinutes(holdMinutes),
                OrderSnapshot = CohortOrderSnapshot(cohort, authoritativePrice, cohortPolicyId, cohortPolicyVersion,
                    grantDirectEntitlement ? "AdminEntitlement" : "PayOS", grantDirectEntitlement ? null : holdMinutes) };
            if (grantDirectEntitlement && cohort is not null)
                AddCohortSessions(course, cohort);
            var retakeThresholdOp = holdPolicy?.RemediationThresholdComparison ?? ">";
            var retakeThresholdPct = holdPolicy?.RemediationCompletionThresholdPercent ?? 90m;
            Audit(course, grantDirectEntitlement ? "CohortEnrolled" : "PurchaseCreated",
                grantDirectEntitlement
                    ? $"Ghi danh lớp #{cohort!.Id} theo quyền học được duyệt ({entitlementMode.EntitlementReference ?? "entitlement"})."
                    : $"Đã tạo đơn ghi danh lớp #{cohort!.Id} theo học phí Admin đã đặt. Quyền học lại một lần xét minh chứng nộp bài tập về nhà đúng hạn ({retakeThresholdOp} {retakeThresholdPct:0.##}%); không xét tỷ lệ nghỉ.");
            await uow.StudyCourses.AddAsync(course, token); await uow.SaveChangesAsync(token);
            if (grantDirectEntitlement && cohort is not null
                && !string.IsNullOrWhiteSpace(entitlementMode.EntitlementReference)
                && uow.CohortEnrollmentEntitlements is not null)
            {
                var entitlement = await uow.CohortEnrollmentEntitlements.Query()
                    .AsTracking()
                    .Where(x => !x.IsDeleted
                        && x.StudyCohortId == cohort.Id
                        && x.LearnerId == Actor.Id
                        && x.Status == "Active"
                        && x.EntitlementReference == entitlementMode.EntitlementReference)
                    .OrderByDescending(x => x.Id)
                    .FirstOrDefaultAsync(token);
                if (entitlement is not null)
                {
                    entitlement.Status = "Consumed";
                    entitlement.ConsumedAtUtc = DateTime.UtcNow;
                    entitlement.ConsumedByCourseId = course.Id;
                    entitlement.ModifiedDate = DateTime.UtcNow;
                    await uow.SaveChangesAsync(token);
                }
            }
        }, ct);
        RequireConflict(course!.Id < 100_000_000, "Mã đơn vượt giới hạn.");
        RequireConflict(course.PaymentStatus is not ("Cancelled" or "Expired" or "Failed"), "Đơn ghi danh đã hủy hoặc hết hạn; hãy tạo yêu cầu mới.");
        RequireConflict(course.PaymentStatus != "Pending" || course.PaymentExpiresAt > DateTime.UtcNow, "Đơn hết hạn. Hãy tạo đơn mới.");
        if (!entitlementMode.RequiresCheckout)
        {
            if (!resumed && course.PaymentStatus == "Paid" && course.Status == "Active")
                await SendEnrollmentConfirmationEmailBestEffortAsync(course.Id, ct);
            return new { course.Id, course.CohortId, course.CheckoutUrl, course.PaymentStatus, course.Status, course.Amount, course.Currency,
                course.PaymentExpiresAt, course.CapacitySnapshot, course.PolicyVersionSnapshot, Resumed = resumed };
        }
        await uow.ExecuteInTransactionAsync(async token =>
        {
            // Đơn được tiếp tục dùng mã giao dịch gốc của nó để tuần tự hóa việc tạo link thanh toán.
            await uow.StudyCourses.LockPurchaseAsync(Actor.Id, course.PurchaseKey, token);
            var state = await uow.StudyCourses.Query().AsNoTracking().Where(x => x.Id == course.Id)
                .Select(x => new { x.PaymentStatus, x.Status, x.CheckoutUrl }).SingleAsync(token);
            course.PaymentStatus = state.PaymentStatus; course.Status = state.Status; course.CheckoutUrl = state.CheckoutUrl;
            if (state.CheckoutUrl is null && state.PaymentStatus == "Pending")
            {
                var root = settings.FrontendBaseUrl.TrimEnd('/');
                // Link PayOS hết hạn cùng lúc với thời gian giữ chỗ; mô tả ngắn gọn <= 9 ký tự chuẩn ngân hàng.
                var checkout = await payments.CreatePaymentLinkAsync(700_000_000L + course.Id, (int)course.Amount,
                    $"RP-C{course.Id}", root + $"/my-courses/?courseId={course.Id}&paymentReturn=1", root + $"/my-courses/?courseId={course.Id}&paymentCancel=1", course.PaymentExpiresAt, token);
                // Phản hồi rỗng/không hợp lệ: đơn vẫn Pending; thử lại cùng mã giao dịch sẽ tạo lại link.
                Rule(checkout is not null && Uri.TryCreate(checkout.CheckoutUrl, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps,
                    "PAYMENT_GATEWAY_INVALID_LINK", "Cổng thanh toán trả link không hợp lệ. Vui lòng thử lại.", HttpStatusCode.BadGateway);
                course.CheckoutUrl = checkout!.CheckoutUrl;
            }
            await uow.SaveChangesAsync(token);
        }, ct);
        return new { course.Id, course.CohortId, course.CheckoutUrl, course.PaymentStatus, course.Status, course.Amount, course.Currency,
            course.PaymentExpiresAt, course.CapacitySnapshot, course.PolicyVersionSnapshot, Resumed = resumed };
    });

    // Điều khoản đơn hàng bất biến chụp tại thời điểm checkout (giá, lịch, sức chứa, phiên bản chính sách).
    private static string CohortOrderSnapshot(StudyCohort cohort, decimal authoritativePrice, int? policyId, int? policyVersion, string checkoutKind,
        int? holdMinutes = null)
    {
        var hasSessions = cohort.Sessions.Count > 0;
        return JsonSerializer.Serialize(new
        {
            cohortId = cohort.Id,
            cohortRevision = cohort.Revision,
            cohortName = cohort.Name,
            level = cohort.Level,
            price = authoritativePrice,
            tuitionPerSessionSnapshot = cohort.TuitionPerSessionSnapshot,
            tuitionPolicyVersionSnapshot = cohort.TuitionPolicyVersionSnapshot,
            currency = "VND",
            totalSessions = cohort.Sessions.Count,
            sessionMinutes = cohort.Sessions.Count == 0 ? 0 : (int)(cohort.Sessions[0].Availability.EndTime - cohort.Sessions[0].Availability.StartTime).TotalMinutes,
            firstSessionUtc = hasSessions ? cohort.Sessions.Min(s => s.Availability.StartTime) : cohort.StartsAt,
            lastSessionUtc = hasSessions ? cohort.Sessions.Max(s => s.Availability.EndTime) : cohort.EndsAt,
            enrollmentCutoffUtc = EnrollmentCutoffUtc(cohort),
            capacity = cohort.Capacity,
            policyId,
            policyVersion,
            mentorId = cohort.MentorId,
            checkoutKind,
            holdMinutes
        });
    }

    public Task<ApiResponse<object>> CancelPendingEnrollmentAsync(int id, CancellationToken ct) => Run(async () =>
    {
        if (Actor.Role != Role.Learner) throw new UnauthorizedAccessException();
        object result = new { Id = id, Status = "Cancelled" };
        var shouldVoidGatewayLink = false;
        await uow.ExecuteInTransactionAsync(async token =>
        {
            var locked = await uow.StudyCourses.LockAsync(id, token);
            Require(locked is not null && locked.CohortId.HasValue && locked.LearnerId == Actor.Id,
                "Không tìm thấy lượt ghi danh của bạn.");
            if (locked!.Status == "Cancelled" && locked.PaymentStatus == "Cancelled") return;
            RequireConflict(locked.PaymentStatus == "Pending", "Đơn đã thanh toán cần Quản trị viên xem xét; không thể tự hủy hoặc hoàn tiền.");
            locked.Status = "Cancelled";
            locked.PaymentStatus = "Cancelled";
            locked.CancelledAtUtc = DateTime.UtcNow;
            locked.CancellationReason = "Hủy giữ chỗ trước khi thanh toán.";
            locked.PaymentExpiresAt = DateTime.UtcNow;
            Audit(locked, "PendingEnrollmentCancelled", "Học viên hủy giữ chỗ trước khi thanh toán; không phát sinh hoàn tiền.");
            await uow.SaveChangesAsync(token);
            shouldVoidGatewayLink = locked.Amount > 0;
        }, ct);
        if (shouldVoidGatewayLink)
            await TryVoidPaymentLinkBestEffortAsync(700_000_000L + id, "Học viên hủy giữ chỗ trước khi thanh toán", ct);
        return result;
    });

    public Task<ApiResponse<object>> CancelCohortEnrollmentAsync(int id, CancelCohortEnrollmentRequest? request, CancellationToken ct) => Run(async () =>
    {
        if (Actor.Role is not (Role.Learner or Role.Admin)) throw new UnauthorizedAccessException();
        object result = new { Id = id, Status = "Cancelled" };
        var shouldVoidGatewayLink = false;
        await uow.ExecuteInTransactionAsync(async token =>
        {
            var locked = await uow.StudyCourses.LockAsync(id, token);
            Require(locked is not null && locked.CohortId.HasValue
                && (Actor.Role == Role.Admin || locked.LearnerId == Actor.Id),
                "Không tìm thấy lượt ghi danh lớp nhóm.");
            var course = await uow.StudyCourses.Query()
                .Include(x => x.Sessions)
                .Include(x => x.Audit)
                .SingleAsync(x => x.Id == id, token);
            if (course.Status == "Cancelled")
            {
                result = new { course.Id, course.CohortId, course.Status, Idempotent = true };
                return;
            }
            if (course.PaymentStatus == "Pending")
            {
                course.Status = "Cancelled";
                course.PaymentStatus = "Cancelled";
                course.PaymentExpiresAt = DateTime.UtcNow;
                course.CancelledAtUtc = DateTime.UtcNow;
                course.CancellationReason = request?.Reason?.Trim() ?? "Hủy giữ chỗ trước khi thanh toán.";
                Audit(course, "PendingEnrollmentCancelled", course.CancellationReason);
                await uow.SaveChangesAsync(token);
                shouldVoidGatewayLink = course.Amount > 0;
                result = new { course.Id, course.CohortId, course.Status, SeatReleased = true };
                return;
            }

            // Học viên không thể tự hủy ghi danh sau khi đã thanh toán và ghi danh có hiệu lực; Admin xử lý chuyển lớp/hoàn tiền/ngoại lệ.
            Rule(Actor.Role == Role.Admin,
                "LEARNER_SELF_CANCEL_DISABLED",
                "Học viên không thể tự hủy ghi danh sau khi đã thanh toán. Vui lòng gửi yêu cầu hỗ trợ hoặc chuyển lớp để Quản trị viên xem xét.",
                HttpStatusCode.Forbidden);

            RequireConflict(course.Status is "Active" or "Ready" && course.PaymentStatus is "Paid" or "PartiallyRefunded",
                "Chỉ được hủy ghi danh còn hiệu lực.");
            await uow.StudyCourses.LockCohortAsync(course.CohortId!.Value, token);
            var now = DateTime.UtcNow;
            var reasonText = string.IsNullOrWhiteSpace(request?.Reason)
                ? "Quản trị viên hủy ghi danh theo yêu cầu/ngoại lệ; giải phóng 1 chỗ trong lớp."
                : request!.Reason!.Trim();
            Require(reasonText.Length <= 1000, "Lý do hủy tối đa 1000 ký tự.");
            course.Status = "Cancelled";
            course.CancelledAtUtc = now;
            course.CancellationReason = reasonText;
            foreach (var session in course.Sessions.Where(s => s.Status == "Scheduled"))
            {
                session.Status = "CancelledByLearner";
                session.Note = reasonText;
                session.ConfirmedById = Actor.Id;
                session.ConfirmedAt = now;
            }
            // Không tự hoàn vào sổ cái vé tư vấn 1-1 hoặc hủy lịch của học viên khác.
            Audit(course, "CohortEnrollmentCancelled", reasonText);
            if (course.PaymentStatus is "Paid" or "PartiallyRefunded")
            {
                var admins = await ActiveAdminIdsAsync(token);
                QueueNotifications(
                    $"cohort-cancel-refund-review:{course.Id}",
                    "StudyCourse",
                    course.Id.ToString(),
                    admins.Select(adminId => (
                        adminId,
                        "Quản trị viên hủy ghi danh đã thanh toán",
                        $"Ghi danh khóa \"{course.Name}\" đã được hủy bởi Quản trị viên. Vui lòng kiểm tra giao dịch hoàn tiền nếu có.",
                        "PaymentReview",
                        (string?)$"/admin/payments?stream=study_course&id={course.Id}")));
            }
            await uow.SaveChangesAsync(token);
            result = new { course.Id, course.CohortId, course.Status, SeatReleased = true };
        }, ct);
        if (shouldVoidGatewayLink)
            await TryVoidPaymentLinkBestEffortAsync(700_000_000L + id, "Học viên hủy giữ chỗ trước khi thanh toán", ct);
        return result;
    });

    public async Task<ApiResponse<object>> ConfirmPaymentAsync(int courseId, PaymentCallbackResult callback, string? reference, CancellationToken ct)
    {
        // This service method is called only after signature verification in PaymentService; it has no public controller route.
        if (!callback.IsValidSignature)
            return ApiResponse<object>.Fail("Chữ ký thanh toán không hợp lệ.", HttpStatusCode.Unauthorized, "PAYMENT_SIGNATURE_INVALID");
        return await Run(() => ApplyVerifiedCoursePaymentAsync(courseId, callback.IsSuccess, callback.Amount,
            callback.OrderCode, reference, "PayOSWebhook", ct));
    }

    public Task<ApiResponse<object>> ConfirmVerifiedPaymentStatusAsync(int courseId, PaymentLinkInformation info, CancellationToken ct)
    {
        if (!string.Equals(info.Status?.Trim(), "PAID", StringComparison.OrdinalIgnoreCase)
            || info.AmountPaid < info.Amount)
            return Task.FromResult(ApiResponse<object>.Fail("PayOS chưa xác nhận đủ tiền cho đơn này.", HttpStatusCode.Conflict));

        return Run(() => ApplyVerifiedCoursePaymentAsync(courseId, true, info.Amount,
            info.OrderCode, info.PaymentLinkId, "PayOSStatusQuery", ct));
    }

    // Lõi xử lý thanh toán ĐÃ XÁC MINH (webhook có chữ ký hợp lệ hoặc truy vấn trạng thái server-to-server).
    // Toàn bộ cấp quyền + ghi danh nằm trong một giao dịch: lỗi ở bất kỳ bước nào sẽ hoàn tác cả hai.
    private async Task<object> ApplyVerifiedCoursePaymentAsync(int courseId, bool isSuccess, decimal amount, long orderCode,
        string? reference, string source, CancellationToken ct)
    {
        object result = new { Confirmed = false };
        var sendEnrollmentEmail = false;
        var enteredPaymentReview = false;
        await uow.ExecuteInTransactionAsync(async token =>
        {
            var c = await uow.StudyCourses.LockAsync(courseId, token);
            Require(c is not null, "Không tìm thấy đơn mua khóa.");
            // Ghi danh đích của chuyển lớp ("TRANSFER:{id}"), học lại miễn phí và ghi danh theo quyền Admin cấp không bao giờ là giao dịch PayOS.
            Rule(c!.TransferredFromCourseId is null && c.RetakeOfId is null && c.Amount > 0, "PAYMENT_ORDER_NOT_PURCHASE",
                "Ghi danh này không phải đơn mua qua cổng thanh toán.", HttpStatusCode.Conflict);
            Rule(orderCode == 700_000_000L + courseId, "PAYMENT_ORDER_MISMATCH", "Mã thanh toán không khớp đơn mua.", HttpStatusCode.Conflict);
            Rule(amount == c.Amount, "PAYMENT_AMOUNT_MISMATCH", "Số tiền không khớp đơn mua.", HttpStatusCode.Conflict);
            if (c.PaymentStatus is "Paid" or "PartiallyRefunded" or "Refunded")
            {
                // Webhook trùng lặp: không cấp quyền, ghi danh hoặc cộng doanh thu lần hai.
                result = new { Confirmed = true, Idempotent = true, c.Status, c.PaymentStatus };
                return;
            }
            var now = DateTime.UtcNow;
            if (!isSuccess)
            {
                if (c.PaymentStatus == "Pending")
                {
                    c.PaymentStatus = "Failed"; c.Status = "PaymentFailed"; c.PaymentExpiresAt = now;
                    AuditVerifiedPayment(c, "PaymentFailed", $"Cổng thanh toán báo giao dịch không thành công ({source}); giải phóng giữ chỗ.");
                    await uow.SaveChangesAsync(token);
                }
                result = new { Confirmed = false, Idempotent = false, c.PaymentStatus, c.Status };
                return;
            }
            var previousStatus = c.Status;
            var previousPaymentStatus = c.PaymentStatus;
            c.PaymentStatus = "Paid";
            if (!string.IsNullOrWhiteSpace(reference))
                c.ProviderPaymentReference = reference.Length > 120 ? reference[..120] : reference;
            c.PaymentConfirmedAtUtc = now;
            c.PaymentReference = reference ?? c.PaymentReference;
            // A valid paid webhook may arrive late. The checkout timer must never discard received money.
            if (previousStatus is "Cancelled" or "PaymentFailed" or "PaymentExpired"
                || previousPaymentStatus is "Cancelled" or "Failed" or "Expired")
            {
                c.Status = "PaymentReview";
                c.PaymentReviewReason = "LATE_PAYMENT_AFTER_CANCEL_OR_FAILURE";
                enteredPaymentReview = true;
                AuditVerifiedPayment(c, "CancelledEnrollmentPaidLate", $"Đã nhận thanh toán sau khi đơn bị hủy/thất bại/hết hạn ({source}); Quản trị viên sẽ xem xét xử lý, không tự kích hoạt quyền học.");
                await QueuePaymentReviewNotificationsAsync(c, token);
                await uow.SaveChangesAsync(token);
                result = new { Confirmed = true, Idempotent = false, c.Status, c.PaymentReviewReason };
                return;
            }
            c.Status = "Ready";
            if (c.CohortId.HasValue)
            {
                await uow.StudyCourses.LockScheduleAsync(c.LearnerId, c.LearnerId, token);
                await uow.StudyCourses.LockCohortAsync(c.CohortId.Value, token);
                var cohort = await uow.StudyCohorts.Query()
                    .Include(x => x.GroupPolicy)
                    .Include(x => x.Enrollments)
                    .Include(x => x.Sessions).ThenInclude(x => x.Availability).ThenInclude(x => x.GroupPolicy)
                    .SingleAsync(x => x.Id == c.CohortId.Value, token);
                var fallbackHoldPolicy = groupPolicies is null ? null : await groupPolicies.GetEffectiveAsync(now, token);
                var alreadyStarted = cohort.Sessions.Any() && cohort.Sessions.Min(s => s.Availability.StartTime) <= now;
                string? reviewReason = null;
                if (!(c.PaymentExpiresAt > now)) reviewReason = "RESERVATION_EXPIRED";
                else if (cohort.Status != "Published") reviewReason = "COHORT_NOT_PUBLISHED";
                else if (EnrollmentCutoffUtc(cohort, fallbackHoldPolicy) <= now) reviewReason = "ENROLLMENT_CUTOFF_PASSED";
                else if (alreadyStarted) reviewReason = "COHORT_ALREADY_STARTED";
                else if (cohort.Enrollments.Any(x => x.Id != c.Id && x.LearnerId == c.LearnerId && ReservesSeat(x, now)))
                    reviewReason = "DUPLICATE_ENROLLMENT";
                else if (cohort.Enrollments.Count(x => x.Id != c.Id && ReservesSeat(x, now)) >= (cohort.CapacitySnapshot ?? cohort.Capacity))
                    reviewReason = "COHORT_FULL";
                else if (await HasLearnerConflictAsync(c.LearnerId, cohort.Sessions.Select(s => s.Availability).ToList(), c.Id, token))
                    reviewReason = "SCHEDULE_CONFLICT";
                if (reviewReason is not null)
                {
                    // Keep the money recorded, never overbook or silently discard a late successful payment.
                    c.Status = "PaymentReview";
                    c.PaymentReviewReason = reviewReason;
                    enteredPaymentReview = true;
                    AuditVerifiedPayment(c, "PaidEnrollmentUnresolved",
                        "Đã nhận thanh toán nhưng suất học không còn hợp lệ; chuyển Quản trị viên xem xét hoàn tiền hoặc chuyển lớp.");
                    await QueuePaymentReviewNotificationsAsync(c, token);
                }
                else
                {
                    // Cấp quyền từ giao dịch đã xác minh và tiêu thụ ngay; mã tham chiếu duy nhất chặn cấp trùng.
                    if (uow.CohortEnrollmentEntitlements is not null)
                    {
                        var note = $"PayOS order {orderCode}; ref {reference}";
                        await uow.CohortEnrollmentEntitlements.AddAsync(new CohortEnrollmentEntitlement
                        {
                            StudyCohortId = cohort.Id,
                            PlanId = c.PlanId,
                            LearnerId = c.LearnerId,
                            SourceType = "VerifiedCoursePurchase",
                            EntitlementReference = $"PURCHASE-{c.Id}",
                            Status = "Consumed",
                            ConsumedAtUtc = now,
                            ConsumedByCourseId = c.Id,
                            GrantedAtUtc = now,
                            Note = note.Length > 500 ? note[..500] : note
                        }, token);
                    }
                    AddCohortSessions(c, cohort);
                    AuditVerifiedPayment(c, "CohortPurchaseConfirmed",
                        $"Xác nhận thanh toán đơn PayOS {orderCode} ({source}); ghi danh lớp \"{cohort.Name}\" và cấp quyền PURCHASE-{c.Id}.");

                    var learnerInfo = await uow.UserAccounts.Query().AsNoTracking()
                        .Where(u => u.Id == c.LearnerId)
                        .Select(u => new { u.FirstName, u.LastName, u.Email })
                        .FirstOrDefaultAsync(token);
                    var learnerDisplay = learnerInfo is null
                        ? "Một học viên"
                        : $"{learnerInfo.FirstName} {learnerInfo.LastName}".Trim();
                    if (string.IsNullOrWhiteSpace(learnerDisplay)) learnerDisplay = learnerInfo?.Email ?? "Một học viên";

                    var cohortWorkspaceOpened = cohort.EnrollmentClosedAtUtc.HasValue
                        || EnrollmentCutoffUtc(cohort) <= now
                        || cohort.StartsAt <= now;
                    var enrollmentNotifs = new List<object>
                    {
                        new
                        {
                            UserId = c.LearnerId,
                            Title = "Đăng ký lớp học thành công",
                            Message = $"Bạn đã ghi danh thành công vào lớp \"{cohort.Name}\". Xem thông tin lớp và lịch học dự kiến tại Lớp của tôi.",
                            Type = "CourseEnrollment",
                            LinkUrl = $"/my-courses/?courseId={c.Id}",
                        },
                        new
                        {
                            UserId = cohort.MentorId,
                            Title = "Có học viên mới ghi danh lớp học",
                            Message = $"{learnerDisplay} vừa ghi danh vào lớp \"{cohort.Name}\".",
                            Type = "CohortEnrollment",
                            LinkUrl = cohortWorkspaceOpened
                                ? $"/mentor-study-courses/{cohort.Id}/"
                                : $"/mentor-study-courses/?detail={cohort.Id}",
                        },
                    };
                    uow.AddMentorOutboxEvent(new MentorOutboxEvent
                    {
                        EventKey = $"cohort-enrollment-confirmed:{c.Id}",
                        AggregateType = "StudyCourse",
                        AggregateId = c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        EventType = "CohortLearningNotification",
                        EventVersion = 1,
                        PayloadJson = JsonSerializer.Serialize(new { Notifications = enrollmentNotifs }),
                        CreatedAtUtc = now,
                        AvailableAtUtc = now,
                    });
                }
            }
            await uow.SaveChangesAsync(token);
            sendEnrollmentEmail = c.Status is "Ready" or "Active" && c.PaymentStatus == "Paid";
            result = new { Confirmed = true, Idempotent = false, c.Status, c.PaymentReviewReason };
        }, ct);

        if (enteredPaymentReview)
            await NotifyAdminsCounterAsync("payment_review_updated", ct);

        if (sendEnrollmentEmail)
            await SendEnrollmentConfirmationEmailBestEffortAsync(courseId, ct);

        return result;
    }

    private async Task SendEnrollmentConfirmationEmailBestEffortAsync(int courseId, CancellationToken ct)
    {
        if (emailService is null)
            return;

        try
        {
            var course = await uow.StudyCourses.Query().AsNoTracking()
                .Include(x => x.Learner)
                .Include(x => x.Mentor)
                .Include(x => x.Cohort)
                .Include(x => x.CertificateLevel)
                .SingleOrDefaultAsync(x => x.Id == courseId, ct);

            if (course?.Learner is null || !NotificationPreferenceHelper.ShouldDeliverEmail(course.Learner, "Cohort"))
                return;

            var templates = emailTemplates ?? new EmailTemplateService(settings);
            var learnerName = UserNameHelper.FormatFullName(course.Learner.FirstName, course.Learner.LastName);
            var courseTitle = !string.IsNullOrWhiteSpace(course.Cohort?.Name)
                ? $"{course.Cohort.Name} ({course.Name})"
                : course.Name;
            var details = new List<EmailDetailItem>
            {
                new("Mã ghi danh", $"#{course.Id}"),
                new("Cấp độ JLPT", course.CertificateLevel?.Code ?? "JLPT"),
                new("Số buổi học", $"{course.TotalSessions} buổi ({course.SessionMinutes} phút/buổi)"),
            };

            if (course.StartsAt.HasValue)
                details.Add(new("Bắt đầu dự kiến", EmailTemplateService.FormatVietnamDateTime(course.StartsAt.Value)));

            if (course.Mentor is not null)
                details.Add(new("Giáo viên phụ trách", UserNameHelper.FormatFullName(course.Mentor.FirstName, course.Mentor.LastName)));

            details.Add(new("Học phí", course.Amount > 0 ? $"{course.Amount:N0} {course.Currency}" : "Miễn phí theo quyền học"));

            var rendered = templates.BuildBookingEnrollment(new BookingEnrollmentEmailData(
                learnerName,
                $"Xác nhận ghi danh {courseTitle} · RikiPath",
                "Xác nhận ghi danh",
                "Ghi danh khóa học thành công",
                "Suất học của bạn trên RikiPath đã được xác nhận. Bạn có thể xem lịch học từng buổi và chuẩn bị trước khi bắt đầu.",
                courseTitle,
                details,
                SakuraEmailTone.Success,
                "Chuẩn bị trước buổi học",
                "Hãy kiểm tra lịch từng buổi và tài liệu ôn tập trong mục Khóa học của tôi trước giờ vào lớp 10 phút.",
                "Xem khóa học của tôi",
                $"/my-courses/{course.Id}"));

            await emailService.SendEmailAsync(course.Learner.Email!, rendered, ct);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Enrollment confirmation email failed for course {CourseId}", courseId);
        }
    }

    public Task<ApiResponse<object>> ReconcileCoursePaymentAsync(int courseId, CancellationToken ct) => Run(async () =>
    {
        if (Actor.Role is not (Role.Learner or Role.Admin)) throw new UnauthorizedAccessException();
        var c = await uow.StudyCourses.Query().AsNoTracking().SingleOrDefaultAsync(x => x.Id == courseId, ct);
        Require(c is not null, "Không tìm thấy khóa học.", HttpStatusCode.NotFound);
        if (Actor.Role == Role.Learner && c!.LearnerId != Actor.Id) throw new UnauthorizedAccessException();
        if (c!.PaymentStatus != "Pending" || c.Amount <= 0) return CoursePaymentState(c, false);
        // Chỉ tin trạng thái truy vấn server-to-server có xác thực từ PayOS; redirect phía client không phải bằng chứng.
        var orderCode = 700_000_000L + courseId;
        PaymentLinkInformation? info = null;
        var gatewayUnavailable = false;
        try { info = await payments.GetPaymentInformationAsync(orderCode, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { gatewayUnavailable = true; }
        var remoteStatus = info?.Status?.Trim().ToUpperInvariant();
        if (info is not null && remoteStatus == "PAID" && info.AmountPaid >= c.Amount)
        {
            await ApplyVerifiedCoursePaymentAsync(courseId, true, info.Amount, info.OrderCode, info.PaymentLinkId, "PayOSStatusQuery", ct);
        }
        else if (info is not null && remoteStatus == "CANCELLED")
        {
            await ApplyVerifiedCoursePaymentAsync(courseId, false, info.Amount, info.OrderCode, info.PaymentLinkId, "PayOSStatusQuery", ct);
        }
        else if (remoteStatus == "EXPIRED" || (c.PaymentExpiresAt.HasValue && c.PaymentExpiresAt.Value <= DateTime.UtcNow))
        {
            var expiredInDb = false;
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var locked = await uow.StudyCourses.LockAsync(courseId, token);
                if (locked is null || locked.PaymentStatus != "Pending") return;
                var now = DateTime.UtcNow;
                if (remoteStatus != "EXPIRED" && !(locked.PaymentExpiresAt.HasValue && locked.PaymentExpiresAt.Value <= now)) return;
                locked.PaymentStatus = "Expired";
                locked.Status = "PaymentExpired";
                if (!(locked.PaymentExpiresAt <= now)) locked.PaymentExpiresAt = now;
                Audit(locked, "PaymentExpired", remoteStatus == "EXPIRED"
                    ? "PayOS xác nhận link thanh toán đã hết hạn; giải phóng giữ chỗ."
                    : "Hết thời gian giữ chỗ thanh toán; giải phóng chỗ và vô hiệu hóa phiên thanh toán.");
                await uow.SaveChangesAsync(token);
                expiredInDb = true;
            }, ct);
            if (expiredInDb && remoteStatus != "EXPIRED")
                await TryVoidPaymentLinkBestEffortAsync(orderCode, "Hết thời gian giữ chỗ thanh toán", ct);
        }
        else if (gatewayUnavailable)
        {
            return CoursePaymentState(c, true);
        }
        var current = await uow.StudyCourses.Query().AsNoTracking().SingleAsync(x => x.Id == courseId, ct);
        return CoursePaymentState(current, gatewayUnavailable);
    });

    private static DateTime? AttendanceLockedAt(StudyCourseSession learnerSession, StudyCohortSession? classSession)
    {
        if (classSession is null || classSession.Status != "Completed" || !classSession.ActualEndedAtUtc.HasValue) return null;
        if (learnerSession.Status is not ("Present" or "Absent" or "ExcusedAbsent" or "Completed")) return null;
        return learnerSession.ConfirmedAt is DateTime confirmed && confirmed > classSession.ActualEndedAtUtc.Value
            ? confirmed : classSession.ActualEndedAtUtc;
    }

    private static object CoursePaymentState(StudyCourse c, bool gatewayUnavailable) => new
    {
        c.Id, c.CohortId, c.Amount, c.Currency, c.PaymentStatus, c.Status, c.CheckoutUrl, c.PaymentExpiresAt,
        c.PaymentConfirmedAtUtc, c.PaymentReviewReason, c.ProviderPaymentReference,
        PaymentState = PaymentStateOf(c, DateTime.UtcNow),
        GatewayUnavailable = gatewayUnavailable
    };

    public Task<ApiResponse<object>> AttendanceAsync(int id, int sessionId, ConfirmCourseAttendance r, CancellationToken ct) => Run(async () =>
    {
        object result = new { };
        int? notifyMentorId = null;
        await uow.ExecuteInTransactionAsync(async token =>
        {
            var locked = await uow.StudyCourses.LockAsync(id, token);
            Require(locked is not null, "Không tìm thấy khóa học.");
            var c = await Details.SingleAsync(x => x.Id == id, token);
            // Ghi danh thuộc lớp nhóm chỉ được điểm danh qua API theo buổi học của lớp (khóa lớp, Có mặt/Vắng mặt,
            // tự chốt khi kết thúc buổi, bổ sung khi còn thiếu) để không ai sửa trực tiếp kết quả đã chốt.
            Rule(!c.CohortId.HasValue, "USE_CLASS_ATTENDANCE",
                "Điểm danh lớp học được thực hiện theo từng buổi học trong không gian lớp.", HttpStatusCode.Conflict);
            var target = c.Sessions.SingleOrDefault(x => x.Id == sessionId);
            int? slotMentorId = target?.AvailabilityId is int slotId
                ? await uow.MentorAvailabilities.Query().Where(a => a.Id == slotId).Select(a => (int?)a.MentorId).SingleOrDefaultAsync(token)
                : null;
            if (Actor.Role != Role.Admin)
            {
                // Mentor thực dạy của buổi (theo khung giờ) chốt điểm danh; sau khi thay Mentor chính,
                // buổi cũ vẫn do Mentor cũ chốt, buổi mới do Mentor mới chốt.
                if (Actor.Role != Role.Mentor) throw new UnauthorizedAccessException();
                if ((slotMentorId ?? c.MentorId ?? c.Cohort?.MentorId) != Actor.Id) throw new UnauthorizedAccessException();
            }
            notifyMentorId = slotMentorId ?? c.MentorId ?? c.Cohort?.MentorId;
            // Ghi danh đã chuyển lớp vẫn chốt được các buổi diễn ra trước thời điểm chuyển.
            if (c.Cohort is not null)
            {
                Require(c.Cohort.Status != "Cancelled" && c.Cohort.Status != "Draft", "Lớp học chưa hoạt động hoặc đã bị hủy; không thể điểm danh.");
                var cohortCutoffUtc = c.Cohort.EnrollmentClosesAtUtc ?? c.Cohort.StartsAt;
                Rule(c.Cohort.EnrollmentClosedAtUtc.HasValue || cohortCutoffUtc <= DateTime.UtcNow || c.Cohort.StartsAt <= DateTime.UtcNow,
                    "WORKSPACE_NOT_OPEN", "Lớp học chưa mở; chưa thể điểm danh.", HttpStatusCode.Conflict);
            }
            Require((c.Status == "Active" && c.PaymentStatus is "Paid" or "PartiallyRefunded")
                || (c.Status == "Transferred" && c.TransferredAtUtc.HasValue && target is not null && target.ScheduledAt < c.TransferredAtUtc),
                "Khóa chưa hoạt động hoặc đã chốt dữ liệu.");
            result = await ConfirmAttendance(c, sessionId, r);
            await uow.SaveChangesAsync(token);
        }, ct);
        if (notifyMentorId is > 0)
            await NotifyUsersCounterAsync([notifyMentorId.Value], "cohort_attendance_marked", ct);
        return result;
    });

    private Task<object> ConfirmAttendance(StudyCourse c, int sessionId, ConfirmCourseAttendance r)
    {
        var session = c.Sessions.SingleOrDefault(x => x.Id == sessionId);
        Require(session is not null && session.Status == "Scheduled", "Buổi đã được chốt hoặc không tồn tại.");
        Require(r.Status is "Present" or "Absent" or "ExcusedAbsent" or "CancelledByMentor", "Trạng thái điểm danh không hợp lệ.");
        Require(!string.IsNullOrWhiteSpace(r.Note) && r.Note.Length <= 1000, "Cần ghi lý do/xác nhận, tối đa 1000 ký tự.");
        var classSession = c.Cohort?.Sessions.SingleOrDefault(s => s.AvailabilityId == session!.AvailabilityId);
        if (c.CohortId.HasValue)
            Require(classSession is not null, "Buổi học không thuộc lịch chính thức của lớp.");
        if (classSession is not null)
            Require(classSession.Status == "InProgress" || r.Status == "CancelledByMentor",
                "Chỉ được điểm danh buổi học đang diễn ra.");
        session!.Status = r.Status; session.Note = r.Note.Trim(); session.ConfirmedById = Actor.Id; session.ConfirmedAt = DateTime.UtcNow;
        var attendanceLabel = r.Status switch
        {
            "Present" => "Có mặt",
            "Absent" => "Vắng mặt",
            "ExcusedAbsent" => "Vắng có phép",
            "CancelledByMentor" => "Giáo viên hủy buổi",
            _ => r.Status
        };
        Audit(c, "Attendance", $"Buổi {session.Number} (lần {session.Attempt}): {attendanceLabel}. {r.Note.Trim()}");
        return Task.FromResult<object>(new { session.Id });
    }

    // Completion remains an explicit Admin action; ending a session never completes enrollments.
    public Task<ApiResponse<object>> CompleteAsync(int id, CancellationToken ct) => Run(async () =>
    {
        Admin();
        object result = new { };
        await uow.ExecuteInTransactionAsync(async token =>
        {
            var header = await uow.StudyCourses.Query().AsNoTracking()
                .Where(c => c.Id == id).Select(c => new { c.CohortId }).SingleOrDefaultAsync(token);
            Require(header is not null, "Không tìm thấy khóa học.");
            if (header!.CohortId.HasValue)
                await uow.StudyCourses.LockCohortAsync(header.CohortId.Value, token);
            var locked = await uow.StudyCourses.LockAsync(id, token);
            Require(locked is not null, "Không tìm thấy khóa học.");
            var c = await Details.SingleAsync(c => c.Id == id, token);
            Active(c);
            if (c.CohortId.HasValue)
                Require(c.Cohort is not null && c.Cohort.EnrollmentClosedAtUtc.HasValue
                    && c.Cohort.Status is not ("Draft" or "Cancelled")
                    && c.Cohort.Sessions.Count > 0
                    && c.Cohort.Sessions.All(s => s.Status is "Completed" or "Cancelled" or "Rescheduled"),
                    "Cần kết thúc đầy đủ các buổi học của lớp trước khi hoàn thành khóa.");
            var completedOfficialSessionNumbers = c.Sessions
                .Where(x => x.Status is "Present" or "Absent" or "ExcusedAbsent" or "Completed")
                .Select(x => x.Number).Distinct().Count();
            Require(c.TotalSessions > 0 && completedOfficialSessionNumbers >= c.TotalSessions
                && !c.Sessions.Any(x => x.Status == "Scheduled"),
                "Cần chốt đủ các buổi cam kết trước khi hoàn thành khóa.");
            c.Status = "Completed";
            c.CompletedAt = DateTime.UtcNow;
            Audit(c, "Completed", "Quản trị viên xác nhận hoàn thành các buổi học; giữ nguyên chính sách bài tập và học lại.");
            await uow.SaveChangesAsync(token);
            // Serialize final class completion with enrollment/payment lifecycle on the same class lock.
            if (c.CohortId is int finalizedCohortId && c.Cohort is not null && c.Cohort.Status != "Completed"
                && !await uow.StudyCourses.Query().AnyAsync(other => other.CohortId == c.CohortId
                    && (other.PaymentStatus == "Paid" || other.PaymentStatus == "PartiallyRefunded")
                    && (other.Status == "Ready" || other.Status == "Active"), token))
            {
                c.Cohort.Status = "Completed";
                c.Cohort.Revision++;
                var recipients = await uow.StudyCourses.Query().Where(other => other.CohortId == c.CohortId
                    && (other.PaymentStatus == "Paid" || other.PaymentStatus == "PartiallyRefunded")
                    && other.Status == "Completed").Select(other => new { other.LearnerId, other.Id }).ToListAsync(token);
                var notifications = recipients.Select(r => (object)new {
                    UserId = r.LearnerId, Title = "Khóa học đã hoàn thành", Message = c.Cohort.Name,
                    Type = "CohortCompleted", LinkUrl = $"/my-courses/{r.Id}/"
                }).Append(new {
                    UserId = c.Cohort.MentorId, Title = "Khóa học đã hoàn thành", Message = c.Cohort.Name,
                    Type = "CohortCompleted", LinkUrl = $"/mentor-study-courses/{c.CohortId}/"
                }).ToList();
                uow.AddMentorOutboxEvent(new MentorOutboxEvent {
                    EventKey = $"cohort-completed:{c.CohortId}", AggregateType = "StudyCohort",
                    AggregateId = finalizedCohortId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    EventType = "CohortLearningNotification", EventVersion = 1,
                    PayloadJson = JsonSerializer.Serialize(new { Notifications = notifications }),
                    CreatedAtUtc = DateTime.UtcNow, AvailableAtUtc = DateTime.UtcNow
                });
                await uow.SaveChangesAsync(token);
            }
            result = new { c.Id };
        }, ct);
        await NotifyAdminsCounterAsync("course_completed", ct);
        return result;
    });

    public Task<ApiResponse<object>> RequestRetakeAsync(int id, DateTime examDate, DateTime resultPublishedAt, IFormFile? evidence, CancellationToken ct, string? reason = null) => Change(id, async c =>
    {
        Learner(c);
        var normalizedReason = reason?.Trim() ?? string.Empty;
        Require(normalizedReason.Length <= 1000, "Lý do yêu cầu ôn lại tối đa 1000 ký tự.");
        if (c.CohortId.HasValue)
            Require(!string.IsNullOrWhiteSpace(normalizedReason), "Vui lòng nhập lý do/tường trình kết quả thi JLPT chính thức.");
        var effectivePolicy = c.GroupPolicy ?? (groupPolicies is null ? null : await groupPolicies.GetEffectiveAsync(c.StartsAt ?? c.Cohort?.StartsAt ?? DateTime.UtcNow, ct));
        var cohortAssignments = c.CohortId.HasValue
            ? await uow.HomeworkAssignments.Query().AsNoTracking()
                .Include(h => h.Submission)
                .Where(h => !h.IsDeleted && h.StudyCourseId == c.Id)
                .ToListAsync(ct)
            : [];
        var eligibility = CourseRetakePolicy.Evaluate(c, await uow.StudyCourses.Query().AnyAsync(x => x.RetakeOfId == id, ct), effectivePolicy, cohortAssignments);
        Require(c.Status == "Completed" && c.PaymentStatus is "Paid" or "PartiallyRefunded" && c.RetakeOfId is null
            && !await uow.StudyCourses.Query().AnyAsync(x => x.RetakeOfId == id, ct), "Khóa chưa hoàn thành hoặc đã dùng quyền học lại.");
        Require(!c.RetakeRequests.Any(x => x.Status == "Pending"), "Đã có yêu cầu đang chờ duyệt.");
        var courseStartDate = (c.StartsAt ?? c.Cohort?.StartsAt)?.Date;
        Require(courseStartDate.HasValue && examDate.Kind == DateTimeKind.Utc && resultPublishedAt.Kind == DateTimeKind.Utc
            && examDate.Date >= courseStartDate.Value && examDate <= resultPublishedAt && resultPublishedAt <= DateTime.UtcNow, "Kiểm tra ngày thi và ngày công bố kết quả JLPT.");
        Require(!c.RetakeClaimDays.HasValue || DateTime.UtcNow <= resultPublishedAt.AddDays(c.RetakeClaimDays.Value), "Đã quá hạn gửi yêu cầu theo chính sách khi mua.");
        var requireOfficialEvidence = effectivePolicy?.RequireOfficialExamEvidence ?? true;
        string evidenceUrl = string.Empty;
        if (requireOfficialEvidence || evidence is not null)
        {
            Require(evidence is not null && evidence.Length is > 0 and <= 10 * 1024 * 1024
                && evidence.ContentType is "application/pdf" or "image/png" or "image/jpeg", "Minh chứng phải là PDF/PNG/JPG tối đa 10 MB.");
            await using var stream = evidence!.OpenReadStream();
            var file = await storage.UploadPrivateVerificationAsync(stream, evidence.ContentType, Actor.Id, ct);
            evidenceUrl = file.Url;
        }
        var retakeRequest = new CourseRetakeRequest
        {
            ExamDate = examDate,
            ResultPublishedAt = resultPublishedAt,
            EvidenceUrl = evidenceUrl,
            Reason = normalizedReason,
            EligibilitySnapshot = JsonSerializer.Serialize(eligibility)
        };
        c.RetakeRequests.Add(retakeRequest);
        var requireAdminReview = effectivePolicy?.RequireAdminRemediationReview ?? true;
        if (!requireAdminReview && eligibility.CanClaim && c.SessionType == "Individual")
        {
            retakeRequest.Status = "Approved";
            retakeRequest.ReviewedAt = DateTime.UtcNow;
            retakeRequest.Response = "Tự động duyệt theo chính sách học lại.";
            var retake = new StudyCourse
            {
                LearnerId = c.LearnerId, PurchaseKey = Guid.NewGuid(), PlanId = c.PlanId, RetakeOfId = c.Id,
                SessionType = c.SessionType, Name = c.Name, CertificateLevelId = c.CertificateLevelId, PlanRevision = c.PlanRevision,
                DurationMonths = c.DurationMonths, SessionsPerWeek = c.SessionsPerWeek, SessionMinutes = c.SessionMinutes,
                TotalSessions = c.TotalSessions, RetakeClaimDays = c.RetakeClaimDays, MinimumHomeworkPercent = c.MinimumHomeworkPercent,
                MaximumAbsencePercent = c.MaximumAbsencePercent, GroupPolicyId = effectivePolicy?.Id,
                PolicyVersionSnapshot = effectivePolicy?.Version, Amount = 0, PaymentStatus = "Paid", Status = "Ready"
            };
            Audit(retake, "FreeRetakeAutoApproved", $"Học lại một lần của khóa {c.Id} theo chính sách không cần Quản trị viên phê duyệt.");
            await uow.StudyCourses.AddAsync(retake, ct);
            await uow.SaveChangesAsync(ct);
            Audit(c, "RetakeAutoApproved", "Đủ điều kiện học lại theo chính sách hiện hành.");
            return new { c.Id, NewCourseId = retake.Id, AutoApproved = true };
        }
        Audit(c, "RetakeRequested", "Học viên đã gửi minh chứng kết quả JLPT; đang chờ Quản trị viên xác minh danh tính, cấp độ và kết quả.");
        return new { c.Id, AutoApproved = false };
    }, ct, () => NotifyAdminsCounterAsync("retake_request_updated", ct));

    public Task<ApiResponse<object>> ReviewRetakeAsync(int id, int requestId, ReviewCourseRetake r, CancellationToken ct) => Change(id, async c =>
    {
        Admin();
        var request = c.RetakeRequests.SingleOrDefault(x => x.Id == requestId);
        Require(request is { Status: "Pending" }, "Yêu cầu đã xử lý hoặc không tồn tại.");
        Require(!string.IsNullOrWhiteSpace(r.Response) && r.Response.Length <= 2000, "Cần ghi lý do/quyết định, tối đa 2000 ký tự.");
        int? newCourseId = null;
        if (r.Approve)
        {
            var effectivePolicy = c.GroupPolicy ?? (c.GroupPolicyId.HasValue && groupPolicies is not null
                ? await groupPolicies.GetEffectiveAsync(c.StartsAt ?? c.Cohort?.StartsAt ?? DateTime.UtcNow, ct)
                : null);
            var cohortAssignments = c.CohortId.HasValue
                ? await uow.HomeworkAssignments.Query().AsNoTracking()
                    .Include(h => h.Submission)
                    .Where(h => !h.IsDeleted && h.StudyCourseId == c.Id)
                    .ToListAsync(ct)
                : [];
            var eligibility = CourseRetakePolicy.Evaluate(c, false, effectivePolicy, cohortAssignments);
            var requireOfficial = effectivePolicy?.RequireOfficialExamEvidence ?? true;
            if (requireOfficial)
                Require(r.OfficialFailureVerified, "Quản trị viên cần xác nhận minh chứng kết quả JLPT khớp với học viên và cấp độ của khóa học.");
            Require(c.Status == "Completed" && c.PaymentStatus is "Paid" or "PartiallyRefunded" && c.RetakeOfId is null
                && !await uow.StudyCourses.Query().AnyAsync(x => x.RetakeOfId == id, ct), "Khóa không còn quyền học lại.");
            if (effectivePolicy is null)
            {
                var fallbackPercent = c.MinimumHomeworkPercent > 0m ? c.MinimumHomeworkPercent : 90m;
                Require(r.OnTimeHomeworkEvidenceVerified,
                    $"Quản trị viên cần xác nhận minh chứng học viên đã nộp đúng hạn đạt ngưỡng {fallbackPercent:0.##}% bài tập về nhà.");
            }
            else
            {
                Require(eligibility.HomeworkMet || r.OnTimeHomeworkEvidenceVerified,
                    $"Học viên chưa đạt điều kiện nộp bài tập về nhà đúng hạn ({effectivePolicy.RemediationThresholdComparison} {effectivePolicy.RemediationCompletionThresholdPercent:0.##}%).");
            }
            var retake = new StudyCourse { LearnerId = c.LearnerId, PurchaseKey = Guid.NewGuid(), PlanId = c.PlanId,
                RetakeOfId = c.Id, SessionType = c.SessionType, Name = c.Name, CertificateLevelId = c.CertificateLevelId, PlanRevision = c.PlanRevision,
                DurationMonths = c.DurationMonths, SessionsPerWeek = c.SessionsPerWeek, SessionMinutes = c.SessionMinutes,
                TotalSessions = c.TotalSessions, RetakeClaimDays = c.RetakeClaimDays, MinimumHomeworkPercent = c.MinimumHomeworkPercent,
                MaximumAbsencePercent = c.MaximumAbsencePercent, GroupPolicyId = effectivePolicy?.Id,
                PolicyVersionSnapshot = effectivePolicy?.Version, Amount = 0, PaymentStatus = "Paid", Status = "Ready" };
            if (c.SessionType == "Group")
            {
                Require(r.CohortId.HasValue, "Chọn lớp đợt kế tiếp cho gói học lại nhóm.");
                await uow.StudyCourses.LockCohortAsync(r.CohortId!.Value, ct);
                var cohort = await uow.StudyCohorts.Query().Include(x => x.Enrollments)
                    .Include(x => x.Sessions).ThenInclude(x => x.Availability).SingleOrDefaultAsync(x => x.Id == r.CohortId.Value, ct);
                Require(cohort is not null && cohort.Status == "Published" && cohort.StartsAt > DateTime.UtcNow
                    && await uow.CertificateLevels.Query().AnyAsync(level => level.Id == c.CertificateLevelId && level.Code == cohort.Level, ct)
                    && cohort.Sessions.Count >= c.TotalSessions
                    && cohort.Sessions.All(s => (s.Availability.EndTime - s.Availability.StartTime).TotalMinutes >= c.SessionMinutes)
                    && cohort.Enrollments.Count(x => ReservesSeat(x, DateTime.UtcNow)) < (cohort.CapacitySnapshot ?? cohort.Capacity),
                    "Lớp học lại phải còn chỗ, cùng cấp độ, đủ số buổi/thời lượng tương đương và chưa bắt đầu.");
                retake.CohortId = cohort!.Id; retake.PlanId = null; retake.MentorId = cohort.MentorId;
                retake.StartsAt = cohort.StartsAt; retake.EndsAt = cohort.EndsAt; retake.CapacitySnapshot = cohort.CapacitySnapshot ?? cohort.Capacity;
                retake.TotalSessions = cohort.Sessions.Count;
                retake.SessionMinutes = (int)(cohort.Sessions[0].Availability.EndTime - cohort.Sessions[0].Availability.StartTime).TotalMinutes;
                AddCohortSessions(retake, cohort);
            }
            Audit(retake, "FreeRetakeCreated", $"Học lại một lần của khóa {c.Id}; không phát sinh quyền học lại tiếp.");
            await uow.StudyCourses.AddAsync(retake, ct); await uow.SaveChangesAsync(ct); newCourseId = retake.Id;
        }
        request!.Status = r.Approve ? "Approved" : "Rejected"; request.Response = r.Response.Trim();
        request.ReviewedById = Actor.Id; request.ReviewedAt = DateTime.UtcNow;
        var reviewLabel = r.Approve ? "Đã chấp thuận" : "Đã từ chối";
        Audit(c, "RetakeReviewed", $"Yêu cầu ôn lại: {reviewLabel}. {r.Response.Trim()}");
        return new { NewCourseId = newCourseId };
    }, ct, () => NotifyAdminsCounterAsync("retake_request_updated", ct));

    public Task<ApiResponse<object>> SaveRetakeSupportPlanAsync(int id, int requestId, SaveRetakeSupportPlan r, CancellationToken ct) => Change(id, c =>
    {
        Teacher(c);
        var request = c.RetakeRequests.SingleOrDefault(x => x.Id == requestId);
        RequireConflict(request is not null, "Không tìm thấy yêu cầu hỗ trợ ôn lại JLPT.");
        RequireConflict(request!.Status == "Approved", "Chỉ Giáo viên mới được lập kế hoạch hỗ trợ sau khi Quản trị viên đã phê duyệt yêu cầu.");
        var plan = r.SupportPlan?.Trim() ?? string.Empty;
        Require(!string.IsNullOrWhiteSpace(plan) && plan.Length <= 2000, "Cần nhập lộ trình hỗ trợ ôn lại tối đa 2000 ký tự.");
        request.MentorSupportPlan = plan;
        request.MentorSupportPlanById = Actor.Id;
        request.MentorSupportPlanAtUtc = DateTime.UtcNow;
        Audit(c, "RetakeSupportPlanSaved", $"Giáo viên đã lập kế hoạch hỗ trợ ôn tập cho yêu cầu #{requestId}.");
        return Task.FromResult<object>(new
        {
            request.Id,
            request.Status,
            request.MentorSupportPlan,
            request.MentorSupportPlanAtUtc
        });
    }, ct);

    public async Task<PrivateVerificationReadResult?> EvidenceAsync(int id, int requestId, CancellationToken ct)
    {
        var c = await Details.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (c is null || (Actor.Role != Role.Admin && !(Actor.Role == Role.Learner && c.LearnerId == Actor.Id && HasConfirmedCourseAccess(c)))) return null;
        var r = c.RetakeRequests.SingleOrDefault(x => x.Id == requestId);
        return r is null ? null : await storage.OpenPrivateVerificationAsync(r.EvidenceUrl, ct);
    }
}
