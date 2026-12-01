using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration;

public sealed class MentorKpiPolicyConfig : IEntityTypeConfiguration<MentorKpiPolicy>
{
    public void Configure(EntityTypeBuilder<MentorKpiPolicy> b)
    {
        b.ToTable("MentorKpiPolicies", t =>
        {
            t.HasCheckConstraint("CK_MentorKpiPolicy_Percents",
                "\"MinimumPresencePercent\" > 0 AND \"MinimumPresencePercent\" <= 100"
                + " AND \"TeachingCompletionTargetPercent\" > 0 AND \"TeachingCompletionTargetPercent\" <= 100"
                + " AND \"GradingCompletionTargetPercent\" > 0 AND \"GradingCompletionTargetPercent\" <= 100"
                + " AND \"OnTimeResponseTargetPercent\" > 0 AND \"OnTimeResponseTargetPercent\" <= 100"
                + " AND \"PositiveReviewTargetPercent\" > 0 AND \"PositiveReviewTargetPercent\" <= 100");
            t.HasCheckConstraint("CK_MentorKpiPolicy_Homework", "\"HomeworkMinimumCount\" >= 0 AND \"HomeworkPerSessionCount\" > 0");
            t.HasCheckConstraint("CK_MentorKpiPolicy_Sla", "\"ResponseSlaHours\" > 0");
            t.HasCheckConstraint("CK_MentorKpiPolicy_Rating", "\"AverageRatingTarget\" >= 1 AND \"AverageRatingTarget\" <= 5");
            t.HasCheckConstraint("CK_MentorKpiPolicy_Month", "EXTRACT(DAY FROM \"EffectiveFromMonth\") = 1");
        });
        b.HasKey(x => x.Id);
        b.HasIndex(x => x.Version).IsUnique();
        b.HasIndex(x => x.EffectiveFromMonth).IsUnique().HasFilter("\"IsDeleted\" = FALSE");
        b.Property(x => x.MinimumPresencePercent).HasPrecision(5, 2);
        b.Property(x => x.TeachingCompletionTargetPercent).HasPrecision(5, 2);
        b.Property(x => x.GradingCompletionTargetPercent).HasPrecision(5, 2);
        b.Property(x => x.OnTimeResponseTargetPercent).HasPrecision(5, 2);
        b.Property(x => x.PositiveReviewTargetPercent).HasPrecision(5, 2);
        b.Property(x => x.AverageRatingTarget).HasPrecision(3, 2);
        b.Property(x => x.Note).HasMaxLength(500);
        b.Property(x => x.CreatedAtUtc).HasColumnType("timestamp with time zone");
        b.Property(x => x.DeletedAtUtc).HasColumnType("timestamp with time zone");
        b.HasOne(x => x.CreatedByAdmin).WithMany().HasForeignKey(x => x.CreatedByAdminId).OnDelete(DeleteBehavior.Restrict);

        // Phiên bản khởi tạo (baseline) — hiệu lực từ đầu năm 2026.
        b.HasData(new MentorKpiPolicy
        {
            Id = 1,
            Version = 1,
            EffectiveFromMonth = new DateOnly(2026, 1, 1),
            Note = "Phiên bản khởi tạo",
            CreatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        });
    }
}

public sealed class MentorTimesheetAdjustmentConfig : IEntityTypeConfiguration<MentorTimesheetAdjustment>
{
    public void Configure(EntityTypeBuilder<MentorTimesheetAdjustment> b)
    {
        b.ToTable("MentorTimesheetAdjustments", t =>
        {
            t.HasCheckConstraint("CK_MentorTimesheetAdjustment_Minutes", "\"NewConfirmedMinutes\" >= 0 AND \"PreviousConfirmedMinutes\" >= 0");
            t.HasCheckConstraint("CK_MentorTimesheetAdjustment_Status", "\"NewStatus\" IN ('Taught', 'Absent')");
        });
        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.CohortSessionId, x.CreatedAtUtc });
        b.HasIndex(x => x.MentorId);
        b.Property(x => x.PreviousStatus).HasMaxLength(32).IsRequired();
        b.Property(x => x.NewStatus).HasMaxLength(32).IsRequired();
        b.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        b.Property(x => x.Evidence).HasMaxLength(1000);
        b.Property(x => x.CreatedAtUtc).HasColumnType("timestamp with time zone");
        b.HasOne(x => x.CohortSession).WithMany().HasForeignKey(x => x.CohortSessionId).OnDelete(DeleteBehavior.Restrict);
    }
}
