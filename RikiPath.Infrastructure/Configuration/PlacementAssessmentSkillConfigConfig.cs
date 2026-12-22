using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RikiPath.Domain.Entities;

namespace RikiPath.Infrastructure.Configuration
{
    public class PlacementAssessmentSkillConfigConfig : IEntityTypeConfiguration<PlacementAssessmentSkillConfig>
    {
        public void Configure(EntityTypeBuilder<PlacementAssessmentSkillConfig> builder)
        {
            builder.ToTable("PlacementAssessmentSkillConfigs", t =>
            {
                t.HasCheckConstraint("CK_PlacementAssessmentSkillConfigs_QuestionCount", "\"QuestionCount\" >= 0");
                t.HasCheckConstraint("CK_PlacementAssessmentSkillConfigs_MinimumQuestionsRequired", "\"MinimumQuestionsRequired\" >= 0");
                t.HasCheckConstraint("CK_PlacementAssessmentSkillConfigs_MinimumScorePercent", "\"MinimumScorePercent\" >= 0 AND \"MinimumScorePercent\" <= 100");
                t.HasCheckConstraint("CK_PlacementAssessmentSkillConfigs_PassageCount", "\"PassageCount\" IS NULL OR \"PassageCount\" >= 1");
                t.HasCheckConstraint("CK_PlacementAssessmentSkillConfigs_QuestionsPerPassage", "\"QuestionsPerPassage\" IS NULL OR \"QuestionsPerPassage\" >= 1");
                t.HasCheckConstraint("CK_PlacementAssessmentSkillConfigs_AssessmentOrder", "\"AssessmentOrder\" >= 1");
                t.HasCheckConstraint("CK_PlacementAssessmentSkillConfigs_ChartDisplayOrder", "\"ChartDisplayOrder\" >= 1");
            });

            builder.HasKey(x => x.Id);
            builder.Property(x => x.IncludeInAssessment).HasDefaultValue(true);
            builder.Property(x => x.MinimumQuestionsRequired).HasDefaultValue(3);
            builder.Property(x => x.MinimumScorePercent).HasDefaultValue(60d);
            builder.Property(x => x.AssessmentOrder).HasDefaultValue(1);
            builder.Property(x => x.ShowOnResultChart).HasDefaultValue(true);
            builder.Property(x => x.ChartDisplayOrder).HasDefaultValue(1);

            builder.HasOne(x => x.PlacementAssessmentConfig)
                .WithMany(x => x.Skills)
                .HasForeignKey(x => x.PlacementAssessmentConfigId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(x => x.LanguageSkill)
                .WithMany(x => x.PlacementAssessmentSkillConfigs)
                .HasForeignKey(x => x.LanguageSkillId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(x => new { x.PlacementAssessmentConfigId, x.LanguageSkillId })
                .IsUnique()
                .HasDatabaseName("UX_PlacementAssessmentSkillConfigs_Config_Skill_Active")
                .HasFilter("\"IsDeleted\" = false");

            var seededAt = new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc);
            builder.HasData(
                new PlacementAssessmentSkillConfig
                {
                    Id = 1,
                    PlacementAssessmentConfigId = 1,
                    LanguageSkillId = 1, // Vocabulary
                    IncludeInAssessment = true,
                    QuestionCount = 10,
                    PassageCount = null,
                    QuestionsPerPassage = null,
                    IsOptional = false,
                    MinimumQuestionsRequired = 3,
                    MinimumScorePercent = 60d,
                    AssessmentOrder = 1,
                    ShowOnResultChart = true,
                    ShowAsZeroWhenMissing = false,
                    ChartDisplayOrder = 1,
                    CreatedDate = seededAt,
                    IsDeleted = false,
                },
                new PlacementAssessmentSkillConfig
                {
                    Id = 2,
                    PlacementAssessmentConfigId = 1,
                    LanguageSkillId = 2, // Kanji
                    IncludeInAssessment = true,
                    QuestionCount = 6,
                    PassageCount = null,
                    QuestionsPerPassage = null,
                    IsOptional = true,
                    MinimumQuestionsRequired = 3,
                    MinimumScorePercent = 60d,
                    AssessmentOrder = 2,
                    ShowOnResultChart = true,
                    ShowAsZeroWhenMissing = true,
                    ChartDisplayOrder = 2,
                    CreatedDate = seededAt,
                    IsDeleted = false,
                },
                new PlacementAssessmentSkillConfig
                {
                    Id = 3,
                    PlacementAssessmentConfigId = 1,
                    LanguageSkillId = 3, // Grammar
                    IncludeInAssessment = true,
                    QuestionCount = 10,
                    PassageCount = null,
                    QuestionsPerPassage = null,
                    IsOptional = false,
                    MinimumQuestionsRequired = 3,
                    MinimumScorePercent = 60d,
                    AssessmentOrder = 3,
                    ShowOnResultChart = true,
                    ShowAsZeroWhenMissing = false,
                    ChartDisplayOrder = 3,
                    CreatedDate = seededAt,
                    IsDeleted = false,
                },
                new PlacementAssessmentSkillConfig
                {
                    Id = 4,
                    PlacementAssessmentConfigId = 1,
                    LanguageSkillId = 5, // Reading
                    IncludeInAssessment = true,
                    QuestionCount = 6,
                    PassageCount = 2,
                    QuestionsPerPassage = 3,
                    IsOptional = false,
                    MinimumQuestionsRequired = 3,
                    MinimumScorePercent = 60d,
                    AssessmentOrder = 4,
                    ShowOnResultChart = true,
                    ShowAsZeroWhenMissing = false,
                    ChartDisplayOrder = 4,
                    CreatedDate = seededAt,
                    IsDeleted = false,
                },
                new PlacementAssessmentSkillConfig
                {
                    Id = 5,
                    PlacementAssessmentConfigId = 1,
                    LanguageSkillId = 4, // Listening
                    IncludeInAssessment = true,
                    QuestionCount = 6,
                    PassageCount = null,
                    QuestionsPerPassage = null,
                    IsOptional = false,
                    MinimumQuestionsRequired = 3,
                    MinimumScorePercent = 60d,
                    AssessmentOrder = 5,
                    ShowOnResultChart = true,
                    ShowAsZeroWhenMissing = false,
                    ChartDisplayOrder = 5,
                    CreatedDate = seededAt,
                    IsDeleted = false,
                });
        }
    }
}
