namespace RikiPath.Domain.Entities
{
    /// <summary>
    /// Per-skill rule within a PlacementAssessmentConfig controlling both exam question generation
    /// and post-assessment result chart display.
    /// </summary>
    public class PlacementAssessmentSkillConfig : Base
    {
        public int Id { get; set; }
        public int PlacementAssessmentConfigId { get; set; }
        public PlacementAssessmentConfig PlacementAssessmentConfig { get; set; } = null!;

        public int LanguageSkillId { get; set; }
        public LanguageSkill LanguageSkill { get; set; } = null!;

        public bool IncludeInAssessment { get; set; } = true;
        public int QuestionCount { get; set; }
        public int? PassageCount { get; set; }
        public int? QuestionsPerPassage { get; set; }
        public bool IsOptional { get; set; }
        public int MinimumQuestionsRequired { get; set; } = 3;
        public double MinimumScorePercent { get; set; } = 60d;
        public int AssessmentOrder { get; set; } = 1;

        public bool ShowOnResultChart { get; set; } = true;
        public bool ShowAsZeroWhenMissing { get; set; }
        public int ChartDisplayOrder { get; set; } = 1;
    }
}
