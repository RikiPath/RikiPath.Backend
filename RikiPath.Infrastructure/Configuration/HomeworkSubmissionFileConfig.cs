using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration;

public class HomeworkSubmissionFileConfig : IEntityTypeConfiguration<HomeworkSubmissionFile>
{
    public void Configure(EntityTypeBuilder<HomeworkSubmissionFile> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.StorageReference).HasMaxLength(2000).IsRequired();
        builder.Property(x => x.FileName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
        builder.HasOne(x => x.HomeworkSubmission).WithMany(x => x.Files).HasForeignKey(x => x.HomeworkSubmissionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.HomeworkSubmissionId);
        builder.HasIndex(x => x.FileKey);
    }
}
