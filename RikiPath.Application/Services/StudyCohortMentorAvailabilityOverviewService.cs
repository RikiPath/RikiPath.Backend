using System.Net;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Responses;
using RikiPath.Domain;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;
using RikiPath.Domain.MentorScheduling;

namespace RikiPath.Application.Services;

// Tổng quan lịch trống & lịch dạy thực tế của toàn bộ Giáo viên đã duyệt trong hệ thống cho Admin.
// Nguồn sự thật trùng khớp với MentorTeachingConflictService: lớp đang hoạt động (Published),
// lời mời dạy lớp đang chờ (Draft + Pending invitation), và đề xuất mở lớp đã duyệt.
public sealed partial class StudyCourseService
{
    private const int OverviewDayStartMinute = 7 * 60;   // 07:00 giờ Việt Nam
    private const int OverviewDayEndMinute = 22 * 60;    // 22:00 giờ Việt Nam
    private const int OverviewMinFreeSlotMinutes = 30;

    private static readonly Lazy<TimeZoneInfo> OverviewVnZone =
        new(() => TimeZoneInfo.FindSystemTimeZoneById(MentorSlotPolicy.BusinessTimeZoneId));

    private sealed record BusySlotProjection(
        int MentorId,
        int? CohortId,
        string CohortName,
        string? Level,
        int? SessionId,
        int? SessionNumber,
        DateTime StartUtc,
        DateTime EndUtc,
        string Kind,
        bool IsSubstitute);

    private static string FormatMinuteOfDay(int minute)
    {
        var clamped = Math.Clamp(minute, 0, 24 * 60);
        var h = clamped / 60;
        var m = clamped % 60;
        return $"{h:00}:{m:00}";
    }

    private static string VnWeekdayLabel(DayOfWeek dayOfWeek) => dayOfWeek switch
    {
        DayOfWeek.Monday => "Thứ 2",
        DayOfWeek.Tuesday => "Thứ 3",
        DayOfWeek.Wednesday => "Thứ 4",
        DayOfWeek.Thursday => "Thứ 5",
        DayOfWeek.Friday => "Thứ 6",
        DayOfWeek.Saturday => "Thứ 7",
        _ => "Chủ nhật",
    };

    private static List<(int StartMinute, int EndMinute)> ComputeFreeMinuteWindows(
        IReadOnlyList<(int StartMinute, int EndMinute)> busyLocalIntervals,
        int restMinutes)
    {
        var blocked = new List<(int Start, int End)>();
        foreach (var (s, e) in busyLocalIntervals)
        {
            var bStart = Math.Max(OverviewDayStartMinute, s - restMinutes);
            var bEnd = Math.Min(OverviewDayEndMinute, e + restMinutes);
            if (bEnd > bStart)
                blocked.Add((bStart, bEnd));
        }

        if (blocked.Count == 0)
            return [(OverviewDayStartMinute, OverviewDayEndMinute)];

        blocked.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.End.CompareTo(b.End));

        var merged = new List<(int Start, int End)>(blocked.Count);
        foreach (var interval in blocked)
        {
            if (merged.Count == 0 || interval.Start > merged[^1].End)
                merged.Add(interval);
            else if (interval.End > merged[^1].End)
                merged[^1] = (merged[^1].Start, interval.End);
        }

        var free = new List<(int StartMinute, int EndMinute)>();
        var cursor = OverviewDayStartMinute;
        foreach (var (bStart, bEnd) in merged)
        {
            if (bStart - cursor >= OverviewMinFreeSlotMinutes)
                free.Add((cursor, bStart));
            if (bEnd > cursor)
                cursor = bEnd;
        }

        if (OverviewDayEndMinute - cursor >= OverviewMinFreeSlotMinutes)
            free.Add((cursor, OverviewDayEndMinute));

