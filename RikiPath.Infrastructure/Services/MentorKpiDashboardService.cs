using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Helpers;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MentorKpi;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Infrastructure.Services;

/// <summary>
/// Chấm công &amp; KPI Giáo viên — một bộ tính duy nhất cho Mentor, Admin (chi tiết) và tổng quan trung tâm.
/// Mọi tỷ lệ được xét trên tử số/mẫu số nguyên (không dùng phần trăm đã làm tròn); dữ liệu thiếu không bao giờ thành 0%/100%.
/// Không ghi hay sửa dữ liệu học tập; đối soát chỉ thêm lịch sử chấm công.
/// </summary>
public sealed class MentorKpiDashboardService(AppDbContext context, IClaimService claims) : IMentorKpiDashboardService
{
    private const int ReviewListLimit = 50;

    // ------------------------------------------------------------------ public API

    public async Task<ApiResponse<MentorKpiDashboardResponse>> GetMyDashboardAsync(string? month, string? level, int? cohortId, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Mentor)
            return ApiResponse<MentorKpiDashboardResponse>.Fail("Chỉ Giáo viên mới xem được Chấm công & KPI cá nhân.", HttpStatusCode.Forbidden);
        return await BuildMentorDashboardAsync(actor.Id, month, level, cohortId, adminView: false, ct);
    }

    public async Task<ApiResponse<MentorKpiDashboardResponse>> GetMentorDashboardAsync(int mentorId, string? month, string? level, int? cohortId, CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<MentorKpiDashboardResponse>.Fail("Chỉ Quản trị viên được xem KPI của Giáo viên khác.", HttpStatusCode.Forbidden);
        return await BuildMentorDashboardAsync(mentorId, month, level, cohortId, adminView: true, ct);
    }

    public async Task<ApiResponse<KpiOverviewResponse>> GetOverviewAsync(string? month, string? level, CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<KpiOverviewResponse>.Fail("Chỉ Quản trị viên được xem KPI toàn trung tâm.", HttpStatusCode.Forbidden);
        if (!KpiPeriod.TryParseMonth(month, out var period))
            return ApiResponse<KpiOverviewResponse>.Fail("Tháng thống kê không hợp lệ.", HttpStatusCode.BadRequest);

        var mentors = await context.Users.AsNoTracking()
            .Where(u => u.Role == Role.Mentor && !u.IsDeleted)
            .Select(u => new MentorInfo(u.Id, (u.FirstName + " " + u.LastName).Trim(), u.AvatarUrl))
            .ToListAsync(ct);
        var data = await LoadAsync(mentors.Select(m => m.Id).ToList(), period, ct);
        if (data.PeriodPolicy is null)
            return ApiResponse<KpiOverviewResponse>.Fail("Chưa có chính sách chấm công & KPI có hiệu lực cho tháng này.", HttpStatusCode.ServiceUnavailable);
        var normalizedLevel = NormalizeLevel(level);

        var results = mentors.Select(m => (Mentor: m, Calc: Compute(data, m.Id, normalizedLevel, null))).ToList();
        var total = Accumulator.Sum(results.Select(r => r.Calc.Acc));
        var metrics = BuildMetrics(total, data.PeriodPolicy, data.PeriodEnded);

        var rows = results.Select(r => new KpiMentorRowResponse(
                r.Mentor.Id, string.IsNullOrWhiteSpace(r.Mentor.Name) ? $"#{r.Mentor.Id}" : r.Mentor.Name, r.Mentor.AvatarUrl,
                r.Calc.ActiveLevels, r.Calc.Acc.Required, r.Calc.Acc.Taught, r.Calc.Acc.Pending, r.Calc.Acc.ConfirmedMinutes,
                r.Calc.Acc.ReviewCount, r.Calc.Acc.AverageRating,
                MetricFor(r.Calc.Acc, data.PeriodPolicy, data.PeriodEnded, "grading"),
                MetricFor(r.Calc.Acc, data.PeriodPolicy, data.PeriodEnded, "onTime"),
                MetricFor(r.Calc.Acc, data.PeriodPolicy, data.PeriodEnded, "homework"),
                r.Calc.Acc.HasActivity))
            .OrderBy(r => r.MentorName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return ApiResponse<KpiOverviewResponse>.Success(new KpiOverviewResponse(
            Month(period), data.PeriodEnded, data.NowUtc, normalizedLevel,
            KpiPeriod.Snapshot(data.PeriodPolicy, period == KpiPeriod.CurrentMonth(data.NowUtc), false),
            data.AllLevels, metrics,
            results.Count(r => r.Calc.Acc.HasActivity), total.Taught, total.ConfirmedMinutes, total.ReviewCount, total.AverageRating,
            rows));
    }

    public async Task<ApiResponse<TimesheetRowResponse>> ReconcileAsync(int mentorId, int sessionId, ReconcileTimesheetRequest request, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin)
            return ApiResponse<TimesheetRowResponse>.Fail("Chỉ Quản trị viên được đối soát chấm công.", HttpStatusCode.Forbidden);
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length is 0 or > 1000)
            return ApiResponse<TimesheetRowResponse>.Fail("Cần nhập lý do đối soát (tối đa 1000 ký tự).", HttpStatusCode.BadRequest);
        if (request.Status is not (MentorTimesheetAdjustment.StatusTaught or MentorTimesheetAdjustment.StatusAbsent))
            return ApiResponse<TimesheetRowResponse>.Fail("Kết quả đối soát không hợp lệ.", HttpStatusCode.BadRequest);
        if (request.Evidence is { Length: > 1000 })
            return ApiResponse<TimesheetRowResponse>.Fail("Căn cứ xác nhận tối đa 1000 ký tự.", HttpStatusCode.BadRequest);

        var strategy = context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var cohortId = await context.Set<StudyCohortSession>().Where(s => s.Id == sessionId).Select(s => (int?)s.CohortId).FirstOrDefaultAsync(ct);
            if (cohortId is null) return ApiResponse<TimesheetRowResponse>.NotFound("Không tìm thấy buổi học.");
            var month = await context.Set<StudyCohortSession>().Where(s => s.Id == sessionId).Select(s => s.Availability.StartTime).FirstAsync(ct);
            var data = await LoadAsync([mentorId], KpiPeriod.MonthOf(month), ct);
            var calc = Compute(data, mentorId, null, null);
            var row = calc.Timesheet.FirstOrDefault(r => r.SessionId == sessionId);
            if (row is null) return ApiResponse<TimesheetRowResponse>.NotFound("Buổi học không thuộc Giáo viên này.");
            if (row.Status != TimesheetStatus.Pending)
                return ApiResponse<TimesheetRowResponse>.Fail("Chỉ đối soát buổi đang Chờ xác nhận.", HttpStatusCode.Conflict);

            int newMinutes;
            if (request.Status == MentorTimesheetAdjustment.StatusTaught)
            {
                if (data.Sessions.Single(s => s.Id == sessionId).Status != "Completed")
                    return ApiResponse<TimesheetRowResponse>.Fail("Chỉ xác nhận giảng dạy cho buổi đã hoàn thành theo lifecycle.", HttpStatusCode.Conflict);
                newMinutes = request.ConfirmedMinutes ?? -1;
                if (newMinutes <= 0 || newMinutes > row.ScheduledMinutes)
                    return ApiResponse<TimesheetRowResponse>.Fail($"Thời lượng xác nhận phải lớn hơn 0 và không vượt quá {row.ScheduledMinutes} phút theo lịch.", HttpStatusCode.BadRequest);
            }
            else newMinutes = 0;

            var now = DateTime.UtcNow;
            var adjustment = new MentorTimesheetAdjustment
            {
                CohortSessionId = sessionId, MentorId = mentorId,
                PreviousStatus = row.Status, NewStatus = request.Status,
                PreviousConfirmedMinutes = row.ConfirmedMinutes, NewConfirmedMinutes = newMinutes,
                Reason = reason, Evidence = string.IsNullOrWhiteSpace(request.Evidence) ? null : request.Evidence.Trim(),
                AdminId = actor.Id, CreatedAtUtc = now,
            };
            context.MentorTimesheetAdjustments.Add(adjustment);
            context.AdminAuditLogs.Add(new AdminAuditLog
            {
                ActorUserId = actor.Id, EntityType = "MentorTimesheet", EntityId = sessionId, Action = "Reconciled", Reason = reason,
                BeforeJson = JsonSerializer.Serialize(new { mentorId, sessionId, row.Status, row.ConfirmedMinutes, row.PresenceMinutes, row.ScheduledMinutes, row.ReasonCode }),
                AfterJson = JsonSerializer.Serialize(new { mentorId, sessionId, Status = request.Status, ConfirmedMinutes = newMinutes, adjustment.Evidence }),
                CreatedAtUtc = now,
            });
            await context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            var after = Compute(await LoadAsync([mentorId], KpiPeriod.MonthOf(month), ct), mentorId, null, null)
                .Timesheet.First(r => r.SessionId == sessionId);
            return ApiResponse<TimesheetRowResponse>.Success(after);
        });
    }

    // ------------------------------------------------------------------ dashboard

    private async Task<ApiResponse<MentorKpiDashboardResponse>> BuildMentorDashboardAsync(
        int mentorId, string? month, string? level, int? cohortId, bool adminView, CancellationToken ct)
    {
        if (!KpiPeriod.TryParseMonth(month, out var period))
            return ApiResponse<MentorKpiDashboardResponse>.Fail("Tháng thống kê không hợp lệ.", HttpStatusCode.BadRequest);
        var mentor = await context.Users.AsNoTracking()
            .Where(u => u.Id == mentorId && u.Role == Role.Mentor && !u.IsDeleted)
            .Select(u => new MentorInfo(u.Id, (u.FirstName + " " + u.LastName).Trim(), u.AvatarUrl))
            .FirstOrDefaultAsync(ct);
        if (mentor is null) return ApiResponse<MentorKpiDashboardResponse>.NotFound("Không tìm thấy Giáo viên.");

        var data = await LoadAsync([mentorId], period, ct);
        if (data.PeriodPolicy is null)
            return ApiResponse<MentorKpiDashboardResponse>.Fail("Chưa có chính sách chấm công & KPI có hiệu lực cho tháng này.", HttpStatusCode.ServiceUnavailable);

        var normalizedLevel = NormalizeLevel(level);
        var mentorCohorts = data.Cohorts.Values.Where(c => data.Sessions.Any(s => s.CohortId == c.Id && s.Availability.MentorId == mentorId)
                || data.Homework.Any(h => h.CohortId == c.Id && h.MentorId == mentorId))
            .ToList();
        // Ownership: a Mentor (or an Admin URL) can only scope to a class this Mentor actually teaches.
        if (cohortId.HasValue && mentorCohorts.All(c => c.Id != cohortId.Value))
            return ApiResponse<MentorKpiDashboardResponse>.Fail("Lớp học không thuộc Giáo viên này.", HttpStatusCode.Forbidden);

        var calc = Compute(data, mentorId, normalizedLevel, cohortId, adminView);
        var levelOptions = mentorCohorts.Select(LevelOf).Where(l => l is not null).Distinct().OrderBy(LevelOrder).Cast<string>().ToList();
        var classOptions = mentorCohorts
            .Where(c => normalizedLevel is null || LevelOf(c) == normalizedLevel)
            .OrderByDescending(c => c.StartsAt)
            .Select(c => new KpiFilterOptionResponse(c.Id, c.Name, LevelOf(c)))
            .ToList();

        return ApiResponse<MentorKpiDashboardResponse>.Success(new MentorKpiDashboardResponse(
            mentor.Id, string.IsNullOrWhiteSpace(mentor.Name) ? $"#{mentor.Id}" : mentor.Name, mentor.AvatarUrl,
            Month(period), KpiPeriod.StartUtc(period), KpiPeriod.StartUtc(period.AddMonths(1)), data.PeriodEnded, data.NowUtc,
            normalizedLevel, cohortId,
            KpiPeriod.Snapshot(data.PeriodPolicy, period == KpiPeriod.CurrentMonth(data.NowUtc), false),
            levelOptions, classOptions, calc.ActiveLevels,
            new TeachingSummaryResponse(calc.Acc.Required, calc.Acc.Taught, calc.Acc.Pending, calc.Acc.Absent, calc.Acc.Cancelled,
                calc.Acc.Upcoming, calc.Acc.InProgress, calc.Acc.ConfirmedMinutes, calc.Acc.ScheduledMinutesOfTaught),
            new HomeworkSummaryResponse(calc.Acc.AssignedHomework, calc.Acc.RequiredHomework, calc.Acc.RecognizedHomework,
                calc.Acc.ClassesWithTarget, calc.Acc.ClassesMeetingTarget, calc.Acc.Received, calc.Acc.Graded,
                calc.Acc.Received - calc.Acc.Graded, calc.Acc.OverduePending, calc.Acc.GradedActivity, calc.Acc.Backlog, calc.Acc.Quizzes),
            new ResponseSummaryResponse(calc.Acc.AverageResponseMinutes, calc.Acc.ResponseSamples, calc.Acc.SlaEligible, calc.Acc.SlaOnTime,
                calc.Acc.SlaLate, calc.Acc.SlaOverdueUnanswered, calc.Acc.SlaOpen, calc.Acc.SlaHoursInUse.OrderBy(x => x).ToList(), calc.Weekly),
            new RatingSummaryResponse(calc.Acc.ReviewCount, calc.Acc.AverageRating, calc.Acc.PositiveReviews,
                Enumerable.Range(1, 5).ToDictionary(s => s, s => calc.Acc.RatingDistribution[s]), calc.Reviews),
            BuildMetrics(calc.Acc, data.PeriodPolicy, data.PeriodEnded),
            cohortId.HasValue ? [] : calc.Classes,
            calc.Timesheet));
    }

    // ------------------------------------------------------------------ loading (bulk, no N+1)

    private sealed record MentorInfo(int Id, string Name, string? AvatarUrl);

    private sealed class Dataset
    {
        public DateOnly Period { get; init; }
        public DateTime StartUtc { get; init; }
        public DateTime EndUtc { get; init; }
        public DateTime NowUtc { get; init; }
        public bool PeriodEnded => NowUtc >= EndUtc;
        public List<MentorKpiPolicy> Policies { get; init; } = [];
        public MentorKpiPolicy? PeriodPolicy { get; init; }
        public List<StudyCohortSession> Sessions { get; init; } = [];
        public Dictionary<int, StudyCohort> Cohorts { get; init; } = [];
        public Dictionary<Guid, List<MentorAttendanceRecord>> RoomRecords { get; init; } = [];
        public Dictionary<int, List<MentorTimesheetAdjustment>> Adjustments { get; init; } = [];
        public Dictionary<int, string> AdminNames { get; init; } = [];
        public List<HomeworkAssignment> Homework { get; init; } = [];
        public List<ClassQuiz> Quizzes { get; init; } = [];
        public List<CohortMentorReview> Reviews { get; init; } = [];
        public List<string> AllLevels { get; init; } = [];
    }

    private async Task<Dataset> LoadAsync(IReadOnlyCollection<int> mentorIds, DateOnly period, CancellationToken ct)
    {
        var startUtc = KpiPeriod.StartUtc(period);
        var endUtc = KpiPeriod.StartUtc(period.AddMonths(1));
        var policies = await context.MentorKpiPolicies.AsNoTracking().Include(p => p.CreatedByAdmin)
            .Where(p => !p.IsDeleted).ToListAsync(ct);

        // Sessions up to the end of the period (earlier months are needed for cumulative homework targets).
        var sessions = await context.Set<StudyCohortSession>().AsNoTracking()
            .Include(s => s.Availability)
            .Where(s => mentorIds.Contains(s.Availability.MentorId) && !s.Availability.IsDeleted
                && s.Availability.StartTime < endUtc
                && s.Cohort.Status != "Draft" && s.Cohort.Status != "Cancelled" && s.Cohort.EnrollmentClosedAtUtc != null)
            .ToListAsync(ct);

        var homework = await context.HomeworkAssignments.AsNoTracking()
            .Include(h => h.Submission)
            .Where(h => mentorIds.Contains(h.MentorId) && !h.IsDeleted && h.CohortId != null && h.CreatedDate < endUtc)
            .ToListAsync(ct);

        var cohortIds = sessions.Select(s => s.CohortId).Concat(homework.Select(h => h.CohortId!.Value)).Distinct().ToList();
        var cohorts = await context.StudyCohorts.AsNoTracking()
            .Where(c => cohortIds.Contains(c.Id) && c.Status != "Cancelled")
            .ToDictionaryAsync(c => c.Id, ct);
        sessions = sessions.Where(s => cohorts.ContainsKey(s.CohortId)).ToList();
        homework = homework.Where(h => cohorts.ContainsKey(h.CohortId!.Value)).ToList();

        var allRooms = sessions.Select(s => s.Availability.RoomId).Distinct().ToList();
        var records = allRooms.Count == 0 ? [] : await context.MentorAttendanceRecords.AsNoTracking()
            .Where(r => allRooms.Contains(r.RoomId)).ToListAsync(ct);

        var sessionIds = sessions.Select(s => s.Id).ToList();
        var adjustments = sessionIds.Count == 0 ? [] : await context.MentorTimesheetAdjustments.AsNoTracking()
            .Where(a => sessionIds.Contains(a.CohortSessionId)).ToListAsync(ct);
        var adminIds = adjustments.Select(a => a.AdminId).Distinct().ToList();
        var adminNames = adminIds.Count == 0 ? new Dictionary<int, string>() : await context.Users.AsNoTracking()
            .Where(u => adminIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => (u.FirstName + " " + u.LastName).Trim(), ct);

        var quizzes = await context.ClassQuizzes.AsNoTracking()
            .Where(q => mentorIds.Contains(q.MentorId) && !q.IsDeleted && q.Status == "Published"
                && q.PublishedAtUtc >= startUtc && q.PublishedAtUtc < endUtc)
            .ToListAsync(ct);

        var reviews = await CohortReviewRatingQuery.Valid(context.CohortMentorReviews.AsNoTracking())
            .Where(r => mentorIds.Contains(r.MentorId) && !r.IsHidden && r.CreatedAtUtc >= startUtc && r.CreatedAtUtc < endUtc)
            .ToListAsync(ct);
        var reviewCohortIds = reviews.Where(r => r.CohortId.HasValue && !cohorts.ContainsKey(r.CohortId.Value)).Select(r => r.CohortId!.Value).Distinct().ToList();
        if (reviewCohortIds.Count > 0)
            foreach (var c in await context.StudyCohorts.AsNoTracking()
                         .Where(c => reviewCohortIds.Contains(c.Id)).ToListAsync(ct))
                cohorts[c.Id] = c;

        var allLevels = await context.CertificateLevels.AsNoTracking()
            .Where(l => !l.IsDeleted && l.Code != null)
            .OrderBy(l => l.SortOrder).Select(l => l.Code!).ToListAsync(ct);

        var nowUtc = DateTime.UtcNow;
        return new Dataset
        {
            Period = period, StartUtc = startUtc, EndUtc = endUtc, NowUtc = nowUtc,
            Policies = policies, PeriodPolicy = KpiPeriod.PolicyFor(policies, period),
            Sessions = sessions, Cohorts = cohorts,
            RoomRecords = records.GroupBy(r => r.RoomId).ToDictionary(g => g.Key, g => g.ToList()),
            Adjustments = adjustments.GroupBy(a => a.CohortSessionId).ToDictionary(g => g.Key, g => g.OrderBy(a => a.CreatedAtUtc).ThenBy(a => a.Id).ToList()),
            AdminNames = adminNames,
            Homework = homework, Quizzes = quizzes, Reviews = reviews,
            AllLevels = allLevels.Select(l => l.Trim().ToUpperInvariant()).Distinct().ToList(),
        };
    }

    // ------------------------------------------------------------------ calculation

    private sealed class Accumulator
    {
        public int Required, Taught, Pending, Absent, Cancelled, Upcoming, InProgress, ConfirmedMinutes, ScheduledMinutesOfTaught;
        public int AssignedHomework, RequiredHomework, RecognizedHomework, ClassesWithTarget, ClassesMeetingTarget;
        public bool HomeworkTargetDisabled;
        public int Received, Graded, OverduePending, GradedActivity, Backlog, Quizzes;
        public int SlaEligible, SlaOnTime, SlaLate, SlaOverdueUnanswered, SlaOpen;
        public double ResponseMinutesSum;
        public int ResponseSamples;
        public HashSet<int> SlaHoursInUse = [];
        public int ReviewCount, ReviewSum, PositiveReviews;
        public Dictionary<int, int> RatingDistribution = Enumerable.Range(1, 5).ToDictionary(s => s, _ => 0);

        public double? AverageResponseMinutes => ResponseSamples > 0 ? ResponseMinutesSum / ResponseSamples : null;
        public decimal? AverageRating => ReviewCount > 0 ? (decimal)ReviewSum / ReviewCount : null;
        public bool HasActivity => Required + Upcoming + InProgress + Cancelled + AssignedHomework + Received + Quizzes + ReviewCount > 0;

        public static Accumulator Sum(IEnumerable<Accumulator> items)
        {
            var t = new Accumulator();
            foreach (var a in items)
            {
                t.Required += a.Required; t.Taught += a.Taught; t.Pending += a.Pending; t.Absent += a.Absent; t.Cancelled += a.Cancelled;
                t.Upcoming += a.Upcoming; t.InProgress += a.InProgress; t.ConfirmedMinutes += a.ConfirmedMinutes;
                t.ScheduledMinutesOfTaught += a.ScheduledMinutesOfTaught;
                t.AssignedHomework += a.AssignedHomework; t.RequiredHomework += a.RequiredHomework; t.RecognizedHomework += a.RecognizedHomework;
                t.ClassesWithTarget += a.ClassesWithTarget; t.ClassesMeetingTarget += a.ClassesMeetingTarget;
                t.HomeworkTargetDisabled |= a.HomeworkTargetDisabled;
                t.Received += a.Received; t.Graded += a.Graded; t.OverduePending += a.OverduePending; t.GradedActivity += a.GradedActivity;
                t.Backlog += a.Backlog; t.Quizzes += a.Quizzes;
                t.SlaEligible += a.SlaEligible; t.SlaOnTime += a.SlaOnTime; t.SlaLate += a.SlaLate;
                t.SlaOverdueUnanswered += a.SlaOverdueUnanswered; t.SlaOpen += a.SlaOpen;
                t.ResponseMinutesSum += a.ResponseMinutesSum; t.ResponseSamples += a.ResponseSamples;
                t.SlaHoursInUse.UnionWith(a.SlaHoursInUse);
                t.ReviewCount += a.ReviewCount; t.ReviewSum += a.ReviewSum; t.PositiveReviews += a.PositiveReviews;
                foreach (var kv in a.RatingDistribution) t.RatingDistribution[kv.Key] += kv.Value;
            }
            return t;
        }
    }

    private sealed record Calculation(
        Accumulator Acc,
        List<string> ActiveLevels,
        List<TimesheetRowResponse> Timesheet,
        List<KpiClassRowResponse> Classes,
        List<ResponseTimePointResponse> Weekly,
        List<ReviewItemResponse> Reviews);

    private sealed record SessionEval(TimesheetRowResponse Row, DateOnly Month);

    private Calculation Compute(Dataset d, int mentorId, string? level, int? cohortId, bool adminView = false)
    {
        bool InScope(int cid) => d.Cohorts.TryGetValue(cid, out var c)
            && (cohortId is null || cid == cohortId) && (level is null || LevelOf(c) == level);

        var acc = new Accumulator();
        var evals = d.Sessions
            .Where(s => s.Availability.MentorId == mentorId && InScope(s.CohortId))
            .Select(s => Evaluate(d, s, adminView))
            .ToList();

        // ---- Teaching (month of the scheduled date, business time zone)
        var periodRows = evals.Where(e => e.Month == d.Period).Select(e => e.Row).ToList();
        foreach (var r in periodRows)
        {
            switch (r.Status)
            {
                case TimesheetStatus.Taught: acc.Taught++; acc.ConfirmedMinutes += r.ConfirmedMinutes; acc.ScheduledMinutesOfTaught += r.ScheduledMinutes; break;
                case TimesheetStatus.Pending: acc.Pending++; break;
                case TimesheetStatus.Absent: acc.Absent++; break;
                case TimesheetStatus.Cancelled: acc.Cancelled++; break;
                case TimesheetStatus.InProgress: acc.InProgress++; break;
                default: acc.Upcoming++; break;
            }
        }
        acc.Required = acc.Taught + acc.Pending + acc.Absent;

        // ---- Homework (one "giao bài" per class = one assignment group; per-learner rows are not counted twice)
        var policy = d.PeriodPolicy!;
        acc.HomeworkTargetDisabled = policy.HomeworkMinimumCount == 0;
        var mentorHomework = d.Homework.Where(h => h.MentorId == mentorId && InScope(h.CohortId!.Value)).ToList();
        var units = mentorHomework
            .GroupBy(h => (Cohort: h.CohortId!.Value, Key: h.CohortAssignmentGroupKey?.ToString() ?? $"id:{h.Id}"))
            .Select(g => (g.Key.Cohort, AssignedAt: g.Min(h => h.CreatedDate ?? DateTime.MaxValue)))
            .ToList();
        acc.AssignedHomework = units.Count(u => u.AssignedAt >= d.StartUtc && u.AssignedAt < d.EndUtc);

        var classRows = new List<KpiClassRowResponse>();
        var taughtByCohort = evals.Where(e => e.Row.Status == TimesheetStatus.Taught).GroupBy(e => e.Row.CohortId)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Row.ScheduledStartUtc).ToList());
        foreach (var cid in evals.Select(e => e.Row.CohortId).Concat(units.Select(u => u.Cohort)).Distinct())
        {
            var cohort = d.Cohorts[cid];
            // Chỉ tính chỉ tiêu giao bài tập cho Giáo viên phụ trách chính của lớp;
            // Giáo viên dạy thay 1 buổi không có quyền giao bài nên không bị phạt rớt KPI giao bài.
            var isPrimaryCohortMentor = cohort.MentorId == mentorId;
            var requiredInPeriod = 0;
            var recognized = 0;
            if (isPrimaryCohortMentor)
            {
                var taughtStarts = taughtByCohort.GetValueOrDefault(cid) ?? [];
                int TaughtBefore(DateTime t) => taughtStarts.Count(x => x < t);
                int Req(DateTime t) => acc.HomeworkTargetDisabled ? 0
                    : (int)Math.Ceiling(TaughtBefore(t) * (decimal)policy.HomeworkMinimumCount / policy.HomeworkPerSessionCount);
                int AssignedBefore(DateTime t) => units.Count(u => u.Cohort == cid && u.AssignedAt < t);
                var reqStart = Req(d.StartUtc);
                var reqEnd = Req(d.EndUtc);
                var satisfiedStart = Math.Min(AssignedBefore(d.StartUtc), reqStart);
                var satisfiedEnd = Math.Min(AssignedBefore(d.EndUtc), reqEnd);
                requiredInPeriod = reqEnd - reqStart;
                // Earlier extra homework of the SAME class may cover this period; a deficit made up later is capped so no
                // class compensates another and no assignment is counted in two periods.
                recognized = Math.Clamp(satisfiedEnd - satisfiedStart, 0, requiredInPeriod);
                if (requiredInPeriod > 0)
                {
                    acc.RequiredHomework += requiredInPeriod;
                    acc.RecognizedHomework += recognized;
                    acc.ClassesWithTarget++;
                    if (recognized >= requiredInPeriod) acc.ClassesMeetingTarget++;
                }
            }
            var classPeriodRows = periodRows.Where(r => r.CohortId == cid).ToList();
            classRows.Add(new KpiClassRowResponse(cid, cohort.Name, LevelOf(cohort),
                classPeriodRows.Count(r => r.Status is TimesheetStatus.Taught or TimesheetStatus.Pending or TimesheetStatus.Absent),
                classPeriodRows.Count(r => r.Status == TimesheetStatus.Taught),
                classPeriodRows.Where(r => r.Status == TimesheetStatus.Taught).Sum(r => r.ConfirmedMinutes),
                units.Count(u => u.Cohort == cid && u.AssignedAt >= d.StartUtc && u.AssignedAt < d.EndUtc),
                requiredInPeriod, recognized));
        }

        // ---- Grading, SLA, response time (submissions = per learner work)
        var weekly = new Dictionary<DateOnly, (double Sum, int N, int OnTime, HashSet<int> Sla)>();
        foreach (var h in mentorHomework)
        {
            var sub = h.Submission is { IsDeleted: false } s ? s : null;
            if (sub is null) continue;
            var submitted = Utc(sub.SubmittedAt);
            DateTime? published = h.PublishedFeedbackAtUtc.HasValue ? Utc(h.PublishedFeedbackAtUtc.Value) : null;
            var subPolicy = KpiPeriod.PolicyFor(d.Policies, KpiPeriod.MonthOf(submitted)) ?? policy;
            var deadline = submitted.AddHours(subPolicy.ResponseSlaHours);
            var inPeriod = submitted >= d.StartUtc && submitted < d.EndUtc;

            if (inPeriod)
            {
                acc.Received++;
                if (published.HasValue) acc.Graded++;
                else if (deadline < d.NowUtc) acc.OverduePending++;
            }
            if (published.HasValue && published >= d.StartUtc && published < d.EndUtc) acc.GradedActivity++;
            if (submitted < d.StartUtc && (!published.HasValue || published >= d.StartUtc)) acc.Backlog++;

            // SLA cohort = submissions whose response deadline falls in this period.
            if (deadline >= d.StartUtc && deadline < d.EndUtc)
            {
                if (published.HasValue && published >= submitted)
                {
                    acc.SlaEligible++;
                    var onTime = published <= deadline;
                    if (onTime) acc.SlaOnTime++; else acc.SlaLate++;
                    acc.SlaHoursInUse.Add(subPolicy.ResponseSlaHours);
                    var minutes = (published.Value - submitted).TotalMinutes;
                    acc.ResponseMinutesSum += minutes;
                    acc.ResponseSamples++;
                    var week = WeekStart(KpiPeriod.LocalDate(published.Value));
                    var w = weekly.TryGetValue(week, out var existing) ? existing : (Sum: 0d, N: 0, OnTime: 0, Sla: new HashSet<int>());
                    w.Sum += minutes; w.N++; if (onTime) w.OnTime++; w.Sla.Add(subPolicy.ResponseSlaHours);
                    weekly[week] = w;
                }
                else if (!published.HasValue)
                {
                    if (deadline <= d.NowUtc) { acc.SlaEligible++; acc.SlaOverdueUnanswered++; acc.SlaHoursInUse.Add(subPolicy.ResponseSlaHours); }
                    else acc.SlaOpen++;
                }
            }
        }
        var monthStart = d.Period;
        var monthEnd = d.Period.AddMonths(1).AddDays(-1);
        var weeklyPoints = weekly.OrderBy(kv => kv.Key).Select(kv => new ResponseTimePointResponse(
                kv.Key < monthStart ? monthStart : kv.Key,
                kv.Key.AddDays(6) > monthEnd ? monthEnd : kv.Key.AddDays(6),
                kv.Value.N > 0 ? kv.Value.Sum / kv.Value.N : null, kv.Value.N, kv.Value.OnTime,
                kv.Value.Sla.Count == 1 ? kv.Value.Sla.First() : kv.Value.Sla.DefaultIfEmpty(0).Max()))
            .ToList();

        // ---- Quizzes (statistics only; auto-graded, never part of grading KPI)
        acc.Quizzes = d.Quizzes.Count(q => q.MentorId == mentorId && InScope(q.CohortId));

        // ---- Reviews
        var reviewItems = new List<ReviewItemResponse>();
        foreach (var r in d.Reviews.Where(r => r.MentorId == mentorId
                     && (r.CohortId is null ? cohortId is null && level is null : InScope(r.CohortId.Value)))
                     .OrderByDescending(r => r.CreatedAtUtc))
        {
            var star = Math.Clamp(r.Rating, 1, 5);
            acc.ReviewCount++; acc.ReviewSum += star; acc.RatingDistribution[star]++;
            if (star >= MentorKpiPolicy.PositiveRatingMinimum) acc.PositiveReviews++;
            if (reviewItems.Count < ReviewListLimit)
                reviewItems.Add(new ReviewItemResponse(r.Id, star, r.Comment,
                    r.CohortId.HasValue && d.Cohorts.TryGetValue(r.CohortId.Value, out var rc) ? rc.Name : null, r.CreatedAtUtc));
        }

        var activeLevels = periodRows.Where(r => r.Status is TimesheetStatus.Taught or TimesheetStatus.Pending or TimesheetStatus.Absent or TimesheetStatus.InProgress)
            .Select(r => r.LevelCode).Where(l => l is not null).Cast<string>().Distinct().OrderBy(LevelOrder).ToList();

        return new Calculation(acc, activeLevels,
            periodRows.OrderByDescending(r => r.ScheduledStartUtc).ToList(),
            classRows.Where(c => c.RequiredSessions + c.AssignedHomework + c.RequiredHomework > 0
                    || periodRows.Any(r => r.CohortId == c.CohortId))
                .OrderBy(c => c.CohortName, StringComparer.CurrentCultureIgnoreCase).ToList(),
            weeklyPoints, reviewItems);
    }

    /// <summary>
    /// Timesheet rule (approved): latest Admin reconciliation wins → otherwise a session completed through the lifecycle
    /// with the Mentor AND at least one learner having joined the room is credited its scheduled minutes (covers the
    /// Time Skip demo flow; no meeting logs are created) → otherwise Mentor presence ≥ policy minimum gives
    /// min(presence, scheduled) → otherwise "Chờ xác nhận". Missing data is never turned into an absence.
    /// </summary>
    private SessionEval Evaluate(Dataset d, StudyCohortSession s, bool adminView)
    {
        var start = Utc(s.Availability.StartTime);
        var end = Utc(s.Availability.EndTime);
        var scheduled = Math.Max(0, (int)Math.Round((end - start).TotalMinutes));
        var month = KpiPeriod.MonthOf(start);
        var monthPolicy = KpiPeriod.PolicyFor(d.Policies, month) ?? d.PeriodPolicy!;
        var cohort = d.Cohorts[s.CohortId];
        var records = d.RoomRecords.GetValueOrDefault(s.Availability.RoomId) ?? [];
        var mentorRecord = records.Where(r => r.UserId == s.Availability.MentorId && r.Role == "Mentor").ToList();
        int? presenceMinutes = mentorRecord.Count == 0 ? null : (int)Math.Floor(mentorRecord.Sum(r => r.TotalDurationSeconds) / 60d);
        var mentorJoined = mentorRecord.Any(r => r.FirstJoinedAtUtc != null) || s.ActualStartedAtUtc != null;
        var learnerJoined = records.Any(r => r.Role == "Learner" && r.FirstJoinedAtUtc != null);
        var adjustments = d.Adjustments.GetValueOrDefault(s.Id) ?? [];

        string status; string? source = null; string? reason = null; var confirmed = 0;
        var latest = adjustments.LastOrDefault();
        if (s.Status is "Cancelled" or "Rescheduled")
        {
            status = TimesheetStatus.Cancelled; reason = s.Status;
        }
        else if (latest is not null)
        {
            status = latest.NewStatus == MentorTimesheetAdjustment.StatusTaught ? TimesheetStatus.Taught : TimesheetStatus.Absent;
            confirmed = latest.NewConfirmedMinutes; source = TimesheetSource.AdminAdjustment;
        }
        else if (s.Status == "Completed")
        {
            if (mentorJoined && learnerJoined)
            {
                status = TimesheetStatus.Taught; confirmed = scheduled; source = TimesheetSource.CompletionFlow;
            }
            else if (presenceMinutes is int p && scheduled > 0 && (decimal)p * 100m >= scheduled * monthPolicy.MinimumPresencePercent)
            {
                status = TimesheetStatus.Taught; confirmed = Math.Min(p, scheduled); source = TimesheetSource.Presence;
            }
            else
            {
                status = TimesheetStatus.Pending;
                reason = presenceMinutes is null ? "NoPresenceData" : !learnerJoined ? "NoLearnerJoined" : "PresenceBelowMinimum";
            }
        }
        else if (s.Status == "InProgress")
        {
            // Buổi đang mở tự động nhưng đã quá giờ kết thúc mà chưa chốt Completed -> chuyển Pending
            // để tính đủ vào mẫu số KPI và cho phép Admin đối soát vắng mặt.
            if (end <= d.NowUtc)
            {
                status = TimesheetStatus.Pending;
                reason = s.ActualStartedAtUtc.HasValue ? "NotEndedAfterSchedule" : "NotCompleted";
            }
            else
            {
                status = TimesheetStatus.InProgress;
            }
        }
        else if (end <= d.NowUtc)
        {
            status = TimesheetStatus.Pending; reason = "NotCompleted";
        }
        else status = TimesheetStatus.Upcoming;

        var row = new TimesheetRowResponse(
            s.Id, cohort.Id, cohort.Name, LevelOf(cohort), s.Number, start, end, scheduled, presenceMinutes, confirmed,
            status, source, reason,
            s.ActualStartedAtUtc.HasValue ? Utc(s.ActualStartedAtUtc.Value) : null,
            s.ActualEndedAtUtc.HasValue ? Utc(s.ActualEndedAtUtc.Value) : null,
            learnerJoined,
            adminView && status == TimesheetStatus.Pending,
            adjustments.Select(a => new TimesheetAdjustmentResponse(a.Id, a.PreviousStatus, a.NewStatus, a.PreviousConfirmedMinutes,
                a.NewConfirmedMinutes, a.Reason, a.Evidence, d.AdminNames.GetValueOrDefault(a.AdminId), a.CreatedAtUtc)).ToList());
        return new SessionEval(row, month);
    }

    // ------------------------------------------------------------------ metrics

    private static readonly string[] MetricKeys = ["teaching", "homework", "grading", "onTime", "averageRating", "positive"];

    private static List<KpiMetricResponse> BuildMetrics(Accumulator a, MentorKpiPolicy p, bool periodEnded)
        => MetricKeys.Select(k => MetricFor(a, p, periodEnded, k)).ToList();

    private static KpiMetricResponse MetricFor(Accumulator a, MentorKpiPolicy p, bool periodEnded, string key)
    {
        var provisional = !periodEnded;
        static decimal Pct(int n, int dd) => dd == 0 ? 0 : (decimal)n * 100m / dd;
        static bool AtLeast(int n, int dd, decimal target) => (decimal)n * 100m >= dd * target;
        switch (key)
        {
            case "teaching":
                if (a.Required == 0) return new(key, null, p.TeachingCompletionTargetPercent, 0, 0, KpiStatus.NoData, provisional);
                return new(key, Pct(a.Taught, a.Required), p.TeachingCompletionTargetPercent, a.Taught, a.Required,
                    AtLeast(a.Taught, a.Required, p.TeachingCompletionTargetPercent) ? KpiStatus.Met
                        : a.Pending > 0 ? KpiStatus.PendingConfirmation : KpiStatus.NotMet, provisional);
            case "homework":
                if (a.HomeworkTargetDisabled) return new(key, null, null, a.AssignedHomework, null, KpiStatus.NotApplicable, provisional);
                if (a.RequiredHomework == 0) return new(key, null, 100, a.RecognizedHomework, 0, KpiStatus.NoData, provisional);
                return new(key, Pct(a.RecognizedHomework, a.RequiredHomework), 100, a.RecognizedHomework, a.RequiredHomework,
                    a.RecognizedHomework >= a.RequiredHomework ? KpiStatus.Met : KpiStatus.NotMet, provisional);
            case "grading":
                if (a.Received == 0) return new(key, null, p.GradingCompletionTargetPercent, 0, 0, KpiStatus.NoData, provisional);
                var openWithin = a.Received - a.Graded - a.OverduePending;
                return new(key, Pct(a.Graded, a.Received), p.GradingCompletionTargetPercent, a.Graded, a.Received,
                    AtLeast(a.Graded, a.Received, p.GradingCompletionTargetPercent) ? KpiStatus.Met
                        : openWithin > 0 ? KpiStatus.PendingConfirmation : KpiStatus.NotMet, provisional);
            case "onTime":
                if (a.SlaEligible == 0) return new(key, null, p.OnTimeResponseTargetPercent, 0, 0, KpiStatus.NoData, provisional);
                return new(key, Pct(a.SlaOnTime, a.SlaEligible), p.OnTimeResponseTargetPercent, a.SlaOnTime, a.SlaEligible,
                    AtLeast(a.SlaOnTime, a.SlaEligible, p.OnTimeResponseTargetPercent) ? KpiStatus.Met : KpiStatus.NotMet, provisional);
            case "averageRating":
                if (a.ReviewCount == 0) return new(key, null, p.AverageRatingTarget, 0, 0, KpiStatus.NoData, provisional);
                return new(key, a.AverageRating, p.AverageRatingTarget, a.ReviewSum, a.ReviewCount,
                    a.ReviewSum >= a.ReviewCount * p.AverageRatingTarget ? KpiStatus.Met : KpiStatus.NotMet, provisional);
            default: // positive
                if (a.ReviewCount == 0) return new("positive", null, p.PositiveReviewTargetPercent, 0, 0, KpiStatus.NoData, provisional);
                return new("positive", Pct(a.PositiveReviews, a.ReviewCount), p.PositiveReviewTargetPercent, a.PositiveReviews, a.ReviewCount,
                    AtLeast(a.PositiveReviews, a.ReviewCount, p.PositiveReviewTargetPercent) ? KpiStatus.Met : KpiStatus.NotMet, provisional);
        }
    }

    // ------------------------------------------------------------------ helpers

    private static DateTime Utc(DateTime value) => value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
    private static string Month(DateOnly m) => $"{m.Year:D4}-{m.Month:D2}";
    private static DateOnly WeekStart(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
    private static string? LevelOf(StudyCohort c) => string.IsNullOrWhiteSpace(c.Level) ? null : c.Level.Trim().ToUpperInvariant();
    private static int LevelOrder(string? code) => code is { Length: > 1 } && int.TryParse(code[1..], out var n) ? -n : 0;
    private static string? NormalizeLevel(string? level) => string.IsNullOrWhiteSpace(level) ? null : level.Trim().ToUpperInvariant();
}
