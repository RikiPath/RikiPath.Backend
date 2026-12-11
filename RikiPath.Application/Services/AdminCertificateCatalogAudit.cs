using System.Text.Json;
using RikiPath.Domain.Entities;

namespace RikiPath.Application.Services;

internal static class AdminCertificateCatalogAudit
{
    public static Task WriteAsync(
        IUnitOfWork unitOfWork,
        int adminId,
        string entityType,
        int entityId,
        string action,
        object? before,
        object? after,
        CancellationToken ct)
        => unitOfWork.AdminAuditLogs.AddAsync(new AdminAuditLog
        {
            ActorUserId = adminId,
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
            AfterJson = after is null ? null : JsonSerializer.Serialize(after),
            CreatedAtUtc = DateTime.UtcNow,
        }, ct);
}
