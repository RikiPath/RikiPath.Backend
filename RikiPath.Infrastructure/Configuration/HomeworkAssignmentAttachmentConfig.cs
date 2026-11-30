using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration;

public class HomeworkAssignmentAttachmentConfig : IEntityTypeConfiguration<HomeworkAssignmentAttachment>
{
    public void Configure(EntityTypeBuilder<HomeworkAssignmentAttachment> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasMaxLength(20).IsRequired();
        builder.Property(x => x.StorageReference).HasMaxLength(2000).IsRequired();
        builder.Property(x => x.FileName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
        builder.HasOne(x => x.HomeworkAssignment).WithMany(x => x.Attachments).HasForeignKey(x => x.HomeworkAssignmentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.HomeworkAssignmentId);
        builder.HasIndex(x => x.FileKey);
    }
}
