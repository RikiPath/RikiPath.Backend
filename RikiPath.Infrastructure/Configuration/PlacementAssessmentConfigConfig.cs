using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration
{
    public class PlacementAssessmentConfigConfig : IEntityTypeConfiguration<PlacementAssessmentConfig>
    {
        public void Configure(EntityTypeBuilder<PlacementAssessmentConfig> builder)
        {
            builder.ToTable("PlacementAssessmentConfigs", t =>
            {
                t.HasCheckConstraint("CK_PlacementAssessmentConfigs_TimeLimitMinutes", "\"TimeLimitMinutes\" >= 1 AND \"TimeLimitMinutes\" <= 240");
                t.HasCheckConstraint("CK_PlacementAssessmentConfigs_MinSkillsForRadarChart", "\"MinSkillsForRadarChart\" >= 3");
            });

            builder.HasKey(x => x.Id);
            builder.Property(x => x.TimeLimitMinutes).HasDefaultValue(30);
            builder.Property(x => x.MinSkillsForRadarChart).HasDefaultValue(3);
            builder.Property(x => x.IsActive).HasDefaultValue(true);

            builder.HasOne(x => x.CertificateLevel)
                .WithMany(x => x.PlacementAssessmentConfigs)
                .HasForeignKey(x => x.CertificateLevelId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(x => x.IsDeleted)
                .IsUnique()
                .HasDatabaseName("UX_PlacementAssessmentConfigs_Default_Active")
                .HasFilter("\"CertificateLevelId\" IS NULL AND \"IsDeleted\" = false");

            builder.HasIndex(x => x.CertificateLevelId)
                .IsUnique()
                .HasDatabaseName("UX_PlacementAssessmentConfigs_Level_Active")
                .HasFilter("\"CertificateLevelId\" IS NOT NULL AND \"IsDeleted\" = false");

            builder.HasData(new PlacementAssessmentConfig
            {
                Id = 1,
                CertificateLevelId = null,
                TimeLimitMinutes = 30,
                MinSkillsForRadarChart = 3,
                IsActive = true,
                CreatedDate = new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc),
                IsDeleted = false,
            });
        }
    }
}