        return free;
    }

    public Task<ApiResponse<object>> AdminMentorAvailabilityOverviewAsync(
        DateTime? fromUtc,
        DateTime? toUtc,
        string? level,
        int? mentorId,
        CancellationToken ct) => Run(async () =>
    {
        Admin();

        var vnZone = OverviewVnZone.Value;
        var nowUtc = DateTime.UtcNow;
        var nowVnDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, vnZone));

        DateOnly startLocalDate;
        DateOnly endLocalDate;
        if (fromUtc.HasValue && toUtc.HasValue)
        {
            var fUtc = AsUtc(fromUtc.Value);
            var tUtc = AsUtc(toUtc.Value);
            Rule(tUtc > fUtc && tUtc - fUtc <= TimeSpan.FromDays(31),
                "AVAILABILITY_OVERVIEW_RANGE_INVALID",
                "Khoảng thời gian xem lịch phải hợp lệ và tối đa 31 ngày.");

            startLocalDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(fUtc, vnZone));
            // Nếu tUtc là 00:00 ngày kế tiếp theo giờ VN, lùi 1 tick để lấy đúng ngày kết thúc.
            endLocalDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(tUtc.AddTicks(-1), vnZone));
            if (endLocalDate < startLocalDate) endLocalDate = startLocalDate;
            Rule(endLocalDate.DayNumber - startLocalDate.DayNumber <= 30,
                "AVAILABILITY_OVERVIEW_RANGE_INVALID",
                "Khoảng thời gian xem lịch tối đa 31 ngày.");
        }
        else
        {
            startLocalDate = MentorSlotPolicy.GetMondayOfWeek(nowVnDate);
            endLocalDate = startLocalDate.AddDays(6);
        }

        var windowStartUtc = TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(startLocalDate.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified), vnZone);
        var windowEndUtc = TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(endLocalDate.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified), vnZone);

        var normalizedLevel = string.IsNullOrWhiteSpace(level) || string.Equals(level.Trim(), "ALL", StringComparison.OrdinalIgnoreCase)
            ? null
            : level.Trim().ToUpperInvariant();
        if (normalizedLevel is not null)
        {
            var levelExists = await uow.CertificateLevels.Query().AsNoTracking()
                .AnyAsync(x => x.Code.ToUpper() == normalizedLevel && !x.IsDeleted
                    && !x.CertificateType.IsDeleted && x.CertificateType.IsActive, ct);
            Rule(levelExists,
                "AVAILABILITY_OVERVIEW_LEVEL_INVALID",
                "Cấp độ lọc không tồn tại hoặc chưa được kích hoạt.");
        }

        var policy = await CurrentPolicyAsync(ct);
        var restMinutes = Math.Max(0, policy.Version == 0 ? MentorSlotPolicy.MinimumRestMinutes : policy.RestMinutes);

        var mentorQuery = uow.UserAccounts.Query().AsNoTracking()
            .Include(x => x.MentorProfile)
            .Where(x => x.Role == Role.Mentor
                && !x.IsDeleted
                && x.MentorProfile != null
                && x.MentorProfile.VerificationStatus == MentorVerificationStatus.Approved);

        if (mentorId.HasValue && mentorId.Value > 0)
            mentorQuery = mentorQuery.Where(x => x.Id == mentorId.Value);

        var allApprovedMentors = await mentorQuery
            .OrderBy(x => x.FirstName)
            .ThenBy(x => x.LastName)
            .ThenBy(x => x.Id)
            .ToListAsync(ct);

        var allMentorIds = allApprovedMentors.Select(m => m.Id).ToList();

        var allQualRows = allMentorIds.Count == 0 || uow.MentorTeachingQualifications is null
            ? []
            : await uow.MentorTeachingQualifications.Query().AsNoTracking()
                .Include(q => q.CertificateLevel)
                .Where(q => allMentorIds.Contains(q.MentorUserId))
                .Select(q => new { q.MentorUserId, Code = q.CertificateLevel.Code, q.IsActive, q.RevokedAtUtc })
                .ToListAsync(ct);

        var activeQualificationsByMentor = allQualRows
            .Where(q => q.IsActive && q.RevokedAtUtc == null)
            .GroupBy(q => q.MentorUserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Code).Distinct(StringComparer.OrdinalIgnoreCase).ToList());

        var revokedQualificationsByMentor = allQualRows
            .Where(q => !q.IsActive || q.RevokedAtUtc != null)
            .GroupBy(q => q.MentorUserId)
            .ToDictionary(g => g.Key, g =>
            {
                var active = activeQualificationsByMentor.GetValueOrDefault(g.Key) ?? [];
                return g.Select(x => x.Code)
                    .Where(c => !active.Contains(c, StringComparer.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            });

        var filteredMentors = new List<(UserAccount Mentor, List<string> TeachingLevels)>();
        foreach (var mentor in allApprovedMentors)
        {
            var directCodes = activeQualificationsByMentor.GetValueOrDefault(mentor.Id) ?? [];
            var revokedCodes = revokedQualificationsByMentor.GetValueOrDefault(mentor.Id) ?? [];

            if (normalizedLevel is not null)
            {
                if (!CanMentorTeachLevelGoverned(directCodes, revokedCodes, mentor.MentorProfile?.JlptLevel, normalizedLevel))
                    continue;
            }

            var teachingLevels = new List<string>();
            foreach (var code in new[] { "N5", "N4", "N3", "N2" })
            {
                if (CanMentorTeachLevelGoverned(directCodes, revokedCodes, mentor.MentorProfile?.JlptLevel, code))
                {
                    teachingLevels.Add(code);
                }
            }

            filteredMentors.Add((mentor, teachingLevels));
        }

        var targetMentorIds = filteredMentors.Select(x => x.Mentor.Id).ToList();

        var activeCohortCounts = targetMentorIds.Count == 0
            ? new Dictionary<int, int>()
            : await uow.StudyCohorts.Query().AsNoTracking()
                .Where(g => (g.Status == StudyCohortStatuses.Published || g.Status == StudyCohortStatuses.Teaching)
                    && targetMentorIds.Contains(g.MentorId)
                    && g.Sessions.Any(s => !s.Availability.IsDeleted && s.Availability.EndTime > nowUtc))
                .GroupBy(g => g.MentorId)
                .Select(g => new { MentorId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.MentorId, x => x.Count, ct);

        // Nạp toàn bộ cam kết giảng dạy thực tế trong khung [windowStartUtc - 1 ngày, windowEndUtc + 1 ngày]
        var queryStart = windowStartUtc.AddDays(-1);
        var queryEnd = windowEndUtc.AddDays(1);

        var busyByMentor = new Dictionary<int, List<BusySlotProjection>>();
        var seenAvIds = new HashSet<int>();

        if (targetMentorIds.Count > 0)
        {
            var pendingDraftCohortMentors = await uow.StudyCohortMentorInvitations.Query().AsNoTracking()
                .Where(i => targetMentorIds.Contains(i.MentorId)
                    && i.Status == StudyCohortMentorInvitation.Pending)
                .Select(i => new { i.CohortId, i.MentorId })
                .ToListAsync(ct);
            var pendingDraftPairSet = pendingDraftCohortMentors
                .Select(x => (x.CohortId, x.MentorId))
                .ToHashSet();
            var pendingDraftCohortIds = pendingDraftCohortMentors.Select(x => x.CohortId).Distinct().ToList();

            var cohortSessions = await uow.StudyCohorts.Query().AsNoTracking()
                .Where(g => g.Status == StudyCohortStatuses.Published
                    || g.Status == StudyCohortStatuses.Teaching
                    || (g.Status == StudyCohortStatuses.Draft && pendingDraftCohortIds.Contains(g.Id)))
                .SelectMany(g => g.Sessions
                    .Where(s => s.Availability != null
                        && targetMentorIds.Contains(s.Availability.MentorId)
                        && !s.Availability.IsDeleted
                        && s.Availability.RejectedAt == null
                        && s.Status != "Cancelled"
                        && s.Status != "Rescheduled"
                        && s.Availability.StartTime < queryEnd
                        && s.Availability.EndTime > queryStart)
                    .Select(s => new
                    {
                        s.Id,
                        s.Number,
                        s.AvailabilityId,
                        MentorId = s.Availability.MentorId,
                        CohortId = g.Id,
                        CohortName = g.Name,
                        CohortStatus = g.Status,
                        PrimaryMentorId = g.MentorId,
                        g.Level,
                        s.Availability.StartTime,
                        s.Availability.EndTime,
                    }))
                .ToListAsync(ct);

            foreach (var row in cohortSessions)
            {
                if (row.CohortStatus == "Draft" && !pendingDraftPairSet.Contains((row.CohortId, row.MentorId)))
                    continue;
                if (!seenAvIds.Add(row.AvailabilityId))
                    continue;

                if (!busyByMentor.TryGetValue(row.MentorId, out var list))
                {
                    list = [];
                    busyByMentor[row.MentorId] = list;
                }

                list.Add(new BusySlotProjection(
                    row.MentorId,
                    row.CohortId,
                    row.CohortName,
                    row.Level,
                    row.Id,
                    row.Number,
                    AsUtc(row.StartTime),
                    AsUtc(row.EndTime),
                    row.CohortStatus == "Draft" ? "PendingInvitation" : "Published",
                    row.MentorId != row.PrimaryMentorId));
            }

            // Loại trừ slot thuộc lớp đã hủy khi xét các đề xuất mở lớp đã duyệt.
            var cancelledCohortAvIds = (await uow.StudyCohorts.Query().AsNoTracking()
                .Where(g => g.Status == "Cancelled" && targetMentorIds.Contains(g.MentorId))
                .SelectMany(g => g.Sessions.Select(s => s.AvailabilityId))
                .ToListAsync(ct)).ToHashSet();

            var proposalSlots = await uow.MentorAvailabilities.Query().AsNoTracking()
                .Include(a => a.TeachingProposal).ThenInclude(p => p!.CertificateLevel)
                .Where(a => targetMentorIds.Contains(a.MentorId)
                    && !a.IsDeleted
                    && a.RejectedAt == null
                    && a.IsApproved
                    && a.EndTime > queryStart
                    && a.StartTime < queryEnd
                    && a.TeachingProposalId != null
                    && a.TeachingProposal != null
                    && (a.TeachingProposal.Status == MentorTeachingProposalStatus.OpenedClass
                        || a.TeachingProposal.Status == MentorTeachingProposalStatus.Approved))
                .Select(a => new
                {
                    a.Id,
                    a.MentorId,
                    CourseTitle = a.TeachingProposal != null ? a.TeachingProposal.CourseTitle : null,
                    Level = a.TeachingProposal != null && a.TeachingProposal.CertificateLevel != null
                        ? a.TeachingProposal.CertificateLevel.Code
                        : null,
                    a.StartTime,
                    a.EndTime,
                })
                .ToListAsync(ct);

            foreach (var slot in proposalSlots)
            {
                if (cancelledCohortAvIds.Contains(slot.Id) || !seenAvIds.Add(slot.Id))
                    continue;

                if (!busyByMentor.TryGetValue(slot.MentorId, out var list))
                {
                    list = [];
                    busyByMentor[slot.MentorId] = list;
                }

                list.Add(new BusySlotProjection(
                    slot.MentorId,
                    null,
                    string.IsNullOrWhiteSpace(slot.CourseTitle) ? "Lớp học đã duyệt" : slot.CourseTitle,
                    slot.Level,
                    null,
                    null,
                    AsUtc(slot.StartTime),
                    AsUtc(slot.EndTime),
                    "Proposal",
                    false));
            }
        }

        // Xây dựng danh sách ngày trong khoảng
        var dayMetaList = new List<(DateOnly Date, string DateKey, int Weekday, string WeekdayLabel, DateTime DayStartUtc, DateTime DayEndUtc)>();
        for (var d = startLocalDate; d <= endLocalDate; d = d.AddDays(1))
        {
            var dStartUtc = TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(d.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified), vnZone);
            var dEndUtc = TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(d.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified), vnZone);
            dayMetaList.Add((d, d.ToString("yyyy-MM-dd"), (int)d.DayOfWeek, VnWeekdayLabel(d.DayOfWeek), dStartUtc, dEndUtc));
        }

        var mentorRows = new List<object>(filteredMentors.Count);
        var totalBusySessionsAll = 0;
        var totalFreeMinutesAll = 0;
        var mentorsWithFreeSlots = 0;

        foreach (var (mentor, teachingLevels) in filteredMentors)
        {
            var mentorBusy = busyByMentor.GetValueOrDefault(mentor.Id) ?? [];
            var mentorDays = new List<object>(dayMetaList.Count);
            var mentorBusyCount = 0;
            var mentorFreeMinutes = 0;

            foreach (var day in dayMetaList)
            {
                var dayBusy = mentorBusy
                    .Where(b => b.StartUtc < day.DayEndUtc && b.EndUtc > day.DayStartUtc)
                    .OrderBy(b => b.StartUtc)
                    .ToList();

                var localBusyIntervals = new List<(int StartMinute, int EndMinute)>(dayBusy.Count);
                var dayBusyDtos = new List<object>(dayBusy.Count);

                foreach (var b in dayBusy)
                {
                    var clampedStartUtc = b.StartUtc < day.DayStartUtc ? day.DayStartUtc : b.StartUtc;
                    var clampedEndUtc = b.EndUtc > day.DayEndUtc ? day.DayEndUtc : b.EndUtc;
                    var localStart = TimeZoneInfo.ConvertTimeFromUtc(clampedStartUtc, vnZone);
                    var localEnd = TimeZoneInfo.ConvertTimeFromUtc(clampedEndUtc, vnZone);
                    var startMin = localStart.Hour * 60 + localStart.Minute;
                    var endMin = localEnd.Date > day.Date.ToDateTime(TimeOnly.MinValue).Date
                        ? 24 * 60
                        : localEnd.Hour * 60 + localEnd.Minute;

                    if (endMin > startMin)
                        localBusyIntervals.Add((startMin, endMin));

                    dayBusyDtos.Add(new
                    {
                        b.CohortId,
                        b.CohortName,
                        b.Level,
                        b.SessionId,
                        b.SessionNumber,
                        StartTimeUtc = b.StartUtc,
                        EndTimeUtc = b.EndUtc,
                        StartMinute = startMin,
                        EndMinute = endMin,
                        StartLocal = FormatMinuteOfDay(startMin),
                        EndLocal = FormatMinuteOfDay(endMin),
                        b.Kind,
                        b.IsSubstitute,
                    });
                }

                var freeWindows = ComputeFreeMinuteWindows(localBusyIntervals, restMinutes);
                var dayFreeMinutes = freeWindows.Sum(w => w.EndMinute - w.StartMinute);

                mentorBusyCount += dayBusy.Count;
                mentorFreeMinutes += dayFreeMinutes;

                mentorDays.Add(new
                {
                    day.DateKey,
                    day.Weekday,
                    day.WeekdayLabel,
                    IsFullDayFree = dayBusy.Count == 0,
                    FreeMinutes = dayFreeMinutes,
                    BusySessions = dayBusyDtos,
                    FreeWindows = freeWindows.Select(w =>
                    {
                        var duration = w.EndMinute - w.StartMinute;
                        return new
                        {
                            StartMinute = w.StartMinute,
                            EndMinute = w.EndMinute,
                            StartLocal = FormatMinuteOfDay(w.StartMinute),
                            EndLocal = FormatMinuteOfDay(w.EndMinute),
                            DurationMinutes = duration,
                            CanFit90Min = duration >= 90,
                            CanFit120Min = duration >= 120,
                        };
                    }).ToList(),
                });
            }

            if (mentorFreeMinutes > 0) mentorsWithFreeSlots++;
            totalBusySessionsAll += mentorBusyCount;
            totalFreeMinutesAll += mentorFreeMinutes;

            mentorRows.Add(new
            {
                MentorId = mentor.Id,
                Name = $"{mentor.FirstName} {mentor.LastName}".Trim(),
                mentor.Email,
                mentor.AvatarUrl,
                JlptLevel = mentor.MentorProfile?.JlptLevel,
                TeachingLevels = teachingLevels,
                ActiveCohortCount = activeCohortCounts.GetValueOrDefault(mentor.Id, 0),
                BusySessionCount = mentorBusyCount,
                TotalFreeMinutes = mentorFreeMinutes,
                TotalFreeHours = Math.Round(mentorFreeMinutes / 60d, 1),
                Days = mentorDays,
            });
        }

        return (object)new
        {
            FromUtc = windowStartUtc,
            ToUtc = windowEndUtc,
            StartDateKey = startLocalDate.ToString("yyyy-MM-dd"),
            EndDateKey = endLocalDate.ToString("yyyy-MM-dd"),
            RestMinutes = restMinutes,
            DayStartMinute = OverviewDayStartMinute,
            DayEndMinute = OverviewDayEndMinute,
            DayStartTime = FormatMinuteOfDay(OverviewDayStartMinute),
            DayEndTime = FormatMinuteOfDay(OverviewDayEndMinute),
            Days = dayMetaList.Select(d => new
            {
                d.DateKey,
                d.Weekday,
                d.WeekdayLabel,
            }).ToList(),
            Summary = new
            {
                TotalMentors = filteredMentors.Count,
                MentorsWithFreeSlots = mentorsWithFreeSlots,
                TotalBusySessions = totalBusySessionsAll,
                TotalFreeHours = Math.Round(totalFreeMinutesAll / 60d, 1),
            },
            Mentors = mentorRows,
        };
    });
}
