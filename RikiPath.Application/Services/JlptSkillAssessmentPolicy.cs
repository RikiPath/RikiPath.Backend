using System.Text.RegularExpressions;
using RikiPath.Application.Responses.LearningPaths;
using RikiPath.Application.Responses.MockTests;
using RikiPath.Application.Responses.PlacementTests;

namespace RikiPath.Application.Services;

public enum JlptStudySkill { Vocabulary, Kanji, Grammar, Reading, Listening }

public static class JlptSkillAssessmentPolicy
{
    /// <summary>Official JLPT exam coverage remains four groups; Kanji is assessed separately for study planning.</summary>
    public static readonly IReadOnlyList<JlptStudySkill> RequiredJlptExamSkills =
        [JlptStudySkill.Vocabulary, JlptStudySkill.Grammar, JlptStudySkill.Reading, JlptStudySkill.Listening];

    internal static int EvidenceRank(string? code) =>
        string.Equals(code?.Trim(), "N1", StringComparison.OrdinalIgnoreCase) ? 5 : JlptCurriculum.Rank(code);

    public static JlptStudySkill? Classify(string? name, string? code = null)
    {
        if (string.Equals(code?.Trim(), "KANJI", StringComparison.OrdinalIgnoreCase))
            return JlptStudySkill.Kanji;

        var value = (name ?? string.Empty).Trim().ToLowerInvariant();
        // Combined/unknown sections cannot be split into independent evidence reliably.
        var matches = new List<JlptStudySkill>();
        if (value.Contains("vocab") || value.Contains("từ vựng") || value.Contains("tu vung") || value.Contains("語彙"))
            matches.Add(JlptStudySkill.Vocabulary);
        if (value.Contains("kanji") || value.Contains("hán tự") || value.Contains("han tu") || value.Contains("漢字"))
            matches.Add(JlptStudySkill.Kanji);
        if (value.Contains("grammar") || value.Contains("ngữ pháp") || value.Contains("ngu phap") || value.Contains("文法")) matches.Add(JlptStudySkill.Grammar);
        if (value.Contains("reading") || value.Contains("đọc") || value.Contains("doc hieu") || value.Contains("読解")) matches.Add(JlptStudySkill.Reading);
        if (value.Contains("listening") || value.Contains("nghe") || value.Contains("聴解")) matches.Add(JlptStudySkill.Listening);
        return matches.Distinct().Count() == 1 ? matches[0] : null;
    }

    public static string Label(JlptStudySkill skill) => skill switch
    {
        JlptStudySkill.Kanji => "Hán tự (Kanji)",
        JlptStudySkill.Vocabulary => "Từ vựng",
        JlptStudySkill.Grammar => "Ngữ pháp",
        JlptStudySkill.Reading => "Đọc hiểu",
        _ => "Nghe hiểu"
    };

