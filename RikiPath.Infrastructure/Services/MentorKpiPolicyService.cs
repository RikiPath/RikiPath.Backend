using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MentorKpi;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Infrastructure.Services;

/// <summary>
/// Chính sách chấm công &amp; KPI: phiên bản đã ban hành không bị sửa; phiên bản mới chỉ có hiệu lực từ đầu một tháng
/// sau tháng hiện tại, nên báo cáo các tháng đã qua/đang diễn ra không bị thay đổi hồi tố.
/// </summary>
public sealed class MentorKpiPolicyService(AppDbContext context, IClaimService claims) : IMentorKpiPolicyService
{
    public async Task<ApiResponse<KpiPolicySnapshotResponse>> GetCurrentAsync(CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role is not (Role.Admin or Role.Mentor))
            return ApiResponse<KpiPolicySnapshotResponse>.Fail("Bạn không có quyền xem chính sách này.", HttpStatusCode.Forbidden);
        var month = KpiPeriod.CurrentMonth();
        var policy = await KpiPeriod.PolicyForMonthAsync(context, month, ct);
        if (policy is null)
            return ApiResponse<KpiPolicySnapshotResponse>.Fail("Chưa có chính sách chấm công & KPI có hiệu lực.", HttpStatusCode.ServiceUnavailable);
        return ApiResponse<KpiPolicySnapshotResponse>.Success(KpiPeriod.Snapshot(policy, isCurrent: true, canDelete: false));
    }

    public async Task<ApiResponse<List<KpiPolicySnapshotResponse>>> GetHistoryAsync(CancellationToken ct = default)
    {
        if (claims.GetUserClaim().Role != Role.Admin)
            return ApiResponse<List<KpiPolicySnapshotResponse>>.Fail("Chỉ Quản trị viên được xem lịch sử chính sách.", HttpStatusCode.Forbidden);
        var month = KpiPeriod.CurrentMonth();
        var rows = await context.MentorKpiPolicies.AsNoTracking().Include(p => p.CreatedByAdmin)
            .Where(p => !p.IsDeleted).OrderByDescending(p => p.Version).ToListAsync(ct);
        var current = rows.Where(p => p.EffectiveFromMonth <= month).OrderByDescending(p => p.EffectiveFromMonth).FirstOrDefault();
        return ApiResponse<List<KpiPolicySnapshotResponse>>.Success(rows
            .Select(p => KpiPeriod.Snapshot(p, p.Id == current?.Id, canDelete: p.EffectiveFromMonth > month))
            .ToList());
    }

    public async Task<ApiResponse<KpiPolicySnapshotResponse>> PublishAsync(PublishMentorKpiPolicyRequest r, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin)
            return ApiResponse<KpiPolicySnapshotResponse>.Fail("Chỉ Quản trị viên được ban hành chính sách.", HttpStatusCode.Forbidden);
        var error = Validate(r, out var effectiveMonth);
        if (error is not null)
            return ApiResponse<KpiPolicySnapshotResponse>.Fail(error, HttpStatusCode.BadRequest);

        var strategy = context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var latest = await context.MentorKpiPolicies.Where(p => !p.IsDeleted).MaxAsync(p => (int?)p.Version, ct) ?? 0;
            if (latest != r.ExpectedLatestVersion)
                return ApiResponse<KpiPolicySnapshotResponse>.Fail("Chính sách vừa được cập nhật. Vui lòng tải lại trước khi ban hành.", HttpStatusCode.Conflict);
            if (await context.MentorKpiPolicies.AnyAsync(p => !p.IsDeleted && p.EffectiveFromMonth == effectiveMonth, ct))
                return ApiResponse<KpiPolicySnapshotResponse>.Fail("Đã có phiên bản có hiệu lực từ tháng này. Xóa phiên bản đó trước khi ban hành lại.", HttpStatusCode.Conflict);
            var nextVersion = (await context.MentorKpiPolicies.MaxAsync(p => (int?)p.Version, ct) ?? 0) + 1;
            var policy = new MentorKpiPolicy
            {
                Version = nextVersion,
                EffectiveFromMonth = effectiveMonth,
                MinimumPresencePercent = r.MinimumPresencePercent,
                TeachingCompletionTargetPercent = r.TeachingCompletionTargetPercent,
                HomeworkMinimumCount = r.HomeworkMinimumCount,
                HomeworkPerSessionCount = r.HomeworkPerSessionCount,
                GradingCompletionTargetPercent = r.GradingCompletionTargetPercent,
                ResponseSlaHours = r.ResponseSlaHours,
                OnTimeResponseTargetPercent = r.OnTimeResponseTargetPercent,
                AverageRatingTarget = r.AverageRatingTarget,
                PositiveReviewTargetPercent = r.PositiveReviewTargetPercent,
                Note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim(),
                CreatedByAdminId = actor.Id,
                CreatedAtUtc = DateTime.UtcNow,
            };
            context.MentorKpiPolicies.Add(policy);
            await context.SaveChangesAsync(ct);
            context.AdminAuditLogs.Add(new AdminAuditLog
            {
                ActorUserId = actor.Id,
                EntityType = "MentorKpiPolicy",
                EntityId = policy.Version,
                Action = "Published",
                AfterJson = JsonSerializer.Serialize(KpiPeriod.Snapshot(policy, false, true)),
                CreatedAtUtc = policy.CreatedAtUtc,
            });
            await context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return ApiResponse<KpiPolicySnapshotResponse>.Created(KpiPeriod.Snapshot(policy, false, true));
        });
    }

    public async Task<ApiResponse<object>> DeleteAsync(int id, CancellationToken ct = default)
    {
        var actor = claims.GetUserClaim();
        if (actor.Role != Role.Admin)
            return ApiResponse<object>.Fail("Chỉ Quản trị viên được xóa phiên bản chính sách.", HttpStatusCode.Forbidden);
        var policy = await context.MentorKpiPolicies.FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted, ct);
        if (policy is null) return ApiResponse<object>.NotFound("Không tìm thấy phiên bản chính sách.");
        // Phiên bản đã/đang có hiệu lực là căn cứ của báo cáo — không được xóa.
        if (policy.EffectiveFromMonth <= KpiPeriod.CurrentMonth())
            return ApiResponse<object>.Fail("Không thể xóa phiên bản đã có hiệu lực vì đang là căn cứ của báo cáo.", HttpStatusCode.Conflict);
        policy.IsDeleted = true;
        policy.DeletedAtUtc = DateTime.UtcNow;
        policy.DeletedByAdminId = actor.Id;
        context.AdminAuditLogs.Add(new AdminAuditLog
        {
            ActorUserId = actor.Id, EntityType = "MentorKpiPolicy", EntityId = policy.Version, Action = "Deleted",
            BeforeJson = JsonSerializer.Serialize(KpiPeriod.Snapshot(policy, false, true)), CreatedAtUtc = DateTime.UtcNow,
        });
        await context.SaveChangesAsync(ct);
        return ApiResponse<object>.Success(new { policy.Id, policy.Version });
    }

    private static string? Validate(PublishMentorKpiPolicyRequest r, out DateOnly month)
    {
        month = default;
        if (!DateOnly.TryParseExact((r.EffectiveFromMonth ?? string.Empty) + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out month))
            return "Tháng hiệu lực không hợp lệ.";
        if (month <= KpiPeriod.CurrentMonth())
            return "Phiên bản mới chỉ có hiệu lực từ tháng tiếp theo trở đi.";
        static bool Pct(decimal v) => v > 0m && v <= 100m;
        if (!Pct(r.MinimumPresencePercent)) return "Tỷ lệ hiện diện tối thiểu phải lớn hơn 0% và không quá 100%.";
        if (!Pct(r.TeachingCompletionTargetPercent)) return "Tỷ lệ hoàn thành giảng dạy phải lớn hơn 0% và không quá 100%.";
        if (r.HomeworkMinimumCount is < 0 or > 20) return "Số bài tập tối thiểu phải từ 0 đến 20.";
        if (r.HomeworkPerSessionCount is < 1 or > 50) return "Số buổi giảng dạy tương ứng phải từ 1 đến 50.";
        if (!Pct(r.GradingCompletionTargetPercent)) return "Tỷ lệ hoàn thành chấm bài phải lớn hơn 0% và không quá 100%.";
        if (r.ResponseSlaHours is < 1 or > 720) return "Thời hạn phản hồi phải từ 1 đến 720 giờ.";
        if (!Pct(r.OnTimeResponseTargetPercent)) return "Tỷ lệ phản hồi đúng hạn phải lớn hơn 0% và không quá 100%.";
        if (r.AverageRatingTarget is < 1m or > 5m) return "Điểm đánh giá trung bình mục tiêu phải từ 1 đến 5.";
        if (!Pct(r.PositiveReviewTargetPercent)) return "Tỷ lệ đánh giá tích cực phải lớn hơn 0% và không quá 100%.";
        if (r.Note is { Length: > 500 }) return "Ghi chú tối đa 500 ký tự.";
        return null;
    }
}

