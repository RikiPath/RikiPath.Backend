using System.Net;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.StudyCourses;
using RikiPath.Application.Responses;
using RikiPath.Domain;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;
using RikiPath.Domain.MentorScheduling;

namespace RikiPath.Application.Services;

public sealed partial class StudyCourseService
{
    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private static DateTime? AsUtc(DateTime? value)
        => value.HasValue ? AsUtc(value.Value) : null;

    private static object InvitationView(StudyCohortMentorInvitation x, bool includeTuition = false) => new
    {
        x.Id, x.CohortId, CohortName = x.Cohort.Name, CohortStatus = x.Cohort.Status,
        x.Cohort.Level, x.Cohort.SkillFocus, x.Cohort.Capacity, x.Cohort.CourseDurationWeeks, CohortRevision = x.Cohort.Revision,
        Price = includeTuition ? x.Cohort.TotalTuitionSnapshot : null,
        x.MentorId, MentorName = $"{x.Mentor.FirstName} {x.Mentor.LastName}".Trim(),
        MentorAvatarUrl = x.Mentor.AvatarUrl,
        x.AssignedByAdminId, x.Status, x.DeclineReason, x.ChangeReason, x.AssignmentReason,
        x.FromSessionNumber, x.CohortRevisionAtInvite,
        CreatedAtUtc = AsUtc(x.CreatedAtUtc), RespondedAtUtc = AsUtc(x.RespondedAtUtc), x.Revision,
        Sessions = x.Cohort.Sessions.Where(s => !x.FromSessionNumber.HasValue || s.Number >= x.FromSessionNumber.Value)
            .OrderBy(s => s.Number).Select(s => new
        {
            s.Number, StartsAtUtc = AsUtc(s.Availability.StartTime), EndsAtUtc = AsUtc(s.Availability.EndTime)
        }).ToList()
    };

    private IQueryable<StudyCohortMentorInvitation> InvitationDetails => uow.StudyCohortMentorInvitations.Query()
        .Include(x => x.Cohort).ThenInclude(c => c.Sessions).ThenInclude(s => s.Availability)
        .Include(x => x.Mentor).AsSplitQuery();

    private static bool MatchesCreationRequest(StudyCohortMentorInvitation existing, CreateAdminCohortRequest request, string name)
    {
        if (existing.AssignmentReason is not null || existing.MentorId != request.MentorId
            || !string.Equals(existing.Cohort.Level, request.Level?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)
            || existing.Cohort.Name != name
            || !string.Equals(existing.Cohort.SkillFocus, CohortSkillFocuses.Normalize(request.SkillFocus) ?? CohortSkillFocuses.Jlpt, StringComparison.OrdinalIgnoreCase)
            || existing.Cohort.Capacity != request.Capacity || existing.Cohort.TotalTuitionSnapshot != request.Price
            || existing.Cohort.CourseDurationWeeks != request.CourseDurationWeeks
            || request.Sessions is not { Count: > 0 } || existing.Cohort.Sessions.Count != request.Sessions.Count)
            return false;
        var requested = request.Sessions.OrderBy(x => x.StartsAtUtc).ToList();
        var stored = existing.Cohort.Sessions.OrderBy(x => x.Number).ToList();
        return stored.Zip(requested).All(pair => pair.First.Availability.StartTime == pair.Second.StartsAtUtc
            && pair.First.Availability.EndTime == pair.Second.EndsAtUtc)
            && existing.Cohort.EnrollmentClosesAtUtc ==
                (request.EnrollmentClosesAtUtc ?? requested[0].StartsAtUtc);
    }

