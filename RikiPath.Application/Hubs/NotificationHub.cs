using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Common;
using RikiPath.Application.Helpers;

namespace RikiPath.Application.Hubs;

[Authorize]
public class NotificationHub(IUnitOfWork? unitOfWork = null) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var userId = TryGetUserId();
        if (userId.HasValue)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, $"user_{userId.Value}");
            await PushCountsToCallerAsync(userId.Value);
        }
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = TryGetUserId();
        if (userId.HasValue)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"user_{userId.Value}");
        }
        await base.OnDisconnectedAsync(exception);
    }

    public async Task RequestSync()
    {
        var userId = TryGetUserId();
        if (userId.HasValue)
        {
            await PushCountsToCallerAsync(userId.Value);
        }
    }

    private async Task PushCountsToCallerAsync(int userId)
    {
        if (unitOfWork is null) return;
        var unreadCount = await unitOfWork.Notifications.CountUnreadAsync(userId);
        await Clients.Caller.SendAsync("UnreadCountChanged", unreadCount);

        var candidates = await NotificationVisibilityPolicy.Visible(unitOfWork.Notifications.Query())
            .AsNoTracking()
            .Where(n => n.UserId == userId
                && (NotificationSemanticResolver.ActionableCandidateTypes.Contains(n.Type)
                    || (n.LinkUrl != null && n.LinkUrl.StartsWith("/daily-srs"))))
            .OrderByDescending(n => n.CreatedDate)
            .Take(250)
            .ToListAsync();
        var enriched = await NotificationSemanticResolver.EnrichAsync(unitOfWork, userId, candidates);
        var actionableCount = NotificationSemanticResolver.FilterActiveActionable(enriched).Count;
        await Clients.Caller.SendAsync("ActionableCountChanged", actionableCount);
    }

    private int? TryGetUserId()
    {
        var raw = Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? Context.User?.FindFirst("sub")?.Value
            ?? Context.User?.FindFirst("userId")?.Value
            ?? Context.User?.FindFirst("id")?.Value;
        return int.TryParse(raw, out var id) ? id : null;
    }
}
