using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration;

public sealed class StudyCohortMentorInvitationConfig : IEntityTypeConfiguration<StudyCohortMentorInvitation>
{
    public void Configure(EntityTypeBuilder<StudyCohortMentorInvitation> b)
    {
        b.ToTable("StudyCohortMentorInvitations", t =>
        {
            t.HasCheckConstraint("CK_CohortMentorInvitation_DeclineReason",
                "\"Status\" <> 'Declined' OR length(btrim(coalesce(\"DeclineReason\", ''))) > 0");
            t.HasCheckConstraint("CK_CohortMentorInvitation_ChangeReason",
                "\"Status\" <> 'ChangeRequested' OR length(btrim(coalesce(\"ChangeReason\", ''))) > 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Status).HasMaxLength(24).IsConcurrencyToken();
        b.Property(x => x.DeclineReason).HasMaxLength(1000);
        b.Property(x => x.ChangeReason).HasMaxLength(1000);
        b.Property(x => x.AssignmentReason).HasMaxLength(1000);
        b.Property(x => x.Revision).IsConcurrencyToken();
        b.Property(x => x.CreatedAtUtc).HasColumnType("timestamp with time zone");
        b.Property(x => x.RespondedAtUtc).HasColumnType("timestamp with time zone");
        b.HasIndex(x => x.IdempotencyKey).IsUnique();
        b.HasIndex(x => x.CohortId).IsUnique().HasFilter("\"Status\" = 'Pending'");
        b.HasIndex(x => new { x.MentorId, x.Status });
        b.HasOne(x => x.Cohort).WithMany().HasForeignKey(x => x.CohortId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Mentor).WithMany().HasForeignKey(x => x.MentorId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.AssignedByAdmin).WithMany().HasForeignKey(x => x.AssignedByAdminId).OnDelete(DeleteBehavior.Restrict);
    }
}
