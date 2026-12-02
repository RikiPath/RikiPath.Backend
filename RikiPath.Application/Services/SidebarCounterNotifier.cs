using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Hubs;
using RikiPath.Application.IServices;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

/// <summary>
/// Best-effort SignalR delivery of authoritative sidebar counter snapshots.
/// Never throws or aborts domain transactions.
/// </summary>
public sealed class SidebarCounterNotifier(
    IUnitOfWork unitOfWork,
    ISidebarCounterService counterService,
    IHubContext<NotificationHub>? hubContext = null) : ISidebarCounterNotifier
{
    public async Task NotifyUsersAsync(
        IEnumerable<int> userIds,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (hubContext is null)
            return;

        var targets = userIds.Where(id => id > 0).Distinct().ToList();
        if (targets.Count == 0)
            return;

        try
        {
            var users = await unitOfWork.UserAccounts.Query().AsNoTracking()
                .Where(u => targets.Contains(u.Id) && !u.IsDeleted)
                .Select(u => new { u.Id, u.Role })
                .ToListAsync(cancellationToken);
            foreach (var user in users)
            {
                try
                {
                    var result = await counterService.GetForUserAsync(user.Id, user.Role, cancellationToken);
                    if (!result.IsSuccess || result.Result is null)
                        continue;
                    await hubContext.Clients
                        .Group($"user_{user.Id}")
                        .SendAsync("SidebarCountersChanged", new { Reason = reason, Snapshot = result.Result }, cancellationToken);
                }
                catch
                {
                    // Other users can still receive their snapshot.
                }
            }
        }
        catch
        {
            // A failed best-effort notification cannot abort the business operation.
        }
    }

    public async Task NotifyAdminsAsync(string reason, CancellationToken cancellationToken = default)
    {
        if (hubContext is null)
            return;

        try
        {
            var adminIds = await unitOfWork.UserAccounts.Query()
                .AsNoTracking()
                .Where(u => u.Role == Role.Admin && !u.IsDeleted)
                .Select(u => u.Id)
                .ToListAsync(cancellationToken);

            if (adminIds.Count == 0)
                return;

            var result = await counterService.GetForUserAsync(adminIds[0], Role.Admin, cancellationToken);
            if (!result.IsSuccess || result.Result is null)
                return;

            var payload = new { Reason = reason, Snapshot = result.Result };
            foreach (var adminId in adminIds)
                await hubContext.Clients.Group($"user_{adminId}")
                    .SendAsync("SidebarCountersChanged", payload, cancellationToken);
        }
        catch
        {
            // Best-effort SignalR signal.
        }
    }
}
