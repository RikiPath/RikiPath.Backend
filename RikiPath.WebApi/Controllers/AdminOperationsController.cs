using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application;
using RikiPath.Application.Helpers;
using RikiPath.Application.IServices;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;
using RikiPath.Domain.MentorScheduling;

namespace RikiPath.WebApi.Controllers;

/// <summary>API quản trị tài khoản người dùng.</summary>
[ApiController]
[Route("api/admin")]
[Authorize(Roles = "Admin")]
public class AdminOperationsController(IUnitOfWork uow, IClaimService claimService) : ControllerBase
{
    private const string DefaultStaffPassword = "12345678";
    /// <summary>Lấy danh sách tài khoản, có thể lọc theo role và tùy chọn bao gồm tài khoản đã vô hiệu hóa.</summary>
    [HttpGet("users")]
    public async Task<IActionResult> GetUsers(
        [FromQuery] Role? role,
        [FromQuery] bool includeInactive = false,
        bool includeDisabled = false,
        CancellationToken ct = default)
    {
        IQueryable<UserAccount> query = uow.UserAccounts.Query().AsNoTracking()
            .Include(x => x.MentorProfile);
        if (!includeInactive && !includeDisabled)
            query = query.Where(x => !x.IsDeleted);
        if (role is not null)
            query = query.Where(x => x.Role == role);

        var users = await query.OrderBy(x => x.Id).ToListAsync(ct);
        var mentorIds = users.Where(u => u.Role == Role.Mentor).Select(u => u.Id).ToList();
        var teachingByMentor = await LoadActiveTeachingLevelsByMentorAsync(mentorIds, ct);
        return Ok(users.Select(u => UserDto(u, teachingByMentor.GetValueOrDefault(u.Id))).ToList());
    }

    /// <summary>Lấy thông tin một tài khoản theo ID.</summary>
    [HttpGet("users/{id:int}")]
    public async Task<IActionResult> GetUser(int id, CancellationToken ct)
    {
        var user = await uow.UserAccounts.Query().AsNoTracking()
            .Include(x => x.MentorProfile)
            .Include(x => x.TargetCertificateLevel)
            .Include(x => x.AssessedCertificateLevel)
            .Include(x => x.StartingCertificateLevel)
            .Include(x => x.SelfDeclaredCertificateLevel)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (user is null)
            return NotFound(new { errorMessage = "Không tìm thấy người dùng." });

        var teachingLevels = user.Role == Role.Mentor
            ? (await LoadActiveTeachingLevelsByMentorAsync([user.Id], ct)).GetValueOrDefault(user.Id)
            : null;
        return Ok(UserDto(user, teachingLevels));
    }

