namespace RikiPath.Domain;

/// <summary>
/// Admin-authored recommendation criteria for a learner's JLPT starting level or PRE_N5 foundation band and target goal.
/// </summary>
public sealed class LearningPathCriteriaSet
{
    /// <summary>JLPT N5–N1, or PRE_N5 as the internal foundation start for an N5 target.</summary>
    public string StartingLevelCode { get; set; } = string.Empty;
    public string GoalLevelCode { get; set; } = string.Empty;
    public string? GoalDescription { get; set; }
    public List<string> GoalCriteria { get; set; } = [];
    public List<LearningPathSectionSkillCriteria> SectionSkillCriteria { get; set; } = [];
    public int AdminSkillWeightInfluencePercent { get; set; } = 30;
    public int VocabularyWeightPercent { get; set; } = 25;
    /// <summary>Legacy criteria default to 0 so their existing four-skill allocation remains valid.</summary>
    public int KanjiWeightPercent { get; set; }
    public int GrammarWeightPercent { get; set; } = 25;
    public int ReadingWeightPercent { get; set; } = 25;
    public int ListeningWeightPercent { get; set; } = 25;
    /// <summary>Weight for Writing (Kanji handwriting / composition), primarily used by Kanken.</summary>
    public int WritingWeightPercent { get; set; }
    /// <summary>Weight for Speaking (oral response / conversation), primarily used by JSST.</summary>
    public int SpeakingWeightPercent { get; set; }
    public List<string> FocusTopics { get; set; } = [];
    public List<string> AvoidTopics { get; set; } = [];
    public string? AdditionalInstructions { get; set; }
}

/// <summary>
/// Admin-authored target for one exam-section and language-skill combination.
/// TargetPlacementScorePercent is a target percentage of correct Placement answers, not an official scaled exam score.
/// </summary>
public sealed class LearningPathSectionSkillCriteria
{
    public string CertificateSectionCode { get; set; } = string.Empty;
    public string LanguageSkillCode { get; set; } = string.Empty;
    public int? TargetPlacementScorePercent { get; set; }
    public List<string> GoalCriteria { get; set; } = [];
}
