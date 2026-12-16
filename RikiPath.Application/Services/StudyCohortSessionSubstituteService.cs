using System.Net;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Common;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.StudyCourses;
using RikiPath.Application.Responses;
using RikiPath.Domain;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;
using RikiPath.Domain.MentorScheduling;

namespace RikiPath.Application.Services;

// Quản lý yêu cầu dạy thay cho MỘT buổi học cụ thể:
// - Mentor báo bận buổi cụ thể -> gửi yêu cầu tới Admin (lưu trên MentorAvailability.ChangeRequestedAt / ChangeRequestReason).
// - Admin kiểm tra danh sách Mentor đủ trình độ và đang trống đúng khung giờ đó -> phân công dạy thay hoặc từ chối.
// - Chỉ chuyển MentorAvailability của riêng buổi đó sang Mentor dạy thay; lớp vẫn giữ Mentor chính cho các buổi khác.
public sealed partial class StudyCourseService
{
    private const string SubstituteAssignedPrefix = "Đã phân công dạy thay:";
    private const string SubstituteRejectedPrefix = "Từ chối yêu cầu dạy thay:";

    private static string? ResolveSubstituteStatus(MentorAvailability? availability)
    {
        if (availability is null || !availability.ChangeRequestedAt.HasValue)
            return null;

        if (string.IsNullOrWhiteSpace(availability.ChangeResolution))
            return "Pending";

        if (availability.ChangeResolution.StartsWith(SubstituteAssignedPrefix, StringComparison.Ordinal))
            return "Assigned";

        if (availability.ChangeResolution.StartsWith(SubstituteRejectedPrefix, StringComparison.Ordinal))
            return "Rejected";

        return null;
    }

    private static string FormatVnSlotLabel(DateTime startUtc, DateTime endUtc)
    {
        var startVn = AsUtc(startUtc).AddHours(7);
        var endVn = AsUtc(endUtc).AddHours(7);
        return $"{startVn:dd/MM/yyyy} ({startVn:HH:mm}-{endVn:HH:mm})";
    }

