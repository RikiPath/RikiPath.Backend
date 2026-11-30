using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration;

public class ContentPassageConfig : IEntityTypeConfiguration<ContentPassage>
{
    public void Configure(EntityTypeBuilder<ContentPassage> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.PassageCode).IsRequired().HasMaxLength(80);
        builder.Property(x => x.Title).IsRequired().HasMaxLength(300);
        builder.Property(x => x.Instructions).HasMaxLength(1000);
        builder.Property(x => x.ListeningSection).HasMaxLength(120);
        builder.Property(x => x.AudioTranscript).HasColumnType("text");
        builder.Property(x => x.PlaybackPolicyJson).HasColumnType("jsonb");
        builder.Property(x => x.SourceReference).HasMaxLength(300);
        builder.Property(x => x.AiProvenanceJson).HasColumnType("jsonb");
        builder.Property(x => x.ContentFingerprint).IsRequired().HasMaxLength(64);
        // Retain legacy publication columns created by the canonical migrations.
        // Review state now lives in ContentApprovalRequests/ContentBankItems.
        builder.Property<int>("PublishStatus");
        builder.Property<DateTime?>("PublishedAt").HasColumnType("timestamp without time zone");

        // ContentPassage chỉ có hai quan hệ:
        // MockTestSection (1) -> ContentPassage (N),
        // ContentPassage (1) -> MockQuestion (N).
        builder.HasOne(x => x.MockTestSection)
            .WithMany(x => x.Passages)
            .HasForeignKey(x => x.MockTestSectionId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(x => x.PassageIdentity);
        builder.HasIndex(x => x.ContentFingerprint);
        builder.HasIndex(x => x.MockTestSectionId);
    }
}