/// <summary>Kỳ báo cáo theo tháng dương lịch, giờ nghiệp vụ Việt Nam (Asia/Ho_Chi_Minh, UTC+7, không có giờ mùa hè).</summary>
public static class KpiPeriod
{
    public static readonly TimeSpan BusinessOffset = TimeSpan.FromHours(7);

    public static DateOnly CurrentMonth(DateTime? nowUtc = null)
    {
        var local = (nowUtc ?? DateTime.UtcNow).Add(BusinessOffset);
        return new DateOnly(local.Year, local.Month, 1);
    }

    public static DateOnly MonthOf(DateTime utc)
    {
        var local = utc.Add(BusinessOffset);
        return new DateOnly(local.Year, local.Month, 1);
    }

    public static DateOnly LocalDate(DateTime utc) => DateOnly.FromDateTime(utc.Add(BusinessOffset));

    public static DateTime StartUtc(DateOnly month)
        => DateTime.SpecifyKind(month.ToDateTime(TimeOnly.MinValue) - BusinessOffset, DateTimeKind.Utc);

    public static bool TryParseMonth(string? raw, out DateOnly month)
    {
        if (string.IsNullOrWhiteSpace(raw)) { month = CurrentMonth(); return true; }
        return DateOnly.TryParseExact(raw.Trim() + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out month);
    }