    public Task<ApiResponse<object>> RequestSessionSubstituteAsync(
        int cohortId, int sessionId, RequestSessionSubstituteRequest request, CancellationToken ct) => Run(async () =>
    {
        Rule(Actor.Role == Role.Mentor, "SESSION_SUBSTITUTE_FORBIDDEN",
            "Chỉ Giáo viên phụ trách buổi học mới có thể gửi yêu cầu dạy thay.", HttpStatusCode.Forbidden);

        var reason = request.Reason?.Trim() ?? string.Empty;
        Rule(reason.Length is >= 5 and <= 500, "SESSION_SUBSTITUTE_REASON_REQUIRED",
            "Vui lòng nhập lý do báo bận / xin dạy thay từ 5 đến 500 ký tự.");

        object payload = new { };
        await uow.ExecuteInTransactionAsync(async token =>
        {
            await uow.StudyCourses.LockCohortAsync(cohortId, token);

            var cohort = await uow.StudyCohorts.Query()
                .Include(x => x.Mentor)
                .Include(x => x.Sessions).ThenInclude(s => s.Availability).ThenInclude(a => a.Mentor)
                .AsSplitQuery()
                .SingleOrDefaultAsync(x => x.Id == cohortId, token);

            Rule(cohort is not null, "SESSION_SUBSTITUTE_COHORT_NOT_FOUND",
                "Không tìm thấy lớp học.", HttpStatusCode.NotFound);
            Rule(StudyCohortStatuses.IsActiveOperational(cohort!.Status),
                "SESSION_SUBSTITUTE_COHORT_NOT_ACTIVE",
                "Chỉ có thể xin dạy thay cho lớp học đang hoạt động.", HttpStatusCode.Conflict);

            var session = cohort.Sessions.FirstOrDefault(s => s.Id == sessionId);
            Rule(session?.Availability is not null
                    && !session.Availability.IsDeleted
                    && session.Availability.IsApproved
                    && session.Availability.RejectedAt is null,
                "SESSION_SUBSTITUTE_SESSION_NOT_FOUND",
                "Không tìm thấy buổi học hợp lệ trong lớp.", HttpStatusCode.NotFound);

            var avail = session!.Availability;
            Rule(avail.MentorId == Actor.Id, "SESSION_SUBSTITUTE_NOT_SESSION_MENTOR",
                "Chỉ Giáo viên đang phụ trách buổi học này mới có thể gửi yêu cầu dạy thay.", HttpStatusCode.Forbidden);

            var now = DateTime.UtcNow;
            Rule((session.Status is null or "Scheduled") && !session.ActualStartedAtUtc.HasValue,
                "SESSION_SUBSTITUTE_NOT_SCHEDULED",
                "Chỉ có thể gửi yêu cầu dạy thay cho buổi học chưa bắt đầu.", HttpStatusCode.Conflict);
            Rule(avail.StartTime > now, "SESSION_SUBSTITUTE_PAST_START",
                "Buổi học đã qua thời điểm bắt đầu, không thể gửi yêu cầu dạy thay.", HttpStatusCode.Conflict);
            Rule(!(avail.ChangeRequestedAt.HasValue && string.IsNullOrWhiteSpace(avail.ChangeResolution)),
                "SESSION_SUBSTITUTE_ALREADY_PENDING",
                "Buổi học này đang có yêu cầu dạy thay chờ Quản trị viên xử lý.", HttpStatusCode.Conflict);

            avail.ChangeRequestedAt = now;
            avail.ChangeRequestReason = reason;
            avail.ChangeResolution = null;
            avail.ModifiedDate = now;
            await uow.SaveChangesAsync(token);

            var mentorName = avail.Mentor is null
                ? "Giáo viên"
                : $"{avail.Mentor.FirstName} {avail.Mentor.LastName}".Trim();
            var slotLabel = FormatVnSlotLabel(avail.StartTime, avail.EndTime);
            var adminIds = await uow.UserAccounts.Query()
                .Where(u => u.Role == Role.Admin && !u.IsDeleted)
                .Select(u => u.Id)
                .ToListAsync(token);

            QueueNotifications(
                $"session-substitute-request:{session.Id}:{now.Ticks}",
                "StudyCohortSession",
                session.Id.ToString(),
                adminIds.Select(id => (
                    id,
                    "Yêu cầu dạy thay buổi học",
                    $"{mentorName} báo bận buổi {session.Number} ({slotLabel}) của {NotificationDisplayNormalizer.ClassSubject(cohort.Name, lowercasePrefix: true)}. Lý do: {reason}",
                    "SessionSubstituteRequested",
                    (string?)"/admin/cohorts/create?tab=substitutes")));

            await uow.SaveChangesAsync(token);

            payload = new
            {
                CohortId = cohort.Id,
                CohortName = cohort.Name,
                SessionId = session.Id,
                SessionNumber = session.Number,
                AvailabilityId = avail.Id,
                Status = "Pending",
                Reason = reason,
                RequestedAtUtc = AsUtc(now),
            };
        }, ct);

        return payload;
    });

