using RikiPath.Domain.Enums;

namespace RikiPath.Domain.Entities;

/// <summary>Private content-author workspace entry; review history belongs to ContentApprovalRequest.</summary>
public sealed class ContentBankItem : Base
{
    public int Id { get; set; }
    public int OwnerUserId { get; set; }
    public UserAccount Owner { get; set; } = null!;
    public ImportEntityType EntityType { get; set; }
    public string NaturalKey { get; set; } = string.Empty;
    public int? TargetEntityId { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public ContentApprovalStatus Status { get; set; } = ContentApprovalStatus.Draft;
    public Guid? LatestBatchId { get; set; }
}