    public static async Task<MentorKpiPolicy?> PolicyForMonthAsync(AppDbContext context, DateOnly month, CancellationToken ct)
        => await context.MentorKpiPolicies.AsNoTracking().Include(p => p.CreatedByAdmin)
            .Where(p => !p.IsDeleted && p.EffectiveFromMonth <= month)
            .OrderByDescending(p => p.EffectiveFromMonth).FirstOrDefaultAsync(ct);

    public static MentorKpiPolicy? PolicyFor(IReadOnlyList<MentorKpiPolicy> policies, DateOnly month)
        => policies.Where(p => p.EffectiveFromMonth <= month).OrderByDescending(p => p.EffectiveFromMonth).FirstOrDefault();

    public static KpiPolicySnapshotResponse Snapshot(MentorKpiPolicy p, bool isCurrent, bool canDelete) => new(
        p.Id, p.Version, p.EffectiveFromMonth, p.MinimumPresencePercent, p.TeachingCompletionTargetPercent,
        p.HomeworkMinimumCount, p.HomeworkPerSessionCount, p.GradingCompletionTargetPercent, p.ResponseSlaHours,
        p.OnTimeResponseTargetPercent, p.AverageRatingTarget, p.PositiveReviewTargetPercent, MentorKpiPolicy.PositiveRatingMinimum,
        p.Note, p.CreatedAtUtc,
        p.CreatedByAdmin is null ? null : $"{p.CreatedByAdmin.FirstName} {p.CreatedByAdmin.LastName}".Trim(),
        isCurrent, canDelete);
}
