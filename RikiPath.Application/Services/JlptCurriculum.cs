using RikiPath.Domain.Entities;

namespace RikiPath.Application.Services;

/// <summary>Supported learner roadmap levels and canonical skill mappings, ordered from foundational to advanced.</summary>
internal static class JlptCurriculum
{
    public static int Rank(string? code) => code?.Trim().ToUpperInvariant() switch
    {
        "N5" => 1,
        "N4" => 2,
        "N3" => 3,
        "N2" => 4,
        "N1" => 5,
        _ => 0,
    };

    /// <summary>Adaptive and standard study roadmap levels (N5-N2).</summary>
    public static bool IsSupportedStudyLevel(string? code) => Rank(code) is >= 1 and <= 4;

    public static string CertificateFamily(string? code)
    {
        var normalized = (code ?? string.Empty).Trim().ToUpperInvariant();
        if (normalized.StartsWith("KANKEN ", StringComparison.Ordinal))
            normalized = normalized["KANKEN ".Length..].Trim();
        if (normalized.StartsWith("JSST ", StringComparison.Ordinal))
            normalized = normalized["JSST ".Length..].Trim();

        if (normalized is "10-KYU" or "9-KYU" or "8-KYU" or "7-KYU" or "6-KYU" or "5-KYU")
            return "KANKEN";
        if (normalized is "LV1-3" or "LV4-6" or "LV7-8" or "LV9-10")
            return "JSST";
        return "JLPT";
    }

    public static int CertificateRank(string? code)
    {
        var normalized = (code ?? string.Empty).Trim().ToUpperInvariant();
        if (normalized.StartsWith("KANKEN ", StringComparison.Ordinal))
            normalized = normalized["KANKEN ".Length..].Trim();
        if (normalized.StartsWith("JSST ", StringComparison.Ordinal))
            normalized = normalized["JSST ".Length..].Trim();

        return normalized switch
        {
            "N5" => 1,
            "N4" => 2,
            "N3" => 3,
            "N2" => 4,
            "N1" => 5,
            "10-KYU" => 1,
            "9-KYU" => 2,
            "8-KYU" => 3,
            "7-KYU" => 4,
            "6-KYU" => 5,
            "5-KYU" => 6,
            "LV1-3" => 1,
            "LV4-6" => 2,
            "LV7-8" => 3,
            "LV9-10" => 4,
            _ => 0,
        };
    }

    /// <summary>Supported study roadmap levels across JLPT (N5–N2), Kanken (10-kyu–5-kyu), and JSST (LV1-3–LV9-10).</summary>
    public static bool IsSupportedRoadmapLevel(string? code)
    {
        var family = CertificateFamily(code);
        var rank = CertificateRank(code);
        return family switch
        {
            "KANKEN" => rank is >= 1 and <= 6,
            "JSST" => rank is >= 1 and <= 4,
            _ => rank is >= 1 and <= 4,
        };
    }

    public static bool IsValidSpan(CertificateLevel starting, CertificateLevel target)
        => Rank(starting.Code) > 0 && Rank(target.Code) >= Rank(starting.Code);

    public static bool IsValidRoadmapSpan(CertificateLevel starting, CertificateLevel target)
        => string.Equals(CertificateFamily(starting.Code), CertificateFamily(target.Code), StringComparison.Ordinal)
           && CertificateRank(starting.Code) > 0
           && CertificateRank(target.Code) >= CertificateRank(starting.Code);

    public static IReadOnlyList<string> CanonicalSkillsForLevel(string? code) => CertificateFamily(code) switch
    {
        "KANKEN" => ["kanji", "writing"],
        "JSST" => ["listening", "speaking"],
        _ => ["vocabulary", "kanji", "grammar", "reading", "listening"],
    };

    public static string ResolveSkillCode(int? skillId, string? skillCode, string? skillName)
    {
        var normalizedCode = skillCode?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(normalizedCode))
        {
            return normalizedCode switch
            {
                "VOCABULARY" => "vocabulary",
                "KANJI" => "kanji",
                "GRAMMAR" => "grammar",
                "LISTENING" => "listening",
                "READING" => "reading",
                "WRITING" => "writing",
                "SPEAKING" => "speaking",
                _ => normalizedCode.ToLowerInvariant(),
            };
        }

        if (skillId is >= 1 and <= 5)
        {
            return skillId.Value switch
            {
                1 => "vocabulary",
                2 => "kanji",
                3 => "grammar",
                4 => "listening",
                5 => "reading",
                _ => "vocabulary",
            };
        }

        var trimmedName = (skillName ?? string.Empty).Trim();
        if (trimmedName.Contains("kanji", StringComparison.OrdinalIgnoreCase)
            || trimmedName.Contains("hán tự", StringComparison.OrdinalIgnoreCase)
            || trimmedName.Contains("han tu", StringComparison.OrdinalIgnoreCase)
            || trimmedName.Contains("漢字", StringComparison.Ordinal))
        {
            return "kanji";
        }
        if (trimmedName.Contains("writing", StringComparison.OrdinalIgnoreCase)
            || trimmedName.Contains("luyện viết", StringComparison.OrdinalIgnoreCase)
            || trimmedName.Contains("viết", StringComparison.OrdinalIgnoreCase))
        {
            return "writing";
        }
        if (trimmedName.Contains("speaking", StringComparison.OrdinalIgnoreCase)
            || trimmedName.Contains("luyện nói", StringComparison.OrdinalIgnoreCase)
            || trimmedName.Contains("nói", StringComparison.OrdinalIgnoreCase))
        {
            return "speaking";
        }

        return JlptSkillAssessmentPolicy.Classify(skillName)?.ToString().ToLowerInvariant()
            ?? (skillId.HasValue ? $"skill-{skillId.Value}" : "vocabulary");
    }

    public static JlptStudySkill? ResolveStudyGroup(int? skillId, string? skillCode, string? skillName)
    {
        return ResolveSkillCode(skillId, skillCode, skillName) switch
        {
            "vocabulary" => JlptStudySkill.Vocabulary,
            "kanji" => JlptStudySkill.Kanji,
            "grammar" => JlptStudySkill.Grammar,
            "reading" => JlptStudySkill.Reading,
            "listening" => JlptStudySkill.Listening,
            _ => JlptSkillAssessmentPolicy.Classify(skillName),
        };
    }

    public static string SkillLabel(string skillCode) => skillCode?.Trim().ToLowerInvariant() switch
    {
        "vocabulary" => "Từ vựng",
        "kanji" => "Hán tự (Kanji)",
        "grammar" => "Ngữ pháp",
        "reading" => "Đọc hiểu",
        "listening" => "Nghe hiểu",
        "writing" => "Luyện viết (Kanji)",
        "speaking" => "Luyện nói (Speaking)",
        _ => skillCode ?? string.Empty,
    };
}
