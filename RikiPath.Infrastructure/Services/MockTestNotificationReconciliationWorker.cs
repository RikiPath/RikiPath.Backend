using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RikiPath.Application;
using RikiPath.Application.IServices;
using RikiPath.Domain.Enums;

namespace RikiPath.Infrastructure.Services;

/// <summary>
/// Delivers missing notices for recently approved mock tests, including approvals made before
/// notification delivery was available and learners whose paid class is still Ready.
/// </summary>
public sealed class MockTestNotificationReconciliationWorker(
    IServiceScopeFactory scopes,
    ILogger<MockTestNotificationReconciliationWorker> logger) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ApprovalWindow = TimeSpan.FromDays(14);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        await ReconcileAsync(stoppingToken);

        using var timer = new PeriodicTimer(CheckInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await ReconcileAsync(stoppingToken);
    }

    private async Task ReconcileAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var requests = unitOfWork.ContentApprovalRequests.Query().AsNoTracking();
            var cutoff = DateTime.UtcNow.Subtract(ApprovalWindow);
            var recentApprovedIds = requests
                .Where(request => !request.IsDeleted && request.EntityType == ImportEntityType.MockTest
                    && request.Status == ContentApprovalStatus.Approved && request.ReviewedAt >= cutoff
                    && request.TargetEntityId.HasValue)
                .Select(request => request.TargetEntityId!.Value);
            var currentlyPublishedIds = requests
                .Where(request => !request.IsDeleted && request.EntityType == ImportEntityType.MockTest
                    && request.Status == ContentApprovalStatus.Approved && request.TargetEntityId.HasValue
                    && !requests.Any(later => !later.IsDeleted && later.TargetEntityId == request.TargetEntityId
                        && (later.EntityType == ImportEntityType.MockTest || later.EntityType == ImportEntityType.PracticeSet)
                        && later.Id > request.Id && later.Status == ContentApprovalStatus.Unpublished))
                .Select(request => request.TargetEntityId!.Value);

            var tests = await unitOfWork.MockTests.Query().AsNoTracking()
                .Where(test => !test.IsDeleted && !test.IsArchivedVersion && test.IsManagedWorkflow
                    && test.ExamKind == ExamKind.FullMockTest && !test.CertificateLevel.IsDeleted
                    && recentApprovedIds.Contains(test.Id) && currentlyPublishedIds.Contains(test.Id))
                .Select(test => new { test.Id, test.Title, test.CertificateLevelId, LevelCode = test.CertificateLevel.Code })
                .ToListAsync(ct);

            foreach (var test in tests)
            {
                if (string.IsNullOrWhiteSpace(test.LevelCode)) continue;
                var learnerIds = await unitOfWork.StudyCourses.Query().AsNoTracking()
                    .Where(course => course.CertificateLevelId == test.CertificateLevelId
                        && (course.Status == "Ready" || course.Status == "Active")
                        && (course.PaymentStatus == "Paid" || course.PaymentStatus == "PartiallyRefunded")
                        && !course.Learner.IsDeleted && course.Learner.Role == Role.Learner
                        && course.Learner.SystemNotificationsEnabled)
                    .Select(course => course.LearnerId).Distinct().ToListAsync(ct);

                var link = $"/mock-tests/?level={Uri.EscapeDataString(test.LevelCode)}&testId={test.Id}";
                foreach (var learnerId in learnerIds)
                {
                    ct.ThrowIfCancellationRequested();
                    // A new scope prevents a failed concurrent insert from leaving tracked state for the next learner.
                    using var deliveryScope = scopes.CreateScope();
                    var notifications = deliveryScope.ServiceProvider.GetRequiredService<INotificationService>();
                    var sent = await notifications.SendNotificationToUserAsync(
                        learnerId,
                        "Đề thi thử mới",
                        $"Đề thi thử {test.Title} ({test.LevelCode}) đã được duyệt. Nhấn để xem và tham gia làm bài.",
                        "MockTestPublished",
                        link,
                        ct,
                        $"mock-test-approved:{test.Id}:{learnerId}");
                    if (!sent.IsSuccess)
                        logger.LogWarning("Could not reconcile mock test {MockTestId} notification for learner {LearnerId}.", test.Id, learnerId);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Mock test notification reconciliation failed; it will retry next tick.");
        }
    }
}
