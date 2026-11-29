using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration;

public sealed class ContentBankItemConfig : IEntityTypeConfiguration<ContentBankItem>
{
    public void Configure(EntityTypeBuilder<ContentBankItem> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.NaturalKey).IsRequired().HasMaxLength(500);
        builder.Property(x => x.PayloadJson).IsRequired().HasColumnType("jsonb");
        builder.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.OwnerUserId, x.EntityType, x.NaturalKey })
            .IsUnique().HasFilter("\"IsDeleted\" = false");
        builder.HasIndex(x => new { x.EntityType, x.TargetEntityId });
    }
}
