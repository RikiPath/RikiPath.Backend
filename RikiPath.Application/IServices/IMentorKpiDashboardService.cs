using RikiPath.Application.Responses;
using RikiPath.Application.Responses.MentorKpi;

namespace RikiPath.Application.IServices;

/// <summary>Chính sách chấm công &amp; KPI (phiên bản theo tháng, độc lập với Chính sách lớp học).</summary>
public interface IMentorKpiPolicyService
{
    Task<ApiResponse<KpiPolicySnapshotResponse>> GetCurrentAsync(CancellationToken ct = default);
    Task<ApiResponse<List<KpiPolicySnapshotResponse>>> GetHistoryAsync(CancellationToken ct = default);
    Task<ApiResponse<KpiPolicySnapshotResponse>> PublishAsync(PublishMentorKpiPolicyRequest request, CancellationToken ct = default);
    Task<ApiResponse<object>> DeleteAsync(int id, CancellationToken ct = default);
}

/// <summary>
/// Một nguồn tính duy nhất cho Chấm công &amp; KPI Giáo viên: Mentor (cá nhân), Admin (chi tiết từng Giáo viên) và
/// tổng quan toàn trung tâm đều dùng cùng bộ tính toán.
/// </summary>
public interface IMentorKpiDashboardService
{
    Task<ApiResponse<MentorKpiDashboardResponse>> GetMyDashboardAsync(string? month, string? level, int? cohortId, CancellationToken ct = default);
    Task<ApiResponse<MentorKpiDashboardResponse>> GetMentorDashboardAsync(int mentorId, string? month, string? level, int? cohortId, CancellationToken ct = default);
    Task<ApiResponse<KpiOverviewResponse>> GetOverviewAsync(string? month, string? level, CancellationToken ct = default);
    Task<ApiResponse<TimesheetRowResponse>> ReconcileAsync(int mentorId, int sessionId, ReconcileTimesheetRequest request, CancellationToken ct = default);
}

public sealed record PublishMentorKpiPolicyRequest(
    int ExpectedLatestVersion,
    string EffectiveFromMonth,
    decimal MinimumPresencePercent,
    decimal TeachingCompletionTargetPercent,
    int HomeworkMinimumCount,
    int HomeworkPerSessionCount,
    decimal GradingCompletionTargetPercent,
    int ResponseSlaHours,
    decimal OnTimeResponseTargetPercent,
    decimal AverageRatingTarget,
    decimal PositiveReviewTargetPercent,
    string? Note);

public sealed record ReconcileTimesheetRequest(string Status, int? ConfirmedMinutes, string Reason, string? Evidence);