    private async Task<(string Level, List<AdminCohortSessionTime> Sessions, MentorGroupPolicy Policy)>
        ValidateAdminCohortScheduleAsync(string? requestedLevel, int capacity, decimal price, int durationWeeks,
            IReadOnlyList<AdminCohortSessionTime>? sessions, CancellationToken ct,
            bool enforcePolicySessionDuration = true)
    {
        Rule(sessions is { Count: > 0 and <= 500 }, "COHORT_SESSIONS_REQUIRED",
            "Nhập từ 1 đến 500 buổi học.");
        var requestedUpper = requestedLevel?.Trim().ToUpperInvariant() ?? "";
        var matchedLevelCode = string.IsNullOrWhiteSpace(requestedUpper)
            ? null
            : await uow.CertificateLevels.Query().AsNoTracking()
                .Where(x => x.Code.ToUpper() == requestedUpper
                    && !x.IsDeleted && !x.CertificateType.IsDeleted && x.CertificateType.IsActive)
                .Select(x => x.Code)
                .FirstOrDefaultAsync(ct);
        Rule(!string.IsNullOrWhiteSpace(matchedLevelCode),
            "COHORT_LEVEL_INVALID", "Chọn cấp độ lớp đang hoạt động.");
        var level = matchedLevelCode!;
        if (durationWeeks > 0)
        {
            Rule(durationWeeks <= 52, "COHORT_DURATION_INVALID", "Thời gian lớp phải từ 1 đến 52 tuần.");
            Rule(price > 0 && price == decimal.Truncate(price) && price <= int.MaxValue,
                "COHORT_PRICE_INVALID", "Học phí lớp phải là số VND dương trong giới hạn thanh toán.");
        }
        var policy = await CurrentPolicyAsync(ct);
        var ordered = sessions!.OrderBy(x => x.StartsAtUtc).ToList();
        var now = DateTime.UtcNow;
        Rule(ordered.All(s => s.StartsAtUtc.Kind == DateTimeKind.Utc && s.EndsAtUtc.Kind == DateTimeKind.Utc
            && s.StartsAtUtc > now && s.EndsAtUtc > s.StartsAtUtc
            && s.StartsAtUtc.AddHours(7).Date == s.EndsAtUtc.AddHours(7).Date
            && s.StartsAtUtc.TimeOfDay == ordered[0].StartsAtUtc.TimeOfDay
            && s.EndsAtUtc.TimeOfDay == ordered[0].EndsAtUtc.TimeOfDay),
            "COHORT_SESSION_TIME_INVALID", "Mọi buổi học phải diễn ra sau hiện tại, cùng giờ bắt đầu và kết thúc trong cùng một ngày.");
        if (enforcePolicySessionDuration)
        {
            Rule(ordered.All(s =>
            {
                var diff = s.EndsAtUtc - s.StartsAtUtc;
                return diff.TotalSeconds % 60 == 0
                    && MentorSlotPolicy.IsAllowedClassSessionMinutes((int)(diff.TotalSeconds / 60));
            }),
                "COHORT_SESSION_DURATION_INVALID",
                $"Thời lượng mỗi buổi học phải là số phút nguyên từ {MentorSlotPolicy.MinClassSessionMinutes} đến {MentorSlotPolicy.MaxClassSessionMinutes} phút.");
        }
        else
        {
            Rule(ordered.All(s => (s.EndsAtUtc - s.StartsAtUtc).TotalMinutes is >= MentorSlotPolicy.MinClassSessionMinutes and <= MentorSlotPolicy.MaxClassSessionMinutes),
                "COHORT_SESSION_TIME_INVALID",
                $"Thời lượng mỗi buổi học phải từ {MentorSlotPolicy.MinClassSessionMinutes} đến {MentorSlotPolicy.MaxClassSessionMinutes} phút.");
        }
        Rule(ordered.Zip(ordered.Skip(1)).All(pair => pair.First.EndsAtUtc <= pair.Second.StartsAtUtc),
            "COHORT_SESSION_OVERLAP", "Các buổi học không được trùng nhau.");
        if (durationWeeks > 0)
        {
            Rule(ordered.Count % durationWeeks == 0, "COHORT_WEEKLY_PATTERN_INVALID",
                "Lịch học phải lặp lại đủ số ngày trong mỗi tuần.");
            var perWeek = ordered.Count / durationWeeks;
            Rule(perWeek is >= 1 and <= 7 && ordered.Take(perWeek).Select(s => s.StartsAtUtc.DayOfWeek).Distinct().Count() == perWeek
                && ordered.Select((s, i) => (Session: s, Index: i)).All(x =>
                    x.Session.StartsAtUtc == ordered[x.Index % perWeek].StartsAtUtc.AddDays(7 * (x.Index / perWeek))
                    && x.Session.EndsAtUtc == ordered[x.Index % perWeek].EndsAtUtc.AddDays(7 * (x.Index / perWeek))),
                "COHORT_WEEKLY_PATTERN_INVALID", "Lịch học phải lặp đúng thứ và khung giờ trong từng tuần.");
            Rule(capacity >= 1 && capacity <= policy.MaxLearners,
                "COHORT_CAPACITY_INVALID", $"Sĩ số lớp phải từ 1 đến {policy.MaxLearners} học viên theo chính sách lớp học hiện hành.");
        }
        return (level, ordered, policy);
    }

    internal static bool CanMentorTeachLevelGoverned(
        IReadOnlyCollection<string> activeCodes,
        IReadOnlyCollection<string> revokedCodes,
        string? profileJlptLevel,
        string targetLevel)
    {
        if (string.IsNullOrWhiteSpace(targetLevel)) return false;

        // Quyền đã bị Admin thu hồi ở cấp độ này (và không có bản ghi active bù lại) -> từ chối tường minh.
        var hasActiveDirect = activeCodes.Any(c => string.Equals(c, targetLevel, StringComparison.OrdinalIgnoreCase));
        if (hasActiveDirect) return true;

        var isExplicitlyRevoked = revokedCodes.Any(c => string.Equals(c, targetLevel, StringComparison.OrdinalIgnoreCase));
        if (isExplicitlyRevoked) return false;

        var hasAnyQualificationRecord = activeCodes.Count > 0 || revokedCodes.Count > 0;
        if (hasAnyQualificationRecord)
        {
            // Khi GV đã được Admin quản lý qua MentorTeachingQualifications thì chỉ xét quyền đang active,
            // không cho MentorProfile.JlptLevel ghi đè ngược lại quyết định thu hồi của Admin.
            var highestActiveRank = activeCodes
                .Select(MentorSlotPolicy.GetEquivalentTeachingJlptRank)
                .DefaultIfEmpty(0)
                .Max();
            return MentorSlotPolicy.CanMentorTeachLevel(highestActiveRank, targetLevel);
        }

        // Fallback cho hồ sơ GV cũ chưa có dòng nào trong MentorTeachingQualifications.
        var fallbackRank = MentorSlotPolicy.GetJlptRank(profileJlptLevel);
        return MentorSlotPolicy.CanMentorTeachLevel(fallbackRank, targetLevel);
    }