    /// <summary>Tạo tài khoản Giáo viên hoặc Content Author với mật khẩu mặc định.</summary>
    [HttpPost("users")]
    public async Task<IActionResult> CreateUser([FromBody] AdminCreateUserRequest r, CancellationToken ct)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(r.Email))
            return BadRequest(new { errorMessage = "Email hợp lệ là bắt buộc." });
        if (r.Role is not (Role.Mentor or Role.ContentAuthor))
            return BadRequest(new { error = "Chỉ được tạo tài khoản Giáo viên hoặc Content Author.", errorMessage = "Chỉ được tạo tài khoản Giáo viên hoặc Content Author." });

        var email = r.Email.Trim().ToLowerInvariant();
        if (await uow.UserAccounts.AnyAsync(x => x.Email != null && x.Email.ToLower() == email, ct))
            return Conflict(new { error = "Email đã được sử dụng.", errorMessage = "Email đã được sử dụng." });

        string? resolvedJlptLevel = null;
        List<string> resolvedTeachingCodes = [];
        if (r.Role == Role.Mentor)
        {
            var (ok, errorMsg, jlptLevel, teachingCodes) = ResolveMentorLevelInput(r.JlptLevel, r.TeachingLevelCodes);
            if (!ok)
                return BadRequest(new { error = errorMsg, errorMessage = errorMsg });
            resolvedJlptLevel = jlptLevel;
            resolvedTeachingCodes = teachingCodes;
        }

        var actor = claimService.GetUserClaim();
        var admin = await uow.UserAccounts.GetByIdAsync(actor.Id, ct);
        var adminName = admin is null
            ? $"Admin #{actor.Id}"
            : UserNameHelper.FormatFullName(admin.FirstName, admin.LastName);
        using var hmac = new HMACSHA512();
        var (firstName, lastName) = UserNameHelper.SplitFullName(r.FullName);
        var now = DateTime.UtcNow;
        var user = new UserAccount
        {
            Email = email,
            PasswordSalt = hmac.Key,
            PasswordHash = hmac.ComputeHash(Encoding.UTF8.GetBytes(DefaultStaffPassword)),
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = r.PhoneNumber?.Trim(),
            Role = r.Role,
            IsEmailVerified = true,
            CreatedDate = now,
        };

        List<CertificateLevel> matchedLevels = [];
        if (user.Role == Role.Mentor && resolvedTeachingCodes.Count > 0)
        {
            matchedLevels = await uow.CertificateLevels.Query().AsNoTracking()
                .Where(l => !l.IsDeleted && !l.CertificateType.IsDeleted && l.CertificateType.IsActive
                    && resolvedTeachingCodes.Contains(l.Code))
                .ToListAsync(ct);
        }

        await uow.ExecuteInTransactionAsync(async token =>
        {
            await uow.UserAccounts.AddAsync(user, token);
            await uow.SaveChangesAsync(token);

            if (user.Role == Role.Mentor)
            {
                var profile = new MentorProfile
                {
                    MentorId = user.Id,
                    JlptLevel = resolvedJlptLevel,
                    VerificationStatus = MentorVerificationStatus.Approved,
                    ReviewedAt = now,
                    ReviewedByAdminName = adminName,
                    CreatedDate = now,
                };
                await uow.MentorProfiles.AddAsync(profile, token);
                user.MentorProfile = profile;

                if (uow.MentorTeachingQualifications is not null && matchedLevels.Count > 0)
                {
                    foreach (var lvl in matchedLevels)
                    {
                        await uow.MentorTeachingQualifications.AddAsync(new MentorTeachingQualification
                        {
                            MentorUserId = user.Id,
                            CertificateLevelId = lvl.Id,
                            IsActive = true,
                            VerifiedByAdminId = actor.Id,
                            VerifiedAtUtc = now,
                        }, token);
                    }
                }
            }

            await uow.AdminAuditLogs.AddAsync(new AdminAuditLog
            {
                ActorUserId = actor.Id,
                EntityType = "UserAccount",
                EntityId = user.Id,
                Action = "Created",
                AfterJson = JsonSerializer.Serialize(new
                {
                    user.Id,
                    user.Email,
                    Role = user.Role.ToString(),
                    IsActive = true,
                    MentorVerificationStatus = user.Role == Role.Mentor ? MentorVerificationStatus.Approved.ToString() : null,
                    JlptLevel = resolvedJlptLevel,
                    TeachingLevels = resolvedTeachingCodes.Count > 0 ? resolvedTeachingCodes : null,
                }),
                CreatedAtUtc = now,
            }, token);
            await uow.SaveChangesAsync(token);
        }, ct);

        return CreatedAtAction(nameof(GetUser), new { id = user.Id }, UserDto(user, resolvedTeachingCodes));
    }

    /// <summary>Cập nhật thông tin hồ sơ, role hoặc trạng thái hoạt động của tài khoản.</summary>
    [HttpPut("users/{id:int}")]
    public async Task<IActionResult> UpdateUser(int id, [FromBody] AdminUpdateUserRequest r, CancellationToken ct)
    {
        var user = await uow.UserAccounts.GetByIdAsync(id, ct);
        if (user is null) return NotFound(new { errorMessage = "Không tìm thấy người dùng." });
        if (!Enum.IsDefined(r.Role))
            return BadRequest(new { error = "Vai trò không hợp lệ.", errorMessage = "Vai trò không hợp lệ." });

        var actor = claimService.GetUserClaim();
        if (user.Id == actor.Id && !r.IsActive)
            return BadRequest(new { error = "Không thể tự vô hiệu hóa tài khoản Quản trị viên đang đăng nhập.", errorMessage = "Không thể tự vô hiệu hóa tài khoản Quản trị viên đang đăng nhập." });
        if (user.Role == Role.Admin && (r.Role != Role.Admin || !r.IsActive))
            return BadRequest(new { error = "Không thể hạ quyền hoặc vô hiệu hóa tài khoản Quản trị viên duy nhất.", errorMessage = "Không thể hạ quyền hoặc vô hiệu hóa tài khoản Quản trị viên duy nhất." });
        if (user.Role != Role.Admin && r.Role == Role.Admin)
            return BadRequest(new { error = "Không thể cấp thêm quyền Quản trị viên.", errorMessage = "Không thể cấp thêm quyền Quản trị viên." });

        var deactivating = !user.IsDeleted && !r.IsActive;
        var demotingMentor = user.Role == Role.Mentor && r.Role != Role.Mentor;
        if ((deactivating || demotingMentor) && await HasActiveMentorCommitmentsAsync(user.Id, ct))
        {
            return Conflict(new
            {
                error = "Giáo viên đang phụ trách lớp học hoặc có khung giờ đã duyệt có học viên đặt. Hãy điều phối lại lớp/lịch trước khi khóa hoặc đổi vai trò.",
                errorMessage = "Giáo viên đang phụ trách lớp học hoặc có khung giờ đã duyệt có học viên đặt. Hãy điều phối lại lớp/lịch trước khi khóa hoặc đổi vai trò.",
            });
        }

        var beforeJson = JsonSerializer.Serialize(new
        {
            user.Id,
            user.Email,
            FullName = UserNameHelper.FormatFullName(user.FirstName, user.LastName),
            user.PhoneNumber,
            Role = user.Role.ToString(),
            IsActive = !user.IsDeleted,
        });

        var (firstName, lastName) = UserNameHelper.SplitFullName(r.FullName);
        var now = DateTime.UtcNow;
        var roleChanged = user.Role != Role.Admin && user.Role != r.Role;
        user.FirstName = firstName;
        user.LastName = lastName;
        user.PhoneNumber = r.PhoneNumber?.Trim();
        if (user.Role != Role.Admin) user.Role = r.Role;
        user.IsDeleted = !r.IsActive;
        if (roleChanged || !r.IsActive)
            user.TokenVersion++;
        user.ModifiedDate = now;

        var afterJson = JsonSerializer.Serialize(new
        {
            user.Id,
            user.Email,
            FullName = UserNameHelper.FormatFullName(user.FirstName, user.LastName),
            user.PhoneNumber,
            Role = user.Role.ToString(),
            IsActive = !user.IsDeleted,
        });

        await uow.ExecuteInTransactionAsync(async token =>
        {
            uow.UserAccounts.Update(user);
            await uow.AdminAuditLogs.AddAsync(new AdminAuditLog
            {
                ActorUserId = actor.Id,
                EntityType = "UserAccount",
                EntityId = user.Id,
                Action = deactivating ? "Deactivated" : "Updated",
                BeforeJson = beforeJson,
                AfterJson = afterJson,
                CreatedAtUtc = now,
            }, token);
            await uow.SaveChangesAsync(token);
        }, ct);

        return Ok(UserDto(user));
    }

    /// <summary>Vô hiệu hóa tài khoản bằng soft delete.</summary>
    [HttpDelete("users/{id:int}")]
    public async Task<IActionResult> DeactivateUser(int id, CancellationToken ct)
    {
        var user = await uow.UserAccounts.GetByIdAsync(id, ct);
        if (user is null) return NotFound(new { errorMessage = "Không tìm thấy người dùng." });

        var actor = claimService.GetUserClaim();
        if (user.Id == actor.Id || user.Role == Role.Admin)
            return BadRequest(new { error = "Không thể vô hiệu hóa tài khoản Quản trị viên duy nhất.", errorMessage = "Không thể vô hiệu hóa tài khoản Quản trị viên duy nhất." });

        if (user.Role == Role.Mentor && await HasActiveMentorCommitmentsAsync(user.Id, ct))
        {
            return Conflict(new
            {
                error = "Giáo viên đang phụ trách lớp học hoặc có khung giờ đã duyệt có học viên đặt. Hãy điều phối lại lớp/lịch trước khi khóa.",
                errorMessage = "Giáo viên đang phụ trách lớp học hoặc có khung giờ đã duyệt có học viên đặt. Hãy điều phối lại lớp/lịch trước khi khóa.",
            });
        }

        var now = DateTime.UtcNow;
        user.IsDeleted = true;
        user.TokenVersion++;
        user.ModifiedDate = now;

        await uow.ExecuteInTransactionAsync(async token =>
        {
            uow.UserAccounts.Update(user);
            await uow.AdminAuditLogs.AddAsync(new AdminAuditLog
            {
                ActorUserId = actor.Id,
                EntityType = "UserAccount",
                EntityId = user.Id,
                Action = "Deactivated",
                BeforeJson = JsonSerializer.Serialize(new { user.Id, user.Email, Role = user.Role.ToString(), IsActive = true }),
                AfterJson = JsonSerializer.Serialize(new { user.Id, user.Email, Role = user.Role.ToString(), IsActive = false }),
                CreatedAtUtc = now,
            }, token);
            await uow.SaveChangesAsync(token);
        }, ct);

        return NoContent();
    }

    private async Task<bool> HasActiveMentorCommitmentsAsync(int mentorId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var hasCohorts = await uow.StudyCohorts.Query()
            .AnyAsync(c => (c.Status == RikiPath.Domain.StudyCohortStatuses.Published
                    || c.Status == RikiPath.Domain.StudyCohortStatuses.Teaching)
                && c.EndsAt > now
                && (c.MentorId == mentorId
                    || c.Sessions.Any(s => s.Availability != null
                        && !s.Availability.IsDeleted
                        && s.Availability.MentorId == mentorId
                        && s.Availability.EndTime > now)), ct);
        if (hasCohorts) return true;

        var hasPendingInvitations = await uow.StudyCohortMentorInvitations.Query()
            .AnyAsync(i => i.MentorId == mentorId && i.Status == StudyCohortMentorInvitation.Pending && i.Cohort.EndsAt > now, ct);
        if (hasPendingInvitations) return true;

        return await uow.MentorAvailabilities.Query()
            .AnyAsync(a => a.MentorId == mentorId && !a.IsDeleted && a.IsApproved && a.BookedCount > 0 && a.StartTime > now, ct);
    }

    private async Task<Dictionary<int, List<string>>> LoadActiveTeachingLevelsByMentorAsync(
        List<int> mentorIds, CancellationToken ct)
    {
        if (mentorIds.Count == 0 || uow.MentorTeachingQualifications is null)
            return new Dictionary<int, List<string>>();

        var rows = await uow.MentorTeachingQualifications.Query().AsNoTracking()
            .Include(q => q.CertificateLevel)
            .Where(q => mentorIds.Contains(q.MentorUserId) && q.IsActive && q.RevokedAtUtc == null)
            .Select(q => new { q.MentorUserId, q.CertificateLevel.Code })
            .ToListAsync(ct);

        return rows
            .GroupBy(r => r.MentorUserId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(x => x.Code)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(MentorSlotPolicy.GetJlptRank)
                    .ToList());
    }

    private static (bool Ok, string? Error, string? JlptLevel, List<string> TeachingCodes) ResolveMentorLevelInput(
        string? rawJlptLevel, List<string>? rawTeachingCodes)
    {
        var normalizedJlpt = string.IsNullOrWhiteSpace(rawJlptLevel)
            ? null
            : rawJlptLevel.Trim().ToUpperInvariant();
        if (normalizedJlpt is not null && MentorSlotPolicy.GetJlptRank(normalizedJlpt) == 0)
            return (false, "Trình độ JLPT của Giáo viên phải là N5, N4, N3, N2 hoặc N1.", null, []);

        var cleanedCodes = (rawTeachingCodes ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var invalidTeaching = cleanedCodes.FirstOrDefault(c => !MentorSlotPolicy.IsSupportedClassLevel(c));
        if (invalidTeaching is not null)
            return (false, $"Cấp độ giảng dạy không hợp lệ: {invalidTeaching}. Chỉ hỗ trợ N5, N4, N3, N2.", null, []);

        if (normalizedJlpt is null && cleanedCodes.Count == 0)
            return (false, "Vui lòng chọn trình độ JLPT và cấp độ giảng dạy cho Giáo viên.", null, []);

        if (cleanedCodes.Count == 0 && normalizedJlpt is not null)
        {
            var rank = MentorSlotPolicy.GetJlptRank(normalizedJlpt);
            cleanedCodes = new[] { "N5", "N4", "N3", "N2" }
                .Where(code => MentorSlotPolicy.CanMentorTeachLevel(rank, code))
                .ToList();
        }

        if (normalizedJlpt is null && cleanedCodes.Count > 0)
        {
            normalizedJlpt = cleanedCodes
                .OrderByDescending(MentorSlotPolicy.GetJlptRank)
                .First();
        }

        var orderedCodes = cleanedCodes
            .OrderBy(MentorSlotPolicy.GetJlptRank)
            .ToList();
        return (true, null, normalizedJlpt, orderedCodes);
    }

    private static object UserDto(UserAccount u, List<string>? teachingLevels = null) => new
    {
        u.Id,
        u.Email,
        FullName = UserNameHelper.FormatFullName(u.FirstName, u.LastName),
        u.AvatarUrl,
        u.PhoneNumber,
        Role = u.Role.ToString(),
        u.IsEmailVerified,
        u.IsPhoneVerified,
        IsActive = !u.IsDeleted,
        u.CreatedDate,
        LastActivityAt = u.ModifiedDate ?? u.CreatedDate,
        JlptLevel = u.MentorProfile?.JlptLevel,
        TeachingLevels = teachingLevels ?? [],
        TargetJlptLevel = u.TargetCertificateLevel?.Code,
        AssessedJlptLevel = u.AssessedCertificateLevel?.Code,
        StartingJlptLevel = u.StartingCertificateLevel?.Code,
        DeclaredJlptLevel = u.SelfDeclaredCertificateLevel?.Code ?? u.DeclaredJlptCertificateCode,
        PlacementDecision = u.PlacementDecision.ToString(),
        u.TargetExamDate,
    };
}

public sealed class AdminCreateUserRequest
{
    [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.EmailAddress]
    public string Email { get; set; } = string.Empty;
    [System.ComponentModel.DataAnnotations.MaxLength(200)]
    public string? FullName { get; set; }
    public string? PhoneNumber { get; set; }
    public Role Role { get; set; } = Role.Learner;
    public string? JlptLevel { get; set; }
    public List<string>? TeachingLevelCodes { get; set; }
}

public sealed class AdminUpdateUserRequest
{
    [System.ComponentModel.DataAnnotations.MaxLength(200)]
    public string? FullName { get; set; }
    public string? PhoneNumber { get; set; }
    public Role Role { get; set; }
    public bool IsActive { get; set; }
}
