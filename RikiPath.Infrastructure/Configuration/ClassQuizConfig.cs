using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration;

public sealed class ClassQuizConfig : IEntityTypeConfiguration<ClassQuiz>
{
    public void Configure(EntityTypeBuilder<ClassQuiz> b)
    {
        b.ToTable("ClassQuizzes", t =>
        {
            t.HasCheckConstraint("CK_ClassQuiz_TimeLimit", "\"TimeLimitMinutes\" BETWEEN 1 AND 240");
            t.HasCheckConstraint("CK_ClassQuiz_QuestionCount", "\"QuestionCount\" BETWEEN 1 AND 200");
            t.HasCheckConstraint("CK_ClassQuiz_Status", "\"Status\" IN ('Published','Cancelled')");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Title).HasMaxLength(200).IsRequired();
        b.Property(x => x.SkillCodes).HasMaxLength(100).IsRequired();
        b.Property(x => x.StructureKey).HasMaxLength(200).IsRequired();
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.Property(x => x.QuestionSnapshotJson).HasColumnType("text").IsRequired();
        b.Property(x => x.DueAtUtc).HasColumnType("timestamp with time zone");
        b.Property(x => x.PublishedAtUtc).HasColumnType("timestamp with time zone");
        b.Property(x => x.CreatedAtUtc).HasColumnType("timestamp with time zone");
        b.Property(x => x.Revision).IsConcurrencyToken();
        b.HasIndex(x => new { x.CohortId, x.IsDeleted, x.DueAtUtc });
        b.HasOne(x => x.Cohort).WithMany().HasForeignKey(x => x.CohortId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Mentor).WithMany().HasForeignKey(x => x.MentorId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.CertificateLevel).WithMany().HasForeignKey(x => x.CertificateLevelId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ClassQuizAssignmentConfig : IEntityTypeConfiguration<ClassQuizAssignment>
{
    public void Configure(EntityTypeBuilder<ClassQuizAssignment> b)
    {
        b.ToTable("ClassQuizAssignments");
        b.HasKey(x => x.Id);
        b.Property(x => x.AssignedAtUtc).HasColumnType("timestamp with time zone");
        b.Property(x => x.CompletedAtUtc).HasColumnType("timestamp with time zone");
        b.HasIndex(x => new { x.QuizId, x.LearnerId }).IsUnique();
        b.HasIndex(x => new { x.LearnerId, x.EnrollmentId });
        b.HasIndex(x => x.AttemptId).IsUnique().HasFilter("\"AttemptId\" IS NOT NULL");
        b.HasOne(x => x.Quiz).WithMany(x => x.Assignments).HasForeignKey(x => x.QuizId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Learner).WithMany().HasForeignKey(x => x.LearnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Enrollment).WithMany().HasForeignKey(x => x.EnrollmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Attempt).WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Restrict);
    }
}
