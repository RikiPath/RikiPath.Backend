using Microsoft.EntityFrameworkCore;
using System.Net;

using Microsoft.AspNetCore.SignalR;

using RikiPath.Application.Common;
using RikiPath.Application.Helpers;

using RikiPath.Application.Hubs;

using RikiPath.Application.IServices;

using RikiPath.Application.Responses;

using RikiPath.Application.Responses.Notifications;

using RikiPath.Domain.Entities;

namespace RikiPath.Application.Services

{

    // Cung cấp dịch vụ thông báo người dùng và đồng bộ thời gian thực qua SignalR

    public class NotificationService(

        IUnitOfWork unitOfWork,

        IClaimService claimService,

        IHubContext<NotificationHub>? hubContext = null,

        IFcmPushService? fcmPushService = null) : INotificationService

    {

        public async Task<ApiResponse<PagedResult<NotificationResponse>>> GetMyNotificationsAsync(

            bool onlyUnread, int page, int pageSize, CancellationToken cancellationToken, bool onlyActionable = false)

        {

            try

            {

                var userId = claimService.GetUserClaim().Id;

                if (page < 1) page = 1;

                if (pageSize < 1 || pageSize > 100) pageSize = 20;

                if (onlyActionable)
                {
                    var actionable = await GetResolvedActionableResponsesAsync(userId, onlyUnread, cancellationToken);
                    var pageItems = actionable
                        .Skip((page - 1) * pageSize)
                        .Take(pageSize)
                        .ToList();

                    return ApiResponse<PagedResult<NotificationResponse>>.Success(new PagedResult<NotificationResponse>
                    {
                        Page = page,
                        PageSize = pageSize,
                        TotalCount = actionable.Count,
                        Items = pageItems,
                    });
                }

                var (items, total) = await unitOfWork.Notifications.GetByUserAsync(userId, onlyUnread, page, pageSize);
                var enriched = await NotificationSemanticResolver.EnrichAsync(unitOfWork, userId, items, cancellationToken);

                var result = new PagedResult<NotificationResponse>

                {

                    Page = page,

                    PageSize = pageSize,

                    TotalCount = total,

                    Items = enriched,

                };

                return ApiResponse<PagedResult<NotificationResponse>>.Success(result);

            }

            catch (Exception ex)

            {

                return ApiResponse<PagedResult<NotificationResponse>>.Fail(

                    "Không thể tải danh sách thông báo.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));

            }

        }

        public async Task<ApiResponse<int>> GetActionableCountAsync(CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var actionable = await GetResolvedActionableResponsesAsync(userId, onlyUnread: false, cancellationToken);
                return ApiResponse<int>.Success(actionable.Count);
            }
            catch (Exception ex)
            {
                return ApiResponse<int>.Fail(
                    "Không thể tải số lượng thông báo cần xử lý.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        private async Task<List<NotificationResponse>> GetResolvedActionableResponsesAsync(
            int userId,
            bool onlyUnread,
            CancellationToken cancellationToken)
        {
            var candidateQuery = NotificationVisibilityPolicy.Visible(unitOfWork.Notifications.Query())
                .AsNoTracking()
                .Where(n => n.UserId == userId
                    && (NotificationSemanticResolver.ActionableCandidateTypes.Contains(n.Type)
                        || (n.LinkUrl != null && n.LinkUrl.StartsWith("/daily-srs"))));

            if (onlyUnread)
                candidateQuery = candidateQuery.Where(n => !n.IsRead);

            var candidates = await candidateQuery
                .OrderByDescending(n => n.CreatedDate)
                .Take(250)
                .ToListAsync(cancellationToken);

            var enriched = await NotificationSemanticResolver.EnrichAsync(unitOfWork, userId, candidates, cancellationToken);
            return NotificationSemanticResolver.FilterActiveActionable(enriched);
        }

        public async Task<ApiResponse<int>> GetUnreadCountAsync(CancellationToken cancellationToken)

        {

            try

            {

                var userId = claimService.GetUserClaim().Id;

                var count = await unitOfWork.Notifications.CountUnreadAsync(userId);

                return ApiResponse<int>.Success(count);

            }

            catch (Exception ex)

            {

                return ApiResponse<int>.Fail(

                    "Không thể đếm thông báo chưa đọc.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));

            }

        }

        public async Task<ApiResponse> MarkAsReadAsync(int notificationId, CancellationToken cancellationToken)

        {

            try

            {

                var userId = claimService.GetUserClaim().Id;

                var notification = await unitOfWork.Notifications.GetByIdAsync(notificationId);

                if (notification is null)

                    return ApiResponse.NotFound($"Không tìm thấy thông báo Id = {notificationId}.");

                if (notification.UserId != userId)

                    return ApiResponse.Fail("Thông báo này không thuộc về bạn.", HttpStatusCode.Forbidden);

                if (!notification.IsRead)

                {

                    notification.IsRead = true;

                    unitOfWork.Notifications.Update(notification);

                    await unitOfWork.SaveChangesAsync();

                    if (hubContext is not null)

                    {

                        try

                        {

                            var userGroup = $"user_{userId}";

                            await hubContext.Clients.Group(userGroup).SendAsync("NotificationRead", notificationId, cancellationToken);

                            var unreadCount = await unitOfWork.Notifications.CountUnreadAsync(userId);

                            await hubContext.Clients.Group(userGroup).SendAsync("UnreadCountChanged", unreadCount, cancellationToken);

                        }

                        catch

                        {

                            // SignalR broadcast error is non-blocking

                        }

                    }

                }

                return ApiResponse.Success();

            }

            catch (Exception ex)

            {

                return ApiResponse.Fail(

                    "Không thể đánh dấu đã đọc.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));

            }

        }

        public async Task<ApiResponse> MarkAsUnreadAsync(int notificationId, CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                var notification = await unitOfWork.Notifications.GetByIdAsync(notificationId);
                if (notification is null)
                    return ApiResponse.NotFound($"Không tìm thấy thông báo Id = {notificationId}.");
                if (notification.UserId != userId)
                    return ApiResponse.Fail("Thông báo này không thuộc về bạn.", HttpStatusCode.Forbidden);

                if (notification.IsRead)
                {
                    notification.IsRead = false;
                    unitOfWork.Notifications.Update(notification);
                    await unitOfWork.SaveChangesAsync();

                    if (hubContext is not null)
                    {
                        try
                        {
                            var userGroup = $"user_{userId}";
                            await hubContext.Clients.Group(userGroup).SendAsync("NotificationUnread", notificationId, cancellationToken);
                            var unreadCount = await unitOfWork.Notifications.CountUnreadAsync(userId);
                            await hubContext.Clients.Group(userGroup).SendAsync("UnreadCountChanged", unreadCount, cancellationToken);
                        }
                        catch
                        {
                            // SignalR broadcast error is non-blocking
                        }
                    }
                }

                return ApiResponse.Success();
            }
            catch (Exception ex)
            {
                return ApiResponse.Fail(
                    "Không thể đánh dấu chưa đọc.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        public async Task<ApiResponse> MarkAllAsReadAsync(CancellationToken cancellationToken)
        {
            try
            {
                var userId = claimService.GetUserClaim().Id;
                // Server-side cutoff prevents concurrently arriving notifications from being marked read accidentally.
                var cutoffUtc = DateTime.UtcNow;
                await unitOfWork.Notifications.MarkAllAsReadAsync(userId, cutoffUtc);

                if (hubContext is not null)
                {
                    try
                    {
                        var userGroup = $"user_{userId}";
                        var remainingUnread = await unitOfWork.Notifications.CountUnreadAsync(userId);
                        await hubContext.Clients.Group(userGroup).SendAsync("NotificationsMarkedAllRead", cutoffUtc, cancellationToken);
                        await hubContext.Clients.Group(userGroup).SendAsync("UnreadCountChanged", remainingUnread, cancellationToken);
                    }
                    catch
                    {
                        // SignalR broadcast error is non-blocking
                    }
                }

                return ApiResponse.Success();
            }
            catch (Exception ex)
            {
                return ApiResponse.Fail(
                    "Không thể đánh dấu tất cả đã đọc.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        public async Task CreateNotificationAsync(string title, string message, string type, CancellationToken cancellationToken)

        {

            try

            {

                if (NotificationVisibilityPolicy.IsSuppressed(type, title)) return;

                var userId = claimService.GetUserClaim().Id;

                var user = await unitOfWork.UserAccounts.GetByIdAsync(userId);

                if (user is null || !user.SystemNotificationsEnabled)

                    return;

                var notification = new Notification

                {

                    UserId = userId,

                    Title = title,

                    Message = message,

                    Type = type,

                    IsRead = false,

                    CreatedDate = DateTime.UtcNow,

                };

                await unitOfWork.Notifications.AddAsync(notification);

                await unitOfWork.SaveChangesAsync();

                if (hubContext is not null)

                {

                    try

                    {

                        var userGroup = $"user_{userId}";

                        await hubContext.Clients.Group(userGroup).SendAsync("NotificationReceived", MapToResponse(notification), cancellationToken);

                        var unreadCount = await unitOfWork.Notifications.CountUnreadAsync(userId);

                        await hubContext.Clients.Group(userGroup).SendAsync("UnreadCountChanged", unreadCount, cancellationToken);

                        var actionableList = await GetResolvedActionableResponsesAsync(userId, onlyUnread: false, cancellationToken);

                        await hubContext.Clients.Group(userGroup).SendAsync("ActionableCountChanged", actionableList.Count, cancellationToken);

                    }

                    catch

                    {

                        // best-effort SignalR push

                    }

                }

                if (fcmPushService is not null)

                {

                    try

                    {

                        var fcmPayload = new FcmPushPayload

                        {

                            Title = title,

                            Body = message,

                            Data = new Dictionary<string, string>

                            {

                                ["type"] = type,

                                ["notificationId"] = notification.Id.ToString(),

                                ["click_action"] = "FLUTTER_NOTIFICATION_CLICK"

                            }

                        };

                        await fcmPushService.SendPushToUserAsync(userId, fcmPayload, cancellationToken);

                    }

                    catch

                    {

                        // FCM push failure is non-blocking

                    }

                }

            }

            catch

            {

                // best-effort

            }

        }

                public async Task<ApiResponse<NotificationResponse>> SendNotificationToUserAsync(
            int targetUserId,
            string title,
            string message,
            string type,
            string? linkUrl,
            CancellationToken cancellationToken,
            string? idempotencyKey = null)
        {
            try
            {
                // Old queued outbox events must not recreate retired session notices.
                if (NotificationVisibilityPolicy.IsSuppressed(type, title))
                    return ApiResponse<NotificationResponse>.Success(new NotificationResponse
                    {
                        Title = title, Message = message, Type = type, LinkUrl = linkUrl,
                        IsRead = false, CreatedAt = DateTime.UtcNow,
                    });

                var targetUser = await unitOfWork.UserAccounts.GetByIdAsync(targetUserId, cancellationToken);
                if (targetUser is not null && !NotificationPreferenceHelper.ShouldDeliverInApp(targetUser, type))
                {
                    return ApiResponse<NotificationResponse>.Success(new NotificationResponse
                    {
                        Title = title,
                        Message = message,
                        Type = type,
                        LinkUrl = linkUrl,
                        IsRead = false,
                        CreatedAt = DateTime.UtcNow,
                    });
                }

                Notification? notification = null;

                // 1. Precise idempotency check via IdempotencyKey (e.g. from outbox dispatcher)
                if (!string.IsNullOrEmpty(idempotencyKey))
                {
                    notification = await unitOfWork.Notifications.FirstOrDefaultAsync(
                        n => n.IdempotencyKey == idempotencyKey,
                        cancellationToken);
                }
                else if (!string.IsNullOrEmpty(linkUrl))
                {
                    // Narrow fallback heuristic when caller did not supply an idempotency key:
                    // match exact message too so distinct legitimate events on the same entity are never suppressed.
                    var cutoff = DateTime.UtcNow.AddMinutes(-2);
                    notification = await unitOfWork.Notifications.FirstOrDefaultAsync(
                        n => n.UserId == targetUserId &&
                             n.Type == type &&
                             n.Title == title &&
                             n.Message == message &&
                             n.LinkUrl == linkUrl &&
                             n.CreatedDate >= cutoff,
                        cancellationToken);
                }

                var isNewNotification = notification is null;
                if (isNewNotification)
                {
                    notification = new Notification
                    {
                        UserId = targetUserId,
                        Title = title,
                        Message = message,
                        Type = type,
                        LinkUrl = linkUrl,
                        IsRead = false,
                        CreatedDate = DateTime.UtcNow,
                        IdempotencyKey = idempotencyKey,
                    };

                    try
                    {
                        await unitOfWork.Notifications.AddAsync(notification);
                        await unitOfWork.SaveChangesAsync();
                    }
                    catch (DbUpdateException) when (!string.IsNullOrEmpty(idempotencyKey))
                    {
                        // Concurrency protection: If a concurrent worker race-inserted the same idempotency key,
                        // handle the unique constraint gracefully and retrieve the winning canonical notification.
                        notification = await unitOfWork.Notifications.FirstOrDefaultAsync(
                            n => n.IdempotencyKey == idempotencyKey,
                            cancellationToken);
                        isNewNotification = false;
                    }
                }

                var response = await NotificationSemanticResolver.EnrichOneAsync(unitOfWork, notification!, cancellationToken);

                // 2. Broadcast SignalR ONLY for new notifications (never rebroadcast duplicate toast or badge increments on outbox retry)
                if (isNewNotification && hubContext is not null)
                {
                    try
                    {
                        var userGroup = $"user_{targetUserId}";
                        await hubContext.Clients.Group(userGroup).SendAsync("NotificationReceived", response, cancellationToken);
                        var unreadCount = await unitOfWork.Notifications.CountUnreadAsync(targetUserId);
                        await hubContext.Clients.Group(userGroup).SendAsync("UnreadCountChanged", unreadCount, cancellationToken);
                        var actionableList = await GetResolvedActionableResponsesAsync(targetUserId, onlyUnread: false, cancellationToken);
                        await hubContext.Clients.Group(userGroup).SendAsync("ActionableCountChanged", actionableList.Count, cancellationToken);
                    }
                    catch
                    {
                        // best-effort SignalR push
                    }
                }

                // 3. Per-Device FCM push delivery and tracking:
                if (fcmPushService is not null)
                {
                    try
                    {
                        var deliveredTokensSet = new HashSet<string>(StringComparer.Ordinal);
                        if (!string.IsNullOrEmpty(notification!.DeliveredTokens))
                        {
                            var tokens = notification.DeliveredTokens.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                            foreach (var tok in tokens) deliveredTokensSet.Add(tok);
                        }

                        var activeTokens = await unitOfWork.UserDeviceTokens.GetActiveTokensByUserIdAsync(targetUserId, cancellationToken);
                        var pendingTokens = activeTokens
                            .Select(t => t.FcmToken.Trim())
                            .Where(t => !string.IsNullOrEmpty(t) && !deliveredTokensSet.Contains(t))
                            .Distinct()
                            .ToList();

                        var fcmPayload = new FcmPushPayload
                        {
                            Title = NotificationDisplayNormalizer.Normalize(title),
                            Body = NotificationDisplayNormalizer.Normalize(message),
                            Data = new Dictionary<string, string>
                            {
                                ["type"] = type,
                                ["linkUrl"] = linkUrl ?? string.Empty,
                                ["notificationId"] = notification.Id.ToString(),
                                ["click_action"] = "FLUTTER_NOTIFICATION_CLICK"
                            }
                        };

                        if (!string.IsNullOrEmpty(linkUrl))
                        {
                            if (linkUrl.Contains("/bookings/"))
                            {
                                var segs = linkUrl.Split('/');
                                if (segs.Length > 0 && int.TryParse(segs[^1], out var bId))
                                {
                                    fcmPayload.Data["bookingId"] = bId.ToString();
                                    fcmPayload.Data["screen"] = "booking_detail";
                                }
                            }
                            else if (linkUrl.Contains("/meetings/"))
                            {
                                var segs = linkUrl.Split('/');
                                if (segs.Length > 0 && int.TryParse(segs[^1], out var mId))
                                {
                                    fcmPayload.Data["meetingId"] = mId.ToString();
                                    fcmPayload.Data["screen"] = "meeting_room";
                                }
                            }
                        }

                        FcmSendResult? pushResult = null;
                        if (pendingTokens.Count > 0)
                        {
                            pushResult = await fcmPushService.SendPushToTokensAsync(pendingTokens, fcmPayload, cancellationToken);

                            // Record newly delivered tokens to prevent re-delivering on retry
                            var newlyDelivered = pushResult.SuccessfulTokens.Count > 0
                                ? pushResult.SuccessfulTokens
                                : (pushResult.Success ? pendingTokens : new List<string>());

                            var updatedTokens = false;
                            foreach (var tok in newlyDelivered)
                            {
                                if (deliveredTokensSet.Add(tok))
                                {
                                    updatedTokens = true;
                                }
                            }

                            if (updatedTokens)
                            {
                                try
                                {
                                    notification.DeliveredTokens = string.Join(";", deliveredTokensSet);
                                    unitOfWork.Notifications.Update(notification);
                                    await unitOfWork.SaveChangesAsync();
                                }
                                catch (DbUpdateConcurrencyException)
                                {
                                    var fresh = await unitOfWork.Notifications.GetByIdAsync(notification.Id);
                                    if (fresh is not null)
                                    {
                                        if (!string.IsNullOrEmpty(fresh.DeliveredTokens))
                                        {
                                            var tokens = fresh.DeliveredTokens.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                                            foreach (var tok in tokens) deliveredTokensSet.Add(tok);
                                        }
                                        fresh.DeliveredTokens = string.Join(";", deliveredTokensSet);
                                        unitOfWork.Notifications.Update(fresh);
                                        await unitOfWork.SaveChangesAsync();
                                    }
                                }
                            }
                        }
                        else if (deliveredTokensSet.Count == 0 && activeTokens.Count == 0)
                        {
                            // If user has no tokens in repository (or in test mocks where SendPushToUserAsync is configured directly):
                            pushResult = await fcmPushService.SendPushToUserAsync(targetUserId, fcmPayload, cancellationToken);
                        }

                        if (pushResult is not null && pushResult.HasDeferredRetry)
                        {
                            response.HasDeferredPushRetry = true;
                            response.PushBackoffSeconds = pushResult.RecommendedBackoffSeconds;
                        }
                    }
                    catch
                    {
                        // FCM push failure is non-blocking
                    }
                }

                return ApiResponse<NotificationResponse>.Success(response);
            }
            catch (Exception ex)
            {
                return ApiResponse<NotificationResponse>.Fail(
                    "Không thể gửi thông báo tới người dùng.", HttpStatusCode.InternalServerError, errors: BuildDebugErrors(ex));
            }
        }

        public async Task BroadcastPersistedNotificationAsync(Notification notification, CancellationToken cancellationToken = default)
        {
            if (notification is null || notification.UserId <= 0 || hubContext is null
                || NotificationVisibilityPolicy.IsSuppressed(notification.Type, notification.Title))
                return;

            try
            {
                var userGroup = $"user_{notification.UserId}";
                var response = await NotificationSemanticResolver.EnrichOneAsync(unitOfWork, notification, cancellationToken);
                await hubContext.Clients.Group(userGroup).SendAsync("NotificationReceived", response, cancellationToken);
                var unreadCount = await unitOfWork.Notifications.CountUnreadAsync(notification.UserId);
                await hubContext.Clients.Group(userGroup).SendAsync("UnreadCountChanged", unreadCount, cancellationToken);
                var actionableList = await GetResolvedActionableResponsesAsync(notification.UserId, onlyUnread: false, cancellationToken);
                await hubContext.Clients.Group(userGroup).SendAsync("ActionableCountChanged", actionableList.Count, cancellationToken);
            }
            catch
            {
                // Best-effort SignalR delivery after DB commit; authoritative history remains in PostgreSQL.
            }
        }

        private static NotificationResponse MapToResponse(Notification n)
        {
            var resolved = NotificationSemanticResolver.ClassifySingle(n);
            return new()
            {
                Id = n.Id,
                Title = resolved.ResolvedTitle ?? NotificationDisplayNormalizer.Normalize(n.Title),
                Message = NotificationDisplayNormalizer.Normalize(n.Message),
                Type = n.Type,
                LinkUrl = n.LinkUrl,
                IsRead = n.IsRead,
                CreatedAt = n.CreatedDate ?? DateTime.UtcNow,
                SemanticCategory = resolved.SemanticCategory,
                ActionRequired = resolved.ActionRequired,
                ActionStatus = resolved.ActionStatus,
                EntityType = resolved.EntityType,
                EntityId = resolved.EntityId,
                EntityStatus = resolved.EntityStatus,
                EntityStatusLabel = resolved.EntityStatusLabel,
                EntityExists = resolved.EntityExists,
            };
        }

        private static List<string> BuildDebugErrors(Exception ex)

        {

            var errors = new List<string> { $"{ex.GetType().Name}: {ex.Message}" };

            if (ex.InnerException is not null)

                errors.Add($"Inner: {ex.InnerException.Message}");

#if DEBUG

            if (!string.IsNullOrEmpty(ex.StackTrace))

                errors.Add(ex.StackTrace);

#endif

            return errors;

        }

    }

}