    public Task<ApiResponse<object>> SessionSubstituteRequestsAsync(string? status, CancellationToken ct) => Run(async () =>
    {
        Rule(Actor.Role is Role.Admin or Role.Mentor, "SESSION_SUBSTITUTE_FORBIDDEN",
            "Bạn không có quyền xem danh sách yêu cầu dạy thay.", HttpStatusCode.Forbidden);

        var normalizedFilter = string.IsNullOrWhiteSpace(status) || string.Equals(status.Trim(), "ALL", StringComparison.OrdinalIgnoreCase)
            ? null
            : status.Trim();

        var cohorts = await uow.StudyCohorts.Query().AsNoTracking()
            .Include(x => x.Mentor)
            .Include(x => x.Sessions).ThenInclude(s => s.Availability).ThenInclude(a => a.Mentor)
            .Include(x => x.Enrollments)
            .AsSplitQuery()
            .Where(x => x.Status != "Draft"
                && x.Sessions.Any(s => s.Availability != null
                    && !s.Availability.IsDeleted
                    && s.Availability.ChangeRequestedAt != null))
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        var items = new List<object>();

        foreach (var cohort in cohorts)
        {
            var enrolledCount = cohort.Enrollments.Count(c =>
                c.PaymentStatus is "Paid" or "PartiallyRefunded"
                && c.Status is "Ready" or "Active" or "Completed");

            foreach (var session in cohort.Sessions.OrderBy(s => s.Number))
            {
                var avail = session.Availability;
                if (avail is null || avail.IsDeleted || !avail.ChangeRequestedAt.HasValue)
                    continue;

                var requestStatus = ResolveSubstituteStatus(avail);
                if (requestStatus is null)
                    continue;

                if (Actor.Role == Role.Mentor && cohort.MentorId != Actor.Id && avail.MentorId != Actor.Id)
                    continue;

                if (normalizedFilter is not null
                    && !string.Equals(requestStatus, normalizedFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                var currentMentorName = avail.Mentor is null
                    ? $"{cohort.Mentor.FirstName} {cohort.Mentor.LastName}".Trim()
                    : $"{avail.Mentor.FirstName} {avail.Mentor.LastName}".Trim();

                items.Add(new
                {
                    CohortId = cohort.Id,
                    CohortName = cohort.Name,
                    cohort.Level,
                    CohortStatus = cohort.Status,
                    SessionId = session.Id,
                    SessionNumber = session.Number,
                    SessionStatus = session.Status ?? "Scheduled",
                    AvailabilityId = avail.Id,
                    StartTimeUtc = AsUtc(avail.StartTime),
                    EndTimeUtc = AsUtc(avail.EndTime),
                    PrimaryMentorId = cohort.MentorId,
                    PrimaryMentorName = $"{cohort.Mentor.FirstName} {cohort.Mentor.LastName}".Trim(),
                    PrimaryMentorAvatarUrl = cohort.Mentor.AvatarUrl,
                    CurrentMentorId = avail.MentorId,
                    CurrentMentorName = currentMentorName,
                    CurrentMentorAvatarUrl = avail.Mentor?.AvatarUrl ?? cohort.Mentor.AvatarUrl,
                    IsSubstituted = avail.MentorId != cohort.MentorId,
                    Status = requestStatus,
                    Reason = avail.ChangeRequestReason,
                    RequestedAtUtc = AsUtc(avail.ChangeRequestedAt),
                    Resolution = avail.ChangeResolution,
                    EnrolledCount = enrolledCount,
                    IsPastStart = avail.StartTime <= now,
                    CanAssign = Actor.Role == Role.Admin
                        && StudyCohortStatuses.IsActiveOperational(cohort.Status)
                        && (session.Status is null or "Scheduled")
                        && !session.ActualStartedAtUtc.HasValue
                        && avail.StartTime > now
                        && requestStatus == "Pending",
                });
            }
        }

        // Sắp xếp: Pending lên đầu (sắp tới trước), sau đó mới nhất xuống dưới.
        return (object)items
            .OrderBy(x =>
            {
                var st = (string)x.GetType().GetProperty("Status")!.GetValue(x)!;
                return st == "Pending" ? 0 : st == "Assigned" ? 1 : 2;
            })
            .ThenByDescending(x => (DateTime?)x.GetType().GetProperty("RequestedAtUtc")!.GetValue(x))
            .ToList();
    });

    public Task<ApiResponse<object>> SessionSubstituteCandidatesAsync(
        int cohortId, int sessionId, CancellationToken ct) => Run(async () =>
    {
        Admin();

        var cohort = await uow.StudyCohorts.Query().AsNoTracking()
            .Include(x => x.Mentor)
            .Include(x => x.Sessions).ThenInclude(s => s.Availability).ThenInclude(a => a.Mentor)
            .AsSplitQuery()
            .SingleOrDefaultAsync(x => x.Id == cohortId, ct);

        Rule(cohort is not null, "SESSION_SUBSTITUTE_COHORT_NOT_FOUND",
            "Không tìm thấy lớp học.", HttpStatusCode.NotFound);

        var session = cohort!.Sessions.FirstOrDefault(s => s.Id == sessionId);
        Rule(session?.Availability is not null
                && !session.Availability.IsDeleted
                && session.Availability.IsApproved
                && session.Availability.RejectedAt is null,
            "SESSION_SUBSTITUTE_SESSION_NOT_FOUND",
            "Không tìm thấy buổi học hợp lệ trong lớp.", HttpStatusCode.NotFound);

        var avail = session!.Availability;
        var nowUtc = DateTime.UtcNow;
        var policy = await CurrentPolicyAsync(ct);

        var mentors = await uow.UserAccounts.Query().AsNoTracking()
            .Include(x => x.MentorProfile)
            .Where(x => x.Role == Role.Mentor
                && !x.IsDeleted
                && x.Id != avail.MentorId
                && x.MentorProfile != null
                && x.MentorProfile.VerificationStatus == MentorVerificationStatus.Approved)
            .OrderBy(x => x.Id)
            .ToListAsync(ct);

        var mentorIds = mentors.Select(m => m.Id).ToList();

        var activeCohortCounts = mentorIds.Count == 0
            ? new Dictionary<int, int>()
            : await uow.StudyCohorts.Query().AsNoTracking()
                .Where(g => (g.Status == StudyCohortStatuses.Published || g.Status == StudyCohortStatuses.Teaching)
                    && mentorIds.Contains(g.MentorId)
                    && g.Sessions.Any(s => !s.Availability.IsDeleted && s.Availability.EndTime > nowUtc))
                .GroupBy(g => g.MentorId)
                .Select(g => new { MentorId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.MentorId, x => x.Count, ct);

        var allQualRows = mentorIds.Count == 0 || uow.MentorTeachingQualifications is null
            ? []
            : await uow.MentorTeachingQualifications.Query().AsNoTracking()
                .Include(q => q.CertificateLevel)
                .Where(q => mentorIds.Contains(q.MentorUserId))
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

        var conflictOptions = new TeachingConflictOptions
        {
            ExcludeCohortId = cohort.Id,
            RestMinutes = policy.Version == 0 ? null : policy.RestMinutes,
            IncludeOwnIntervals = false,
        };
        var targetInterval = new List<ProposedTeachingInterval>
        {
            new(avail.StartTime, avail.EndTime, session.Number),
        };

        var candidates = new List<(bool Selectable, int ActiveCount, string Name, object Payload)>();

        foreach (var mentor in mentors)
        {
            var directCodes = activeQualificationsByMentor.GetValueOrDefault(mentor.Id) ?? [];
            var revokedCodes = revokedQualificationsByMentor.GetValueOrDefault(mentor.Id) ?? [];
            var isQualified = CanMentorTeachLevelGoverned(
                directCodes, revokedCodes, mentor.MentorProfile?.JlptLevel, cohort.Level);

            var teachingLevels = new[] { "N5", "N4", "N3", "N2" }
                .Where(code => CanMentorTeachLevelGoverned(directCodes, revokedCodes, mentor.MentorProfile?.JlptLevel, code))
                .ToList();

            var fullName = $"{mentor.FirstName} {mentor.LastName}".Trim();
            var activeCount = activeCohortCounts.GetValueOrDefault(mentor.Id, 0);

            if (!isQualified)
            {
                candidates.Add((false, activeCount, fullName, new
                {
                    MentorId = mentor.Id,
                    Name = fullName,
                    AvatarUrl = mentor.AvatarUrl,
                    JlptLevel = mentor.MentorProfile?.JlptLevel,
                    TeachingLevels = teachingLevels,
                    ActiveCohortCount = activeCount,
                    IsQualified = false,
                    IsAvailable = false,
                    Selectable = false,
                    StatusLabel = $"Chưa đủ cấp độ {cohort.Level}",
                    Tone = "neutral",
                    ConflictMessage = (string?)null,
                }));
                continue;
            }

            var report = await TeachingConflicts.CheckAsync(mentor.Id, targetInterval, conflictOptions, ct);
            var isFree = report.IsValid;
            candidates.Add((isFree, activeCount, fullName, new
            {
                MentorId = mentor.Id,
                Name = fullName,
                AvatarUrl = mentor.AvatarUrl,
                JlptLevel = mentor.MentorProfile?.JlptLevel,
                TeachingLevels = teachingLevels,
                ActiveCohortCount = activeCount,
                IsQualified = true,
                IsAvailable = isFree,
                Selectable = isFree,
                StatusLabel = isFree ? "Trống lịch khung giờ này" : "Trùng lịch dạy",
                Tone = isFree ? "success" : "warning",
                ConflictMessage = isFree ? null : report.Conflicts.FirstOrDefault()?.Message,
            }));
        }

        var orderedCandidates = candidates
            .OrderByDescending(c => c.Selectable)
            .ThenBy(c => c.ActiveCount)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => c.Payload)
            .ToList();

        var currentMentorName = avail.Mentor is null
            ? $"{cohort.Mentor.FirstName} {cohort.Mentor.LastName}".Trim()
            : $"{avail.Mentor.FirstName} {avail.Mentor.LastName}".Trim();

        return (object)new
        {
            CohortId = cohort.Id,
            CohortName = cohort.Name,
            cohort.Level,
            SessionId = session.Id,
            SessionNumber = session.Number,
            StartTimeUtc = AsUtc(avail.StartTime),
            EndTimeUtc = AsUtc(avail.EndTime),
            CurrentMentorId = avail.MentorId,
            CurrentMentorName = currentMentorName,
            RequestReason = avail.ChangeRequestReason,
            AvailableCount = candidates.Count(c => c.Selectable),
            TotalCount = orderedCandidates.Count,
            Candidates = orderedCandidates,
        };
    });

    public Task<ApiResponse<object>> AssignSessionSubstituteAsync(
        int cohortId, int sessionId, AssignSessionSubstituteRequest request, CancellationToken ct) => Run(async () =>
    {
        Admin();
        Rule(request.SubstituteMentorId > 0, "SESSION_SUBSTITUTE_MENTOR_REQUIRED",
            "Vui lòng chọn Giáo viên dạy thay.");

        var note = request.Note?.Trim();
        Rule(string.IsNullOrEmpty(note) || note.Length <= 400, "SESSION_SUBSTITUTE_NOTE_TOO_LONG",
            "Ghi chú tối đa 400 ký tự.");

        object payload = new { };
        await uow.ExecuteInTransactionAsync(async token =>
        {
            await uow.StudyCourses.LockCohortAsync(cohortId, token);

            var cohort = await uow.StudyCohorts.Query()
                .Include(x => x.Mentor)
                .Include(x => x.Sessions).ThenInclude(s => s.Availability).ThenInclude(a => a.Mentor)
                .AsSplitQuery()
                .SingleOrDefaultAsync(x => x.Id == cohortId, token);

            Rule(cohort is not null, "SESSION_SUBSTITUTE_COHORT_NOT_FOUND",
                "Không tìm thấy lớp học.", HttpStatusCode.NotFound);
            Rule(StudyCohortStatuses.IsActiveOperational(cohort!.Status),
                "SESSION_SUBSTITUTE_COHORT_NOT_ACTIVE",
                "Chỉ có thể bố trí dạy thay cho lớp đang hoạt động.", HttpStatusCode.Conflict);

            var session = cohort.Sessions.FirstOrDefault(s => s.Id == sessionId);
            Rule(session?.Availability is not null
                    && !session.Availability.IsDeleted
                    && session.Availability.IsApproved
                    && session.Availability.RejectedAt is null,
                "SESSION_SUBSTITUTE_SESSION_NOT_FOUND",
                "Không tìm thấy buổi học hợp lệ trong lớp.", HttpStatusCode.NotFound);

            var old = session!.Availability;
            var previousMentorId = old.MentorId;
            Rule(previousMentorId != request.SubstituteMentorId, "SESSION_SUBSTITUTE_SAME_MENTOR",
                "Giáo viên dạy thay phải khác Giáo viên hiện tại của buổi học.");

            var now = DateTime.UtcNow;
            Rule((session.Status is null or "Scheduled") && !session.ActualStartedAtUtc.HasValue,
                "SESSION_SUBSTITUTE_NOT_SCHEDULED",
                "Buổi học đã bắt đầu hoặc kết thúc, không thể phân công dạy thay.", HttpStatusCode.Conflict);
            Rule(old.StartTime > now, "SESSION_SUBSTITUTE_PAST_START",
                "Buổi học đã qua thời điểm bắt đầu, không thể phân công dạy thay.", HttpStatusCode.Conflict);

            // Khóa lịch của cả 2 Giáo viên để tránh trùng lịch đồng thời.
            await uow.StudyCourses.LockScheduleAsync(request.SubstituteMentorId, previousMentorId, token);

            var substituteMentor = await uow.UserAccounts.Query()
                .Include(u => u.MentorProfile)
                .SingleOrDefaultAsync(u => u.Id == request.SubstituteMentorId && u.Role == Role.Mentor && !u.IsDeleted, token);
            Rule(substituteMentor?.MentorProfile?.VerificationStatus == MentorVerificationStatus.Approved,
                "SESSION_SUBSTITUTE_MENTOR_NOT_ELIGIBLE",
                "Giáo viên dạy thay chưa được phê duyệt hồ sơ hoặc không còn hoạt động.");

            Rule(await QualifiedForCohortAsync(request.SubstituteMentorId, cohort.Level, token),
                "SESSION_SUBSTITUTE_LEVEL_NOT_QUALIFIED",
                $"Giáo viên dạy thay chưa đủ cấp độ giảng dạy {cohort.Level}.");

            var policy = await CurrentPolicyAsync(token);
            var report = await TeachingConflicts.CheckAsync(
                request.SubstituteMentorId,
                [new ProposedTeachingInterval(old.StartTime, old.EndTime, session.Number)],
                new TeachingConflictOptions
                {
                    ExcludeCohortId = cohort.Id,
                    RestMinutes = policy.Version == 0 ? null : policy.RestMinutes,
                    IncludeOwnIntervals = false,
                },
                token);
            Rule(report.IsValid, "SESSION_SUBSTITUTE_SCHEDULE_CONFLICT",
                report.IsValid
                    ? string.Empty
                    : $"Giáo viên dạy thay bị trùng lịch hoặc không đủ thời gian nghỉ: {report.Conflicts[0].Message}",
                HttpStatusCode.Conflict);

            var subName = $"{substituteMentor!.FirstName} {substituteMentor.LastName}".Trim();
            var prevName = old.Mentor is null
                ? $"{cohort.Mentor.FirstName} {cohort.Mentor.LastName}".Trim()
                : $"{old.Mentor.FirstName} {old.Mentor.LastName}".Trim();
            var noteSuffix = string.IsNullOrWhiteSpace(note) ? string.Empty : $" — {note}";

            var replacement = new MentorAvailability
            {
                MentorId = request.SubstituteMentorId,
                StartTime = old.StartTime,
                EndTime = old.EndTime,
                RoomId = Guid.NewGuid(),
                AttendanceTrackingEnabled = old.AttendanceTrackingEnabled,
                MaxLearners = old.MaxLearners,
                BookedCount = 0,
                IsApproved = true,
                AdminName = "Quản trị viên (phân công dạy thay 1 buổi)",
                PublishedAt = now,
                GroupPolicyId = old.GroupPolicyId,
                PolicyVersion = old.PolicyVersion,
                SessionMinutesSnapshot = old.SessionMinutesSnapshot,
                RestMinutesSnapshot = old.RestMinutesSnapshot,
                LocalBusinessDate = old.LocalBusinessDate,
                MentorScheduleRuleId = old.MentorScheduleRuleId,
                GenerationKey = old.GenerationKey is null ? null : $"session-substitute:{old.Id}:{request.SubstituteMentorId}:{now.Ticks}",
                ChangeRequestedAt = old.ChangeRequestedAt ?? now,
                ChangeRequestReason = old.ChangeRequestReason ?? (string.IsNullOrWhiteSpace(note)
                    ? "Điều phối Giáo viên dạy thay 1 buổi học."
                    : note),
                ChangeResolution = $"{SubstituteAssignedPrefix} {subName} thay {prevName}{noteSuffix}",
                CreatedDate = now,
            };

            old.IsDeleted = true;
            old.ModifiedDate = now;
            old.ChangeResolution = $"Đã chuyển buổi {session.Number} lớp {cohort.Name} cho Giáo viên dạy thay {subName}.";

            session.Availability = replacement;

            var enrollments = await uow.StudyCourses.Query()
                .Include(c => c.Sessions)
                .Include(c => c.Audit)
                .Where(c => c.CohortId == cohort.Id)
                .ToListAsync(token);

            foreach (var enrollment in enrollments.Where(c =>
                c.Status is "Active" or "Ready" or "PendingPayment"))
            {
                var updatedAny = false;
                foreach (var learnerSession in enrollment.Sessions.Where(ls =>
                    ls.AvailabilityId == old.Id && ls.Status == "Scheduled"))
                {
                    learnerSession.Availability = replacement;
                    learnerSession.MeetingUrl = $"/meeting-room/{replacement.RoomId}";
                    updatedAny = true;
                }

                if (updatedAny)
                {
                    Audit(enrollment, "SessionSubstituteAssigned",
                        $"Buổi {session.Number} được phân công Giáo viên dạy thay {subName} (thay {prevName}){noteSuffix}.");
                }
            }

            // Giữ nguyên cohort.MentorId (GV chính vẫn dạy các buổi còn lại); chỉ tăng Revision.
            cohort.Revision++;
            await uow.SaveChangesAsync(token);

            var slotLabel = FormatVnSlotLabel(replacement.StartTime, replacement.EndTime);
            var activeLearnerIds = enrollments
                .Where(c => c.Status is "Active" or "Ready" && c.PaymentStatus is "Paid" or "PartiallyRefunded")
                .Select(c => c.LearnerId)
                .Distinct()
                .ToList();

            var notifications = activeLearnerIds
                .Select(id => (
                    id,
                    "Thay đổi Giáo viên cho một buổi học",
                    $"Buổi {session.Number} ({slotLabel}) của {NotificationDisplayNormalizer.ClassSubject(cohort.Name, lowercasePrefix: true)} sẽ do Giáo viên {subName} dạy thay. Lịch học giữ nguyên.",
                    "SessionSubstituteAssigned",
                    (string?)"/my-courses"))
                .Append((
                    request.SubstituteMentorId,
                    "Bạn được phân công dạy thay buổi học",
                    $"Bạn được phân công dạy thay buổi {session.Number} ({slotLabel}) của {NotificationDisplayNormalizer.ClassSubject(cohort.Name, lowercasePrefix: true)} thay cho {prevName}.",
                    "SessionSubstituteAssigned",
                    (string?)$"/mentor/cohorts/{cohort.Id}?section=schedule"))
                .Append((
                    previousMentorId,
                    "Đã bố trí Giáo viên dạy thay",
                    $"Quản trị viên đã bố trí Giáo viên {subName} dạy thay buổi {session.Number} ({slotLabel}) của {NotificationDisplayNormalizer.ClassSubject(cohort.Name, lowercasePrefix: true)}.",
                    "SessionSubstituteAssigned",
                    (string?)$"/mentor/cohorts/{cohort.Id}?section=schedule"));

            QueueNotifications(
                $"session-substitute-assign:{session.Id}:{replacement.Id}",
                "StudyCohortSession",
                session.Id.ToString(),
                notifications);

            await uow.SaveChangesAsync(token);

            payload = new
            {
                CohortId = cohort.Id,
                CohortName = cohort.Name,
                SessionId = session.Id,
                SessionNumber = session.Number,
                NewAvailabilityId = replacement.Id,
                RoomId = replacement.RoomId,
                PreviousMentorId = previousMentorId,
                PreviousMentorName = prevName,
                SubstituteMentorId = request.SubstituteMentorId,
                SubstituteMentorName = subName,
                Status = "Assigned",
                Resolution = replacement.ChangeResolution,
                CohortRevision = cohort.Revision,
            };
        }, ct);

        return payload;
    });

    public Task<ApiResponse<object>> RejectSessionSubstituteAsync(
        int cohortId, int sessionId, RejectSessionSubstituteRequest request, CancellationToken ct) => Run(async () =>
    {
        Admin();
        var reason = request.Reason?.Trim() ?? string.Empty;
        Rule(reason.Length is >= 5 and <= 500, "SESSION_SUBSTITUTE_REJECT_REASON_REQUIRED",
            "Vui lòng nhập lý do từ chối từ 5 đến 500 ký tự.");

        object payload = new { };
        await uow.ExecuteInTransactionAsync(async token =>
        {
            await uow.StudyCourses.LockCohortAsync(cohortId, token);

            var cohort = await uow.StudyCohorts.Query()
                .Include(x => x.Sessions).ThenInclude(s => s.Availability)
                .AsSplitQuery()
                .SingleOrDefaultAsync(x => x.Id == cohortId, token);

            Rule(cohort is not null, "SESSION_SUBSTITUTE_COHORT_NOT_FOUND",
                "Không tìm thấy lớp học.", HttpStatusCode.NotFound);

            var session = cohort!.Sessions.FirstOrDefault(s => s.Id == sessionId);
            Rule(session?.Availability is not null && !session.Availability.IsDeleted,
                "SESSION_SUBSTITUTE_SESSION_NOT_FOUND",
                "Không tìm thấy buổi học hợp lệ trong lớp.", HttpStatusCode.NotFound);

            var avail = session!.Availability;
            Rule(avail.ChangeRequestedAt.HasValue && string.IsNullOrWhiteSpace(avail.ChangeResolution),
                "SESSION_SUBSTITUTE_NOT_PENDING",
                "Buổi học này không có yêu cầu dạy thay đang chờ xử lý.", HttpStatusCode.Conflict);

            var now = DateTime.UtcNow;
            avail.ChangeResolution = $"{SubstituteRejectedPrefix} {reason}";
            avail.ModifiedDate = now;
            await uow.SaveChangesAsync(token);

            var slotLabel = FormatVnSlotLabel(avail.StartTime, avail.EndTime);
            QueueNotifications(
                $"session-substitute-reject:{session.Id}:{now.Ticks}",
                "StudyCohortSession",
                session.Id.ToString(),
                [(
                    avail.MentorId,
                    "Yêu cầu dạy thay bị từ chối",
                    $"Yêu cầu xin dạy thay buổi {session.Number} ({slotLabel}) của {NotificationDisplayNormalizer.ClassSubject(cohort.Name, lowercasePrefix: true)} không được duyệt. Lý do: {reason}",
                    "SessionSubstituteRejected",
                    (string?)$"/mentor/cohorts/{cohort.Id}?section=schedule")]);

            await uow.SaveChangesAsync(token);

            payload = new
            {
                CohortId = cohort.Id,
                SessionId = session.Id,
                SessionNumber = session.Number,
                Status = "Rejected",
                Resolution = avail.ChangeResolution,
            };
        }, ct);

        return payload;
    });
}
