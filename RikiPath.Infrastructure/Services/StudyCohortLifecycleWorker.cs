using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RikiPath.Application;
using RikiPath.Application.IClients;
using RikiPath.Application.IServices;
using RikiPath.Application.Services;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Infrastructure.Services;

/// <summary>
/// Tự động hóa thanh toán giữ chỗ và vòng đời tuyển sinh lớp học.
/// Mỗi lượt chạy đối soát một nhóm giữ chỗ còn hạn với PayOS, kiểm tra giữ chỗ đã hết hạn trước khi giải phóng,
/// rồi đóng tuyển sinh lớp đến hạn hoặc hủy lớp không có học viên.
/// </summary>
public sealed class StudyCohortLifecycleWorker(
    IServiceScopeFactory scopes,
    ILogger<StudyCohortLifecycleWorker> logger) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);
    private int lastActiveHoldCourseId;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);

        await RunPassAsync(stoppingToken);

        using var timer = new PeriodicTimer(CheckInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunPassAsync(stoppingToken);
        }
    }

    private async Task RunPassAsync(CancellationToken ct)
    {
        try
        {
            var nowUtc = DateTime.UtcNow;

            await RunLifecycleStepAsync("active seat hold reconciliation", async token =>
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await ReconcileActiveSeatHoldsAsync(scope.ServiceProvider, db, nowUtc, token);
            }, ct);

            await RunLifecycleStepAsync("expired seat hold cleanup", async token =>
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await ExpireStaleSeatHoldsAsync(scope.ServiceProvider, db, nowUtc, token);
            }, ct);

            await RunLifecycleStepAsync("cohort enrollment deadlines", async token =>
            {
                using var scope = scopes.CreateScope();
                await ProcessEnrollmentDeadlinesAsync(scope.ServiceProvider, token);
            }, ct);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
    }

    private async Task RunLifecycleStepAsync(string stepName, Func<CancellationToken, Task> executeAsync, CancellationToken ct)
    {
        try
        {
            await executeAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "StudyCohortLifecycleWorker step {StepName} failed; continuing with the remaining steps.",
                stepName);
        }
    }

    private async Task ReconcileActiveSeatHoldsAsync(IServiceProvider sp, AppDbContext db, DateTime nowUtc, CancellationToken ct)
    {
        // Webhooks can be delayed or unavailable in local development. Check a bounded, rotating
        // set of live holds against PayOS so a paid learner is enrolled before the hold expires.
        const int batchSize = 12;
        var pending = db.StudyCourses.AsNoTracking()
            .Where(c => c.CohortId.HasValue && c.Status == "PendingPayment"
                && c.PaymentStatus == "Pending" && c.Amount > 0
                && c.PaymentExpiresAt.HasValue && c.PaymentExpiresAt.Value > nowUtc);
        var activeCourses = await pending.Where(c => c.Id > lastActiveHoldCourseId)
            .OrderBy(c => c.Id).Select(c => new { c.Id, c.OrderSnapshot, c.CheckoutUrl }).Take(batchSize).ToListAsync(ct);
        var nextCursor = activeCourses.Count > 0 ? activeCourses[^1].Id : lastActiveHoldCourseId;
        if (activeCourses.Count < batchSize)
        {
            var remaining = batchSize - activeCourses.Count;
            var wrappedIds = await pending.Where(c => c.Id <= lastActiveHoldCourseId)
                .OrderBy(c => c.Id).Select(c => new { c.Id, c.OrderSnapshot, c.CheckoutUrl }).Take(remaining).ToListAsync(ct);
            activeCourses.AddRange(wrappedIds);
            if (nextCursor == lastActiveHoldCourseId && wrappedIds.Count > 0)
                nextCursor = wrappedIds[^1].Id;
        }
        if (activeCourses.Count == 0)
            return;

        lastActiveHoldCourseId = nextCursor;
        var paymentClient = sp.GetRequiredService<IPaymentGatewayClient>();
        var courses = sp.GetRequiredService<IStudyCourseService>();
        foreach (var course in activeCourses)
        {
            if (string.IsNullOrWhiteSpace(course.CheckoutUrl)) continue;
            var courseId = course.Id;
            PaymentLinkInformation info;
            try
            {
                info = await paymentClient.GetPaymentInformationAsync(CourseOrderCodes.FromSnapshot(courseId, course.OrderSnapshot), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "PayOS status check failed for live StudyCourse #{CourseId}.", courseId);
                continue;
            }

            if (!string.Equals(info.Status?.Trim(), "PAID", StringComparison.OrdinalIgnoreCase))
                continue;

            var result = await courses.ConfirmVerifiedPaymentStatusAsync(courseId, info, ct);
            if (!result.IsSuccess)
                logger.LogWarning("Verified PayOS payment for StudyCourse #{CourseId} could not be applied: {ErrorCode}",
                    courseId, result.ErrorCode ?? result.StatusCode.ToString(CultureInfo.InvariantCulture));
        }
    }

    private async Task ExpireStaleSeatHoldsAsync(IServiceProvider sp, AppDbContext db, DateTime nowUtc, CancellationToken ct)
    {
        var candidates = await db.StudyCourses.AsNoTracking()
            .Where(c => c.PaymentStatus == "Pending"
                && c.PaymentExpiresAt.HasValue
                && c.PaymentExpiresAt.Value <= nowUtc)
            .OrderBy(c => c.Id)
            .Select(c => new { c.Id, c.Amount, c.CheckoutUrl, c.OrderSnapshot })
            .Take(100)
            .ToListAsync(ct);

        if (candidates.Count == 0)
            return;

        var paymentClient = sp.GetService<IPaymentGatewayClient>();
        var uow = sp.GetRequiredService<IUnitOfWork>();
        List<int>? cachedAdminIds = null;
        var processedCount = 0;

        foreach (var candidate in candidates)
        {
            PaymentLinkInformation? info = null;
            string? remoteStatus = null;
            long orderCode = 0;

            if (paymentClient is not null && candidate.Amount > 0 && !string.IsNullOrWhiteSpace(candidate.CheckoutUrl))
            {
                orderCode = CourseOrderCodes.FromSnapshot(candidate.Id, candidate.OrderSnapshot);
                try
                {
                    info = await paymentClient.GetPaymentInformationAsync(orderCode, ct);
                    remoteStatus = info?.Status?.Trim().ToUpperInvariant();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug(ex, "Lifecycle worker skipped PayOS status check for expired hold StudyCourse #{CourseId}.", candidate.Id);
                }
            }

            var transitionedToExpired = false;
            var transitioned = false;

            await uow.ExecuteInTransactionAsync(async token =>
            {
                await uow.StudyCourses.LockAsync(candidate.Id, token);
                var course = await db.StudyCourses
                    .Include(c => c.Audit)
                    .FirstOrDefaultAsync(c => c.Id == candidate.Id, token);

                // Chống race condition với PayOS webhook: nếu đơn đã được thanh toán/hủy/hết hạn trong lúc gọi PayOS thì bỏ qua.
                if (course is null
                    || !string.Equals(course.PaymentStatus, "Pending", StringComparison.OrdinalIgnoreCase)
                    || !course.PaymentExpiresAt.HasValue
                    || course.PaymentExpiresAt.Value > nowUtc)
                {
                    return;
                }

                if (info is not null && remoteStatus == "PAID" && info.AmountPaid >= course.Amount)
                {
                    course.PaymentStatus = "Paid";
                    course.Status = "PaymentReview";
                    course.PaymentReviewReason = "RESERVATION_EXPIRED";
                    course.PaymentConfirmedAtUtc = nowUtc;
                    course.PaymentReference = info.PaymentLinkId;
                    if (!string.IsNullOrWhiteSpace(info.PaymentLinkId))
                        course.ProviderPaymentReference = info.PaymentLinkId.Length > 120 ? info.PaymentLinkId[..120] : info.PaymentLinkId;
                    course.Audit.Add(new CourseAuditEntry
                    {
                        CourseId = course.Id,
                        Action = "PaidEnrollmentUnresolved",
                        Detail = "Phát hiện thanh toán từ PayOS sau khi giữ chỗ hết hạn; chuyển Quản trị viên xem xét hoàn tiền hoặc hỗ trợ học viên.",
                        At = nowUtc,
                    });

                    cachedAdminIds ??= await db.Set<UserAccount>().AsNoTracking()
                        .Where(u => u.Role == Role.Admin && !u.IsDeleted)
                        .Select(u => u.Id)
                        .ToListAsync(token);

                    var outboxKey = $"course-payment-review:{course.Id}";
                    if (!await db.MentorOutboxEvents.AnyAsync(e => e.EventKey == outboxKey, token))
                    {
                        var notifications = new List<object>
                        {
                            new
                            {
                                UserId = course.LearnerId,
                                Title = "Giao dịch đang chờ xem xét",
                                Message = "Giao dịch đã được ghi nhận sau khi giữ chỗ hết hạn. Quản trị viên sẽ xem xét yêu cầu của bạn.",
                                Type = "PaymentReview",
                                LinkUrl = "/my-courses/",
                            }
                        };
                        foreach (var adminId in cachedAdminIds)
                        {
                            notifications.Add(new
                            {
                                UserId = adminId,
                                Title = "Đơn ghi danh cần xem xét thanh toán",
                                Message = "Một giao dịch ghi danh được thanh toán sau khi giữ chỗ hết hạn; vui lòng xem xét xử lý.",
                                Type = "PaymentReview",
                                LinkUrl = $"/admin/payments?stream=study_course&id={course.Id}",
                            });
                        }
                        db.MentorOutboxEvents.Add(new MentorOutboxEvent
                        {
                            EventKey = outboxKey,
                            AggregateType = "StudyCourse",
                            AggregateId = course.Id.ToString(CultureInfo.InvariantCulture),
                            EventType = "CohortLearningNotification",
                            EventVersion = 1,
                            PayloadJson = JsonSerializer.Serialize(new { Notifications = notifications }),
                            CreatedAtUtc = nowUtc,
                            AvailableAtUtc = nowUtc,
                        });
                    }
                    transitioned = true;
                }
                else
                {
                    course.PaymentStatus = "Expired";
                    course.Status = "PaymentExpired";
                    course.Audit.Add(new CourseAuditEntry
                    {
                        CourseId = course.Id,
                        Action = "SeatHoldExpired",
                        Detail = "Hết thời gian giữ chỗ thanh toán; chỗ đã được tự động giải phóng.",
                        At = nowUtc,
                    });
                    transitioned = true;
                    transitionedToExpired = true;
                }

                await db.SaveChangesAsync(token);
            }, ct);

            if (transitioned)
                processedCount++;

            if (transitionedToExpired && paymentClient is not null && orderCode > 0 && remoteStatus == "PENDING")
            {
                try
                {
                    await paymentClient.CancelPaymentLinkAsync(orderCode, "Hết thời gian giữ chỗ thanh toán", ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug(ex, "Lifecycle worker best-effort PayOS cancel failed for StudyCourse #{CourseId}.", candidate.Id);
                }
            }
        }

        if (processedCount > 0)
            logger.LogInformation("Processed {Count} stale StudyCourse seat hold(s).", processedCount);
    }

    private async Task ProcessEnrollmentDeadlinesAsync(IServiceProvider sp, CancellationToken ct)
    {
        var deadlineService = sp.GetService<ICohortEnrollmentDeadlineService>();
        if (deadlineService is null)
            return;

        var processed = await deadlineService.ProcessAllPastCutoffCohortsAsync(ct);
        if (processed > 0)
            logger.LogInformation("Processed enrollment deadlines for {Count} cohort(s).", processed);
    }
}