    public static List<LearningPathSectionAssessmentResponse> Assess(PlacementTestResultResponse placement, string targetCode,
        IReadOnlyList<SectionResultItem>? skillEvidence = null,
        IReadOnlyDictionary<string, int>? minimumSamplesBySkill = null,
        double planningPassThresholdPercent = 80d,
        IReadOnlyDictionary<string, double>? minimumScorePercentBySkill = null)
    {
        const int defaultMinimumSample = PlacementAssessmentModePolicy.MinimumQuestionsPerSkillAndLevel;
        var passThreshold = Math.Clamp(planningPassThresholdPercent, 40d, 100d);
        return Enum.GetValues<JlptStudySkill>().Select(skill =>
        {
            var skillKey = skill.ToString().ToLowerInvariant();
            var minimumSample = minimumSamplesBySkill is not null && minimumSamplesBySkill.TryGetValue(skillKey, out var configuredMin) && configuredMin > 0
                ? configuredMin
                : defaultMinimumSample;
            var skillPassThreshold = minimumScorePercentBySkill is not null && minimumScorePercentBySkill.TryGetValue(skillKey, out var configuredThreshold)
                ? Math.Clamp(configuredThreshold, 0d, 100d)
                : passThreshold;
            var sections = (skillEvidence ?? placement.Sections).Where(section =>
                Classify(string.IsNullOrWhiteSpace(section.LanguageSkillName) ? section.SectionTitle : section.LanguageSkillName,
                    section.LanguageSkillCode) == skill &&
                (skill != JlptStudySkill.Listening || section.HasAudioEvidence == true) &&
                section.TotalCount > 0 && section.CorrectCount >= 0 && section.CorrectCount <= section.TotalCount).ToList();
            var levels = sections.Select(section =>
            {
                var code = section.JlptLevelName;
                if (EvidenceRank(code) == 0)
                    code = Regex.Match(section.SectionTitle.ToUpperInvariant(), @"\bN[1-5]\b").Value;
                // A legacy single-level snapshot is unambiguous; a mixed test's overall level is not.
                if (EvidenceRank(code) == 0 && placement.LevelBreakdowns.Count == 1)
                    code = placement.LevelBreakdowns[0].JlptLevelName;
                return new { Section = section, Code = (code ?? "").Trim().ToUpperInvariant() };
            }).Where(x => string.Equals(x.Code, targetCode, StringComparison.OrdinalIgnoreCase))
                .GroupBy(x => x.Code)
                .Select(group => new LearningPathSkillLevelEvidence
                {
                    LevelCode = group.Key,
                    CorrectCount = group.Sum(x => x.Section.CorrectCount),
                    TotalCount = group.Sum(x => x.Section.TotalCount),
                    ScorePercent = Math.Round(group.Sum(x => x.Section.CorrectCount) * 100d / group.Sum(x => x.Section.TotalCount), 2),
                    MinimumScorePercent = skillPassThreshold,
                    MeetsPlanningThreshold = group.Sum(x => x.Section.TotalCount) >= minimumSample &&
                        group.Sum(x => x.Section.CorrectCount) * 100d / group.Sum(x => x.Section.TotalCount) >= skillPassThreshold
                }).OrderBy(x => EvidenceRank(x.LevelCode)).ToList();
            var targetEvidence = levels.FirstOrDefault(level => level.LevelCode == targetCode && level.TotalCount >= minimumSample);
            var total = levels.Sum(x => x.TotalCount);
            var correct = levels.Sum(x => x.CorrectCount);
            var sufficient = targetEvidence is not null;
            var estimated = targetEvidence is { MeetsPlanningThreshold: true } ? targetCode : null;
            var belowN5Foundation = string.Equals(targetCode, "N5", StringComparison.OrdinalIgnoreCase)
                && targetEvidence is { MeetsPlanningThreshold: false };
            var result = new LearningPathSectionAssessmentResponse
            {
                SkillCode = skill.ToString().ToLowerInvariant(), Skill = Label(skill), SectionTitle = Label(skill),
                TargetLevelCode = targetCode, HasData = total > 0, HasSufficientEvidence = sufficient,
                EstimatedLevelCode = estimated, EstimatedLevelBand = belowN5Foundation ? "PRE_N5" : null,
                HighestTestedLevelCode = levels.LastOrDefault()?.LevelCode,
                RecommendedStudyLevelCode = targetEvidence is not null ? targetCode : null,
                CorrectCount = correct, TotalCount = total,
                ScorePercent = total > 0 ? Math.Round(correct * 100d / total, 2) : null,
                LevelBreakdowns = levels,
                Priority = !sufficient ? "needs_assessment" : estimated is null ? "high" : "maintenance"
            };
            result.Comment = (sufficient, estimated) switch
            {
                (false, _) => $"{result.Skill}: chưa đủ câu hỏi hợp lệ ở {targetCode} để ước lượng năng lực.",
                (_, null) when belowN5Foundation => $"{result.Skill}: kết quả ở N5 dưới ngưỡng nền tảng; nên bắt đầu bằng bài học cơ bản trước khi học theo lộ trình JLPT N5.",
                (_, null) => $"{result.Skill}: chưa đạt ngưỡng ở {targetCode}. Nên ôn lại kỹ năng này ở cùng cấp độ.",
                _ => $"{result.Skill}: kết quả phù hợp cấp {targetCode}.",
            };
            result.Recommendation = skill switch
            {
                JlptStudySkill.Kanji => "Luyện nhận diện Kanji, âm On/Kun, ý nghĩa và cách dùng chữ trong từ ghép theo cấp độ.",
                JlptStudySkill.Vocabulary => "Ôn từ vựng theo cấp độ, cách đọc Kanji trong từ và sử dụng từ trong ngữ cảnh.",
                JlptStudySkill.Grammar => "Củng cố cấu trúc còn yếu, luyện chọn mẫu câu, sắp xếp câu và ngữ pháp trong đoạn văn.",
                JlptStudySkill.Reading => "Luyện đọc từ đoạn ngắn đến dài, tìm ý chính, suy luận và tra cứu thông tin theo thời gian.",
                _ => "Luyện nghe nhiệm vụ, nắm ý chính và phản hồi theo mức phù hợp, đối chiếu bản lời thoại sau khi nghe."
            };
            return result;
        }).ToList();
    }
}