    private async Task<bool> QualifiedForCohortAsync(int mentorId, string level, CancellationToken ct)
    {
        var mentor = await uow.UserAccounts.Query().AsNoTracking().Include(x => x.MentorProfile)
            .SingleOrDefaultAsync(x => x.Id == mentorId && x.Role == Role.Mentor && !x.IsDeleted, ct);
        if (mentor?.MentorProfile?.VerificationStatus != MentorVerificationStatus.Approved) return false;
        var allQuals = uow.MentorTeachingQualifications is null
            ? []
            : await uow.MentorTeachingQualifications.Query().AsNoTracking()
                .Where(x => x.MentorUserId == mentorId)
                .Select(x => new { x.CertificateLevel.Code, x.IsActive, x.RevokedAtUtc })
                .ToListAsync(ct);
        var activeCodes = allQuals
            .Where(x => x.IsActive && x.RevokedAtUtc == null)
            .Select(x => x.Code)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var revokedCodes = allQuals
            .Where(x => !x.IsActive || x.RevokedAtUtc != null)
            .Select(x => x.Code)
            .Where(c => !activeCodes.Contains(c, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return CanMentorTeachLevelGoverned(activeCodes, revokedCodes, mentor.MentorProfile.JlptLevel, level);
    }

    private async Task EnsureEligibleMentorAsync(int mentorId, string level,
        IReadOnlyList<AdminCohortSessionTime> sessions, int? excludeCohortId, CancellationToken ct)
    {
        Rule(await QualifiedForCohortAsync(mentorId, level, ct), "COHORT_MENTOR_NOT_QUALIFIED",
            "Mentor chưa được xác minh hoặc chưa đủ cấp độ để dạy lớp.");
        await EnsureNoTeachingConflictAsync(mentorId,
            sessions.Select((s, i) => new ProposedTeachingInterval(s.StartsAtUtc, s.EndsAtUtc, i + 1)).ToList(),
            new TeachingConflictOptions { ExcludeCohortId = excludeCohortId }, ct);
    }

    public Task<ApiResponse<object>> AdminCohortMentorCandidatesAsync(AdminCohortMentorCandidatesRequest r, CancellationToken ct)
        => Run(async () =>
        {
            Admin();
            var (level, sessions, _) = await ValidateAdminCohortScheduleAsync(
                r.Level, 0, 0, 0, r.Sessions, ct, enforcePolicySessionDuration: r.CohortId is null);
            var mentors = await uow.UserAccounts.Query().AsNoTracking().Include(x => x.MentorProfile)
                .Where(x => x.Role == Role.Mentor && !x.IsDeleted && x.MentorProfile != null
                    && x.MentorProfile.VerificationStatus == MentorVerificationStatus.Approved)
                .OrderBy(x => x.Id).ToListAsync(ct);
            var nowUtc = DateTime.UtcNow;
            var activeCohortCounts = await uow.StudyCohorts.Query().AsNoTracking()
                .Where(g => (g.Status == StudyCohortStatuses.Published || g.Status == StudyCohortStatuses.Teaching)
                    && g.Sessions.Any(s => !s.Availability.IsDeleted && s.Availability.EndTime > nowUtc))
                .GroupBy(g => g.MentorId)
                .Select(g => new { MentorId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.MentorId, x => x.Count, ct);
            var conflictOptions = r.CohortId is int excludeCohortId
                ? new TeachingConflictOptions { ExcludeCohortId = excludeCohortId }
                : null;
            var result = new List<object>();
            foreach (var mentor in mentors)
            {
                if (!await QualifiedForCohortAsync(mentor.Id, level, ct)) continue;
                var report = await TeachingConflicts.CheckAsync(mentor.Id,
                    sessions.Select((s, i) => new ProposedTeachingInterval(s.StartsAtUtc, s.EndsAtUtc, i + 1)).ToList(),
                    conflictOptions, ct);
                if (report.IsValid)
                    result.Add(new
                    {
                        MentorId = mentor.Id,
                        Name = $"{mentor.FirstName} {mentor.LastName}".Trim(),
                        Level = mentor.MentorProfile?.JlptLevel,
                        AvatarUrl = mentor.AvatarUrl,
                        ActiveCohortCount = activeCohortCounts.GetValueOrDefault(mentor.Id, 0),
                    });
            }
            return (object)result;
        });

    public Task<ApiResponse<object>> CreateAdminCohortAsync(CreateAdminCohortRequest r, CancellationToken ct,
        Func<int, CancellationToken, Task<string?>>? uploadPreparationZipBeforeCommit = null)
        => Run(async () =>
        {
            Admin();
            Rule(r.IdempotencyKey != Guid.Empty, "COHORT_IDEMPOTENCY_KEY_REQUIRED", "Thiếu mã chống gửi trùng.");
            Rule(r.CourseDurationWeeks is >= 1 and <= 52, "COHORT_DURATION_INVALID", "Thời gian lớp phải từ 1 đến 52 tuần.");
            var name = r.Name?.Trim() ?? "";
            Rule(name.Length is >= 3 and <= 200, "COHORT_NAME_INVALID", "Tên lớp phải từ 3 đến 200 ký tự.");
            var skillFocus = CohortSkillFocuses.Normalize(r.SkillFocus);
            Rule(skillFocus is not null, "COHORT_SKILL_FOCUS_INVALID", "Trọng tâm lớp học không hợp lệ.");
            var prior = await InvitationDetails.AsNoTracking()
                .SingleOrDefaultAsync(x => x.IdempotencyKey == r.IdempotencyKey, ct);
            if (prior is not null)
            {
                Rule(MatchesCreationRequest(prior, r, name), "COHORT_IDEMPOTENCY_KEY_REUSED",
                    "Mã chống gửi trùng đã dùng cho lịch/lớp khác.", HttpStatusCode.Conflict);
                return (object)new { prior.CohortId, InvitationId = prior.Id, prior.Status, Idempotent = true };
            }
            var (level, sessions, policy) = await ValidateAdminCohortScheduleAsync(r.Level, r.Capacity,
                r.Price, r.CourseDurationWeeks, r.Sessions, ct);
            List<CohortDraftMaterialTicket> draftTickets = [];
            if (r.PreparationDraftTokens is { Count: > 0 })
            {
                Rule(preparationMaterials is not null, "COHORT_PREPARATION_SERVICE_UNAVAILABLE",
                    "Dịch vụ tài liệu chuẩn bị chưa sẵn sàng.");
                var ok = preparationMaterials!.TryValidateDraftTokens(
                    r.PreparationDraftTokens, Actor.Id, out draftTickets, out var draftError);
                Rule(ok, "COHORT_PREPARATION_MATERIALS_INVALID",
                    draftError ?? "Danh sách tài liệu chuẩn bị chưa hợp lệ.");
            }
            var defaultCutoff = sessions[0].StartsAtUtc;
            Rule(!r.EnrollmentClosesAtUtc.HasValue || (r.EnrollmentClosesAtUtc.Value.Kind == DateTimeKind.Utc
                    && r.EnrollmentClosesAtUtc.Value > DateTime.UtcNow
                    && r.EnrollmentClosesAtUtc.Value <= defaultCutoff),
                "COHORT_ENROLLMENT_CUTOFF_INVALID", "Hạn đăng ký phải sau hiện tại và không muộn hơn buổi đầu tiên.");
            object result = new { };
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var existing = await InvitationDetails.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.IdempotencyKey == r.IdempotencyKey, token);
                if (existing is not null)
                {
                    Rule(MatchesCreationRequest(existing, r, name), "COHORT_IDEMPOTENCY_KEY_REUSED",
                        "Mã chống gửi trùng đã dùng cho lịch/lớp khác.", HttpStatusCode.Conflict);
                    result = new { existing.CohortId, InvitationId = existing.Id, existing.Status, Idempotent = true };
                    return;
                }
                await uow.StudyCourses.LockScheduleAsync(r.MentorId, r.MentorId, token);
                await EnsureEligibleMentorAsync(r.MentorId, level, sessions, null, token);
                var resolvedPackId = r.PreparationMaterialPackId;
                if (resolvedPackId.HasValue)
                {
                    var packExists = await uow.PreparationMaterialPacks.Query().AsNoTracking()
                        .AnyAsync(p => p.Id == resolvedPackId.Value, token);
                    Rule(packExists, "COHORT_PREPARATION_PACK_NOT_FOUND", "Không tìm thấy bộ tài liệu ZIP đã chọn.");
                }
                else
                {
                    var focusAliases = CohortSkillFocuses.MatchAliases(skillFocus);
                    var levelUpper = level.ToUpperInvariant();
                    resolvedPackId = await uow.PreparationMaterialPacks.Query().AsNoTracking()
                        .Where(p => p.Level.ToUpper() == levelUpper && focusAliases.Contains(p.SkillFocus.ToLower()))
                        .OrderByDescending(p => p.IsDefaultForTrack)
                        .ThenByDescending(p => p.Id)
                        .Select(p => (int?)p.Id)
                        .FirstOrDefaultAsync(token);
                    if (!resolvedPackId.HasValue && !string.Equals(skillFocus, CohortSkillFocuses.Jlpt, StringComparison.OrdinalIgnoreCase))
                    {
                        var jlptAliases = CohortSkillFocuses.MatchAliases(CohortSkillFocuses.Jlpt);
                        resolvedPackId = await uow.PreparationMaterialPacks.Query().AsNoTracking()
                            .Where(p => p.Level.ToUpper() == levelUpper && jlptAliases.Contains(p.SkillFocus.ToLower()))
                            .OrderByDescending(p => p.IsDefaultForTrack)
                            .ThenByDescending(p => p.Id)
                            .Select(p => (int?)p.Id)
                            .FirstOrDefaultAsync(token);
                    }
                }
                var now = DateTime.UtcNow;
                var cohort = new StudyCohort
                {
                    Level = level, SkillFocus = skillFocus!, PreparationMaterialPackId = resolvedPackId, Name = name, MentorId = r.MentorId, Capacity = r.Capacity,
                    CapacitySnapshot = r.Capacity, StartsAt = sessions[0].StartsAtUtc,
                    EndsAt = sessions[^1].EndsAtUtc, Status = "Draft", Revision = 1,
                    GroupPolicyId = policy.Id == 0 ? null : policy.Id, PolicyVersionSnapshot = policy.Version,
                    CourseDurationWeeks = r.CourseDurationWeeks,
                    EnrollmentClosesAtUtc = r.EnrollmentClosesAtUtc ?? defaultCutoff,
                    TotalTuitionSnapshot = r.Price,
                    CreatedAtUtc = now
                };
                foreach (var (session, index) in sessions.Select((s, i) => (s, i)))
                {
                    cohort.Sessions.Add(new StudyCohortSession
                    {
                        Number = index + 1,
                        Availability = new MentorAvailability
                        {
                            MentorId = r.MentorId, StartTime = session.StartsAtUtc, EndTime = session.EndsAtUtc,
                            MaxLearners = r.Capacity, IsApproved = false, CreatedDate = now
                        }
                    });
                }
                await uow.StudyCohorts.AddAsync(cohort, token);
                await uow.SaveChangesAsync(token);
                if (draftTickets.Count > 0)
                {
                    var keys = draftTickets.Select(t => t.FileKey).ToList();
                    var alreadyClaimed = await uow.StudyCohortPreparationMaterials.Query()
                        .AnyAsync(m => keys.Contains(m.FileKey), token);
                    Rule(!alreadyClaimed, "COHORT_PREPARATION_MATERIAL_ALREADY_USED",
                        "Có tệp tài liệu đã được sử dụng cho lớp học khác. Vui lòng tải lên lại tệp.",
                        HttpStatusCode.Conflict);
                    foreach (var (ticket, idx) in draftTickets.Select((t, i) => (t, i)))
                    {
                        await uow.StudyCohortPreparationMaterials.AddAsync(new StudyCohortPreparationMaterial
                        {
                            CohortId = cohort.Id,
                            FileKey = ticket.FileKey,
                            StorageReference = ticket.StorageReference,
                            ObjectPath = ticket.ObjectPath,
                            FileName = ticket.FileName,
                            ContentType = ticket.ContentType,
                            SizeBytes = ticket.SizeBytes,
                            SortOrder = idx,
                            UploadedByUserId = Actor.Id,
                            CreatedAtUtc = now,
                            UpdatedAtUtc = now,
                        }, token);
                    }
                    await uow.SaveChangesAsync(token);
                }
                if (uploadPreparationZipBeforeCommit is not null)
                {
                    var uploadError = await uploadPreparationZipBeforeCommit(cohort.Id, token);
                    Rule(string.IsNullOrWhiteSpace(uploadError), "COHORT_PREPARATION_ZIP_UPLOAD_FAILED",
                        uploadError ?? "Không thể lưu tài liệu chuẩn bị cho lớp học.", HttpStatusCode.BadGateway);
                }
                var invitation = new StudyCohortMentorInvitation
                {
                    CohortId = cohort.Id, MentorId = r.MentorId, AssignedByAdminId = Actor.Id,
                    IdempotencyKey = r.IdempotencyKey, CohortRevisionAtInvite = cohort.Revision,
                    CreatedAtUtc = now
                };
                await uow.StudyCohortMentorInvitations.AddAsync(invitation, token);
                await uow.SaveChangesAsync(token);
                QueueNotifications($"cohort-mentor-invitation:{invitation.Id}", "StudyCohortMentorInvitation",
                    invitation.Id.ToString(),
                    [(r.MentorId, "Lời mời dạy lớp", $"Admin mời bạn dạy lớp {cohort.Name}. Hãy phản hồi lịch dạy.",
                        "CohortMentorInvitation", (string?)$"/mentor/cohort-invitations?invitationId={invitation.Id}")]);
                await uow.SaveChangesAsync(token);
                result = new { CohortId = cohort.Id, InvitationId = invitation.Id, Status = invitation.Status,
                    CohortStatus = cohort.Status, Idempotent = false };
            }, ct);
            await NotifyUsersCounterAsync([r.MentorId], "cohort_mentor_invitation_created", ct);
            return result;
        });

