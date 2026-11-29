using Microsoft.EntityFrameworkCore;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services.ContentAuthoring;

internal static class ContentBankOwnership
{
    internal static IQueryable<int> TargetIds(IUnitOfWork uow, int ownerId, ImportEntityType type) =>
        uow.ContentBankItems.Query().AsNoTracking()
            .Where(item => !item.IsDeleted && item.OwnerUserId == ownerId &&
                item.EntityType == type && item.TargetEntityId.HasValue)
            .Select(item => item.TargetEntityId!.Value);

    internal static Task<bool> OwnsAsync(IUnitOfWork uow, int ownerId, ImportEntityType type,
        int targetId, CancellationToken ct) =>
        uow.ContentBankItems.Query().AnyAsync(item => !item.IsDeleted && item.OwnerUserId == ownerId &&
            item.EntityType == type && item.TargetEntityId == targetId, ct);

    internal static async Task<ContentBankItem> UpsertAsync(IUnitOfWork uow, int ownerId,
        ImportEntityType type, string naturalKey, int targetId, string payloadJson,
        ContentApprovalStatus status, CancellationToken ct)
    {
        var item = await uow.ContentBankItems.Query().FirstOrDefaultAsync(entry => !entry.IsDeleted &&
            entry.OwnerUserId == ownerId && entry.EntityType == type && entry.NaturalKey == naturalKey, ct);
        item ??= await uow.ContentBankItems.Query().FirstOrDefaultAsync(entry => !entry.IsDeleted &&
            entry.OwnerUserId == ownerId && entry.EntityType == type && entry.TargetEntityId == targetId, ct);
        if (item is null)
        {
            item = new ContentBankItem { OwnerUserId = ownerId, EntityType = type, NaturalKey = naturalKey };
            await uow.ContentBankItems.AddAsync(item, ct);
        }
        item.TargetEntityId = targetId;
        item.PayloadJson = payloadJson;
        item.Status = status;
        return item;
    }
}
