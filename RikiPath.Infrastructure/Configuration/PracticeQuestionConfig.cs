using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration;

public class PracticeQuestionConfig : IEntityTypeConfiguration<PracticeQuestion>
{
    public void Configure(EntityTypeBuilder<PracticeQuestion> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.QuestionText).IsRequired();
        builder.Property(x => x.Points).HasDefaultValue(1d);
        builder.HasOne(x => x.PracticeExercise).WithMany(x => x.Questions).HasForeignKey(x => x.PracticeExerciseId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.ContentPassage).WithMany(x => x.PracticeQuestions)
            .HasForeignKey(x => x.ContentPassageId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(x => x.ContentPassageId);
    }
}