    public Task<ApiResponse<object>> CohortMentorInvitationsAsync(int? cohortId, CancellationToken ct)
        => Run(async () =>
        {
            Rule(Actor.Role is Role.Admin or Role.Mentor, "INVITATION_FORBIDDEN", "Không có quyền xem lời mời.", HttpStatusCode.Forbidden);
            var query = InvitationDetails.Where(x => Actor.Role == Role.Admin || x.MentorId == Actor.Id);
            if (cohortId.HasValue) query = query.Where(x => x.CohortId == cohortId.Value);
            var rows = await query.OrderByDescending(x => x.Id).Take(500).ToListAsync(ct);
            return (object)rows.Select(x => InvitationView(x, includeTuition: Actor.Role == Role.Admin)).ToList();
        });

    public Task<ApiResponse<object>> InviteCohortMentorAsync(int cohortId, InviteCohortMentorRequest r, CancellationToken ct)
        => Run(async () =>
        {
            Admin();
            Rule(r.IdempotencyKey != Guid.Empty, "INVITATION_IDEMPOTENCY_KEY_REQUIRED", "Thiếu mã chống gửi trùng.");
            var reason = r.Reason?.Trim() ?? "";
            Rule(reason.Length is >= 10 and <= 1000, "INVITATION_REASON_REQUIRED", "Nhập lý do phân công từ 10 đến 1000 ký tự.");
            object result = new { };
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var existing = await uow.StudyCohortMentorInvitations.Query().AsNoTracking()
                    .SingleOrDefaultAsync(x => x.IdempotencyKey == r.IdempotencyKey, token);
                if (existing is not null)
                {
                    Rule(existing.CohortId == cohortId && existing.MentorId == r.MentorId
                        && existing.AssignmentReason == reason
                        && existing.CohortRevisionAtInvite == r.ExpectedCohortRevision
                            + (existing.FromSessionNumber.HasValue ? 0 : 1)
                        && (!r.FromSessionNumber.HasValue || existing.FromSessionNumber == r.FromSessionNumber),
                        "INVITATION_IDEMPOTENCY_KEY_REUSED", "Mã chống gửi trùng đã dùng cho lời mời khác.", HttpStatusCode.Conflict);
                    result = new { InvitationId = existing.Id, existing.CohortId, existing.Status, Idempotent = true };
                    return;
                }
                await uow.StudyCourses.LockCohortAsync(cohortId, token);
                var cohort = await uow.StudyCohorts.Query()
                    .Include(x => x.Sessions).ThenInclude(x => x.Availability)
                    .SingleOrDefaultAsync(x => x.Id == cohortId, token);
                Rule(cohort is not null, "COHORT_NOT_FOUND", "Không tìm thấy lớp.", HttpStatusCode.NotFound);
                Rule(StudyCohortStatuses.IsOpenForAssignment(cohort!.Status), "COHORT_NOT_ACTIVE", "Lớp không còn nhận phân công.", HttpStatusCode.Conflict);
                Rule(cohort.Revision == r.ExpectedCohortRevision, "COHORT_STALE", "Lớp vừa thay đổi, hãy tải lại.", HttpStatusCode.Conflict);
                Rule(cohort.Sessions.Count > 0, "COHORT_NO_SESSIONS", "Lớp chưa có lịch học.", HttpStatusCode.Conflict);
                if (cohort.Status == "Draft")
                    Rule(cohort.Sessions.All(s => s.Availability.StartTime > DateTime.UtcNow),
                        "COHORT_ALREADY_STARTED", "Lịch lớp nháp đã bắt đầu; admin cần tạo lịch mới.", HttpStatusCode.Conflict);
                Rule(!await uow.StudyCohortMentorInvitations.Query().AnyAsync(x => x.CohortId == cohortId
                    && x.Status == StudyCohortMentorInvitation.Pending, token), "INVITATION_ALREADY_PENDING",
                    "Lớp đã có lời mời mentor đang chờ phản hồi.", HttpStatusCode.Conflict);
                Rule(r.MentorId != cohort.MentorId || cohort.Status == "Draft",
                    "INVITATION_SAME_MENTOR", "Chọn mentor khác mentor đang dạy.");
                if (cohort.Status == "Draft")
                    Rule(!await uow.StudyCohortMentorInvitations.Query().AnyAsync(x => x.CohortId == cohortId
                        && x.MentorId == r.MentorId && x.Status == StudyCohortMentorInvitation.Declined, token),
                        "MENTOR_ALREADY_DECLINED", "Mentor này đã từ chối lớp.", HttpStatusCode.Conflict);
                await uow.StudyCourses.LockScheduleAsync(r.MentorId, cohort.MentorId, token);
                var evaluation = StudyCohortStatuses.IsActiveOperational(cohort.Status)
                    ? await EvaluateReplacementAsync(cohortId, r.MentorId, r.FromSessionNumber, token)
                    : null;
                if (evaluation?.FirstFailure is { } failure)
                    throw new CourseRuleException(failure.Message, (HttpStatusCode)failure.Status, failure.Code);
                var affected = cohort.Status == "Draft"
                    ? cohort.Sessions.OrderBy(s => s.Number).ToList()
                    : evaluation!.Affected;
                Rule(affected.Count > 0, "INVITATION_NO_SESSIONS", "Không còn buổi để phân công.");
                var times = affected.Select(s => new AdminCohortSessionTime(AsUtc(s.Availability.StartTime), AsUtc(s.Availability.EndTime))).ToList();
                await EnsureEligibleMentorAsync(r.MentorId, cohort.Level, times, cohort.Id, token);
                if (cohort.Status == "Draft")
                {
                    foreach (var session in cohort.Sessions)
                    {
                        var old = session.Availability;
                        old.IsDeleted = true;
                        old.ModifiedDate = DateTime.UtcNow;
                        session.Availability = new MentorAvailability
                        {
                            MentorId = r.MentorId, StartTime = old.StartTime, EndTime = old.EndTime,
                            MaxLearners = old.MaxLearners, IsApproved = false, GroupPolicyId = old.GroupPolicyId,
                            PolicyVersion = old.PolicyVersion, SessionMinutesSnapshot = old.SessionMinutesSnapshot,
                            RestMinutesSnapshot = old.RestMinutesSnapshot, CreatedDate = DateTime.UtcNow
                        };
                    }
                    cohort.MentorId = r.MentorId;
                    cohort.Revision++;
                }
                var invitation = new StudyCohortMentorInvitation
                {
                    CohortId = cohort.Id, MentorId = r.MentorId, AssignedByAdminId = Actor.Id,
                    AssignmentReason = reason, FromSessionNumber = cohort.Status == "Draft" ? null : evaluation!.FromSessionNumber,
                    CohortRevisionAtInvite = cohort.Revision,
                    IdempotencyKey = r.IdempotencyKey
                };
                await uow.StudyCohortMentorInvitations.AddAsync(invitation, token);
                await uow.SaveChangesAsync(token);
                QueueNotifications($"cohort-mentor-invitation:{invitation.Id}", "StudyCohortMentorInvitation",
                    invitation.Id.ToString(),
                    [(r.MentorId, "Lời mời dạy lớp", $"Admin mời bạn dạy lớp {cohort.Name}. Hãy phản hồi lịch dạy.",
                        "CohortMentorInvitation", (string?)$"/mentor/cohort-invitations?invitationId={invitation.Id}")]);
                await uow.SaveChangesAsync(token);
                result = new { InvitationId = invitation.Id, cohort.Id, invitation.Status, CohortRevision = cohort.Revision,
                    Idempotent = false };
            }, ct);
            await NotifyUsersCounterAsync([r.MentorId], "cohort_mentor_invitation_created", ct);
            return result;
        });

    public Task<ApiResponse<object>> RequestCohortMentorChangeAsync(int cohortId,
        RequestCohortMentorChangeRequest r, CancellationToken ct) => Run(async () =>
    {
        Rule(Actor.Role == Role.Mentor, "MENTOR_CHANGE_FORBIDDEN", "Chỉ mentor phụ trách được yêu cầu đổi lịch.", HttpStatusCode.Forbidden);
        var reason = r.Reason?.Trim() ?? "";
        Rule(reason.Length is >= 3 and <= 1000, "MENTOR_CHANGE_REASON_REQUIRED", "Nhập lý do đổi lịch từ 3 đến 1000 ký tự.");
        object result = new { };
        await uow.ExecuteInTransactionAsync(async token =>
        {
            await uow.StudyCourses.LockCohortAsync(cohortId, token);
            var cohort = await uow.StudyCohorts.Query().SingleOrDefaultAsync(x => x.Id == cohortId, token);
            Rule(cohort is not null, "COHORT_NOT_FOUND", "Không tìm thấy lớp.", HttpStatusCode.NotFound);
            Rule(cohort!.MentorId == Actor.Id && StudyCohortStatuses.IsActiveOperational(cohort.Status), "MENTOR_CHANGE_FORBIDDEN",
                "Bạn không phụ trách lớp đang mở này.", HttpStatusCode.Forbidden);
            var invitation = await uow.StudyCohortMentorInvitations.Query()
                .Where(x => x.CohortId == cohortId && x.MentorId == Actor.Id
                    && (x.Status == StudyCohortMentorInvitation.Accepted
                        || x.Status == StudyCohortMentorInvitation.ChangeRequested))
                .OrderByDescending(x => x.Id).FirstOrDefaultAsync(token);
            if (invitation is null)
            {
                invitation = new StudyCohortMentorInvitation
                {
                    CohortId = cohortId, MentorId = Actor.Id, AssignedByAdminId = null,
                    Status = StudyCohortMentorInvitation.Accepted,
                    AssignmentReason = "Phân công lớp có trước quy trình xác nhận mentor.",
                    IdempotencyKey = Guid.NewGuid(), CohortRevisionAtInvite = cohort.Revision,
                    RespondedAtUtc = DateTime.UtcNow
                };
                await uow.StudyCohortMentorInvitations.AddAsync(invitation, token);
                await uow.SaveChangesAsync(token);
            }
            if (invitation.Status == StudyCohortMentorInvitation.ChangeRequested)
            {
                result = new { invitation.Id, invitation.Status, Idempotent = true }; return;
            }
            invitation.Status = StudyCohortMentorInvitation.ChangeRequested;
            invitation.ChangeReason = reason;
            invitation.Revision++;
            var admins = await uow.UserAccounts.Query().Where(x => x.Role == Role.Admin && !x.IsDeleted)
                .Select(x => x.Id).ToListAsync(token);
            QueueNotifications($"cohort-mentor-invitation:{invitation.Id}:change", "StudyCohortMentorInvitation",
                invitation.Id.ToString(), admins.Select(id => (id, "Mentor yêu cầu đổi lịch dạy",
                    $"Mentor xin đổi lịch lớp {cohort.Name}. Lý do: {reason}", "CohortMentorChange",
                    (string?)$"/admin/study-courses?cohortId={cohortId}&invitationId={invitation.Id}")));
            await uow.SaveChangesAsync(token);
            result = new { invitation.Id, invitation.Status, invitation.ChangeReason, Idempotent = false };
        }, ct);
        await NotifyAdminsCounterAsync("cohort_mentor_change_requested", ct);
        return result;
    });

    public Task<ApiResponse<object>> CancelCohortMentorInvitationAsync(int invitationId, CancellationToken ct)
        => Run(async () =>
        {
            Admin();
            object result = new { };
            var mentorIdToNotify = 0;
            await uow.ExecuteInTransactionAsync(async token =>
            {
                var header = await uow.StudyCohortMentorInvitations.Query().AsNoTracking()
                    .Where(x => x.Id == invitationId).Select(x => new { x.CohortId, x.MentorId }).SingleOrDefaultAsync(token);
                Rule(header is not null, "INVITATION_NOT_FOUND", "Không tìm thấy lời mời.", HttpStatusCode.NotFound);
                mentorIdToNotify = header!.MentorId;
                await uow.StudyCourses.LockCohortAsync(header!.CohortId, token);
                var invitation = await uow.StudyCohortMentorInvitations.Query()
                    .Include(x => x.Cohort).ThenInclude(x => x.Sessions).ThenInclude(x => x.Availability)
                    .SingleAsync(x => x.Id == invitationId, token);
                if (invitation.Status == StudyCohortMentorInvitation.Cancelled)
                { result = new { invitation.Id, invitation.Status, Idempotent = true }; return; }
                Rule(invitation.Status == StudyCohortMentorInvitation.Pending, "INVITATION_NOT_PENDING",
                    "Lời mời đã được xử lý.", HttpStatusCode.Conflict);
                invitation.Status = StudyCohortMentorInvitation.Cancelled;
                invitation.RespondedAtUtc = DateTime.UtcNow;
                invitation.Revision++;
                if (invitation.Cohort.Status == "Draft" && invitation.Cohort.MentorId == invitation.MentorId)
                {
                    foreach (var session in invitation.Cohort.Sessions)
                    {
                        session.Availability.IsDeleted = true;
                        session.Availability.ModifiedDate = DateTime.UtcNow;
                    }
                    invitation.Cohort.Revision++;
                }
                QueueNotifications($"cohort-mentor-invitation:{invitation.Id}:cancelled", "StudyCohortMentorInvitation",
                    invitation.Id.ToString(),
                    [(invitation.MentorId, "Lời mời dạy lớp đã hủy",
                        $"Lời mời dạy lớp {invitation.Cohort.Name} không còn hiệu lực.",
                        "CohortMentorInvitation", (string?)$"/mentor/cohort-invitations?invitationId={invitation.Id}")]);
                await uow.SaveChangesAsync(token);
                result = new { invitation.Id, invitation.Status, Idempotent = false };
            }, ct);
            await NotifyAdminsCounterAsync("cohort_mentor_invitation_cancelled", ct);
            await NotifyUsersCounterAsync([mentorIdToNotify], "cohort_mentor_invitation_cancelled", ct);
            return result;
        });

    public Task<ApiResponse<object>> ReplaceCohortMentorAsync(int cohortId, ReplaceCohortMentorRequest r, CancellationToken ct)
        => InviteCohortMentorAsync(cohortId,
            new InviteCohortMentorRequest(r.MentorId, r.Reason, r.IdempotencyKey,
                r.ExpectedCohortRevision, r.FromSessionNumber), ct);

    public async Task<ApiResponse<object>> AcceptCohortMentorInvitationAsync(int invitationId, CancellationToken ct)
    {
        if (Actor.Role != Role.Mentor)
            return ApiResponse<object>.Fail("Chỉ mentor được phản hồi lời mời.", HttpStatusCode.Forbidden);
        var invitation = await uow.StudyCohortMentorInvitations.Query().AsNoTracking()
            .Include(x => x.Cohort).SingleOrDefaultAsync(x => x.Id == invitationId, ct);
        if (invitation is null)
            return ApiResponse<object>.Fail("Không tìm thấy lời mời.", HttpStatusCode.NotFound);
        if (invitation.MentorId != Actor.Id)
            return ApiResponse<object>.Fail("Không phải lời mời của bạn.", HttpStatusCode.Forbidden);
        if (invitation.Status == StudyCohortMentorInvitation.Accepted)
            return ApiResponse<object>.Success(new { invitation.Id, invitation.Status, Idempotent = true });
        if (invitation.Status != StudyCohortMentorInvitation.Pending)
            return ApiResponse<object>.Fail("Lời mời đã được xử lý.", HttpStatusCode.Conflict);

        if (StudyCohortStatuses.IsActiveOperational(invitation.Cohort.Status))
        {
            var response = await CommitAcceptedMentorReplacementAsync(invitation.Id, invitation.CohortId,
                new ReplaceCohortMentorRequest(invitation.MentorId,
                    invitation.AssignmentReason ?? "Mentor nhận phân công lớp.", invitation.IdempotencyKey,
                    invitation.CohortRevisionAtInvite, invitation.FromSessionNumber),
                invitation.AssignedByAdminId ?? 0, ct);
            if (response.IsSuccess)
            {
                await NotifyAdminsCounterAsync("cohort_mentor_invitation_accepted", ct);
                await NotifyUsersCounterAsync([Actor.Id], "cohort_mentor_invitation_accepted", ct);
            }
            return response;
        }
        return await Run(async () =>
        {
            object result = new { };
            await uow.ExecuteInTransactionAsync(async token =>
            {
                await uow.StudyCourses.LockCohortAsync(invitation.CohortId, token);
                await uow.StudyCourses.LockScheduleAsync(Actor.Id, Actor.Id, token);
                var current = await uow.StudyCohortMentorInvitations.Query()
                    .Include(x => x.Cohort)
                    .Include(x => x.Cohort).ThenInclude(x => x.Sessions).ThenInclude(x => x.Availability)
                    .AsSplitQuery().SingleAsync(x => x.Id == invitationId, token);
                if (current.Status == StudyCohortMentorInvitation.Accepted)
                {
                    result = new { current.Id, current.Status, Idempotent = true }; return;
                }
                Rule(current.Status == StudyCohortMentorInvitation.Pending && current.MentorId == Actor.Id,
                    "INVITATION_NOT_PENDING", "Lời mời đã được xử lý.", HttpStatusCode.Conflict);
                var cohort = current.Cohort;
                Rule(cohort.Status == "Draft" && cohort.MentorId == Actor.Id,
                    "COHORT_NOT_AWAITING_MENTOR", "Lớp không còn chờ mentor này.", HttpStatusCode.Conflict);
                Rule(cohort.Revision == current.CohortRevisionAtInvite,
                    "COHORT_STALE", "Lịch lớp đã thay đổi; admin cần gửi lời mời mới.", HttpStatusCode.Conflict);
                var ordered = cohort.Sessions.OrderBy(s => s.Number).ToList();
                Rule(ordered.Count > 0 && ordered.All(s => !s.Availability.IsDeleted
                        && s.Availability.MentorId == Actor.Id && s.Availability.StartTime > DateTime.UtcNow),
                    "COHORT_SCHEDULE_INVALID", "Lịch lớp đã thay đổi hoặc đã bắt đầu.", HttpStatusCode.Conflict);
                Rule(cohort.EnrollmentClosesAtUtc > DateTime.UtcNow, "COHORT_ENROLLMENT_CLOSED",
                    "Hạn đăng ký lớp đã qua; admin cần tạo lịch mới.", HttpStatusCode.Conflict);
                await EnsureEligibleMentorAsync(Actor.Id, cohort.Level,
                    ordered.Select(s => new AdminCohortSessionTime(AsUtc(s.Availability.StartTime), AsUtc(s.Availability.EndTime))).ToList(),
                    cohort.Id, token);
                var now = DateTime.UtcNow;
                foreach (var session in ordered)
                {
                    session.Availability.IsApproved = true;
                    session.Availability.AdminName = "Quản trị viên (mentor đã xác nhận)";
                    session.Availability.PublishedAt = now;
                }
                cohort.Status = "Published";
                cohort.EnrollmentOpensAtUtc = now;
                cohort.TuitionSnapshotAtUtc = now;
                cohort.Revision++;
                current.Status = StudyCohortMentorInvitation.Accepted;
                current.RespondedAtUtc = now;
                current.Revision++;
                var admins = await uow.UserAccounts.Query().Where(x => x.Role == Role.Admin && !x.IsDeleted)
                    .Select(x => x.Id).ToListAsync(token);
                QueueNotifications($"cohort-mentor-invitation:{current.Id}:accepted", "StudyCohortMentorInvitation",
                    current.Id.ToString(), admins.Select(id => (id, "Mentor đã nhận lớp",
                        $"Mentor đã đồng ý dạy lớp {cohort.Name}; lớp đã mở đăng ký.",
                        "CohortMentorInvitation", (string?)$"/admin/study-courses?cohortId={cohort.Id}&invitationId={current.Id}")));
                await uow.SaveChangesAsync(token);
                result = new { current.Id, current.Status, CohortId = cohort.Id, CohortStatus = cohort.Status,
                    Idempotent = false };
            }, ct);
            await NotifyAdminsCounterAsync("cohort_mentor_invitation_accepted", ct);
            await NotifyUsersCounterAsync([Actor.Id], "cohort_mentor_invitation_accepted", ct);
            return result;
        });
    }
}
