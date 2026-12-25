using System.Text;
using System.Text.Json;
using RikiPath.Application.IClients;
using RikiPath.Application.Responses.Practice;
using RikiPath.Domain;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

/// <summary>
/// Bộ kiểm chứng đầu ra AI dùng chung giữa chấm bài thực tế (PracticeSubmissionService)
/// và chạy kiểm định bộ mẫu chuẩn của Admin (AiEvaluationBenchmarkService).
/// Không hardcode prompt, tiêu chí hay thang band — toàn bộ đọc từ AiRuntimeSettings do Admin cấu hình.
/// </summary>
public static class AiEvaluationVerificationHelper
{
    private const string LegacyKanjiEssayCriterionName = "Chính tả & cách dùng Kanji";

    private static readonly string[] EnglishTellSigns =
    [
        " the ", " and ", " you ", " your ", " is ", " are ", " with ", " this ", " that ",
        " for ", " have ", " has ", " will ", " should ", " grammar ", " vocabulary ",
    ];

    public sealed record ParsedGradingVerification(
        GradingResultResponse Result,
        int HallucinatedCorrectionsFiltered,
        List<string> Warnings);

    private sealed record GradingAiResponse(
        double OverallScore,
        List<GradingCriterionResponse>? Criteria,
        List<string>? Strengths,
        List<string>? Improvements,
        List<EssayCorrectionResponse>? Corrections,
        List<NaturalExpressionSuggestionResponse>? NaturalExpressions);

    private sealed record SpeakingAiResponse(
        List<GradingCriterionResponse>? Criteria,
        List<string>? Strengths,
        List<string>? Improvements,
        List<EssayCorrectionResponse>? Corrections,
        List<NaturalExpressionSuggestionResponse>? NaturalExpressions);

    public static string StripCodeFence(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var s = raw.Trim();
        if (!s.StartsWith("```", StringComparison.Ordinal)) return s;

        var firstNewLine = s.IndexOf('\n');
        var lastFence = s.LastIndexOf("```", StringComparison.Ordinal);
        if (firstNewLine >= 0 && lastFence > firstNewLine)
            return s[(firstNewLine + 1)..lastFence].Trim();
        if (firstNewLine >= 0)
            return s[(firstNewLine + 1)..].Trim();
        return s;
    }

    public static IReadOnlyList<EssayCriterionConfig> GetEffectiveWritingCriteria(AiPromptTemplatesSettings prompts) =>
        prompts.EssayScoringCriteria is { Count: > 0 }
            ? prompts.EssayScoringCriteria
            : AiPromptTemplatesSettings.CreateDefaultEssayCriteria();

    public static IReadOnlyList<SpeakingCriterionConfig> GetEffectiveSpeakingCriteria(AiPromptTemplatesSettings prompts) =>
        prompts.SpeakingScoringCriteria is { Count: > 0 }
            ? prompts.SpeakingScoringCriteria
            : AiPromptTemplatesSettings.CreateDefaultSpeakingCriteria();

    public static IReadOnlyList<SpeakingCriterionConfig> GetSpeakingCriteriaBySource(
        AiPromptTemplatesSettings prompts,
        string source) =>
        GetEffectiveSpeakingCriteria(prompts)
            .Where(c => string.Equals(
                NormalizeEvaluationSource(c.EvaluationSource),
                NormalizeEvaluationSource(source),
                StringComparison.OrdinalIgnoreCase))
            .ToList();

    public static string NormalizeEvaluationSource(string? source) =>
        string.Equals(source?.Trim(), SpeakingCriterionConfig.SourceAudio, StringComparison.OrdinalIgnoreCase)
            ? SpeakingCriterionConfig.SourceAudio
            : SpeakingCriterionConfig.SourceTranscript;

    public static GradingBandResponse? ResolveBand(
        double score,
        IReadOnlyList<GradingBandConfig>? bands,
        string? referenceStandard)
    {
        if (bands is null || bands.Count == 0 || !double.IsFinite(score))
            return null;

        var clamped = Math.Clamp(score, 0d, 100d);
        var ordered = bands
            .Where(b => b is not null && !string.IsNullOrWhiteSpace(b.Code) && !string.IsNullOrWhiteSpace(b.Label))
            .OrderBy(b => b.MinScore)
            .ThenBy(b => b.MaxScore)
            .ToList();
        if (ordered.Count == 0)
            return null;

        var matched = ordered.FirstOrDefault(b => clamped >= b.MinScore && clamped <= b.MaxScore)
            ?? ordered.LastOrDefault(b => clamped >= b.MinScore)
            ?? ordered[0];

        return new GradingBandResponse
        {
            Code = matched.Code.Trim(),
            Label = matched.Label.Trim(),
            MinScore = matched.MinScore,
            MaxScore = matched.MaxScore,
            Descriptor = matched.Descriptor?.Trim() ?? string.Empty,
            ReferenceStandard = string.IsNullOrWhiteSpace(referenceStandard) ? null : referenceStandard.Trim(),
        };
    }

    public static string BuildEffectiveEssaySystemPrompt(AiPromptTemplatesSettings prompts)
    {
        var basePrompt = string.IsNullOrWhiteSpace(prompts.EssayGradingSystemPrompt)
            ? AiPromptTemplatesSettings.DefaultEssayGradingSystemPrompt
            : prompts.EssayGradingSystemPrompt.Trim();
        var criteria = GetEffectiveWritingCriteria(prompts);
        var bands = prompts.WritingScoringBands is { Count: > 0 }
            ? prompts.WritingScoringBands
            : AiPromptTemplatesSettings.CreateDefaultWritingBands();

        var sb = new StringBuilder(basePrompt);
        var hasExplicitKanjiCriterion = criteria.Any(c =>
            c.Name.Contains("Kanji", StringComparison.OrdinalIgnoreCase)
            || c.Name.Contains("Hán tự", StringComparison.OrdinalIgnoreCase));
        sb.AppendLine();
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(prompts.WritingReferenceStandard))
            sb.AppendLine($"[KHUNG TIÊU CHÍ THAM CHIẾU DO ADMIN CẤU HÌNH]: {prompts.WritingReferenceStandard.Trim()}");
        if (hasExplicitKanjiCriterion)
            sb.AppendLine("[LƯU Ý TIÊU CHÍ KANJI]: Bộ tiêu chí hiện tại (VD: chuẩn Kanken) CÓ chấm điểm trực tiếp cho tiêu chí Kanji/Hán tự. Hãy chấm điểm chính xác tiêu chí Kanji theo thang điểm và trọng số bên dưới (bỏ qua quy tắc cấm chấm điểm Kanji ở prompt chung).");
        sb.AppendLine("[DANH SÁCH TIÊU CHÍ CHẤM BÀI VIẾT BẮT BUỘC DO ADMIN CẤU HÌNH]");
        sb.AppendLine($"Phải trả đúng {criteria.Count} tiêu chí với chính xác tên sau:");
        foreach (var c in criteria)
        {
            var desc = string.IsNullOrWhiteSpace(c.Description) ? string.Empty : $" — Mô tả: {c.Description.Trim()}";
            sb.AppendLine($"- \"{c.Name.Trim()}\": thang điểm 0–{c.MaxScore:0.##}, trọng số {c.WeightPercent}%{desc}");
        }
        sb.AppendLine("overallScore quy đổi thang 0-100 theo đúng trọng số các tiêu chí ở trên.");
        AppendBandGuide(sb, bands);
        return sb.ToString();
    }

    public static string BuildEffectiveSpeakingTranscriptSystemPrompt(AiPromptTemplatesSettings prompts)
    {
        var basePrompt = string.IsNullOrWhiteSpace(prompts.SpeakingTranscriptSystemPrompt)
            ? AiPromptTemplatesSettings.DefaultSpeakingTranscriptSystemPrompt
            : prompts.SpeakingTranscriptSystemPrompt.Trim();
        var transcriptCriteria = GetSpeakingCriteriaBySource(prompts, SpeakingCriterionConfig.SourceTranscript);
        var bands = prompts.SpeakingScoringBands is { Count: > 0 }
            ? prompts.SpeakingScoringBands
            : AiPromptTemplatesSettings.CreateDefaultSpeakingBands();

        var sb = new StringBuilder(basePrompt);
        sb.AppendLine();
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(prompts.SpeakingReferenceStandard))
            sb.AppendLine($"[KHUNG TIÊU CHÍ THAM CHIẾU DO ADMIN CẤU HÌNH]: {prompts.SpeakingReferenceStandard.Trim()}");
        if (transcriptCriteria.Count > 0)
        {
            sb.AppendLine("[DANH SÁCH TIÊU CHÍ CHẤM BÀI NÓI (PHẦN BẢN CHÉP LỜI) BẮT BUỘC DO ADMIN CẤU HÌNH]");
            sb.AppendLine($"Phải trả đúng {transcriptCriteria.Count} tiêu chí sau trong mảng criteria với chính xác tên:");
            foreach (var c in transcriptCriteria)
            {
                var desc = string.IsNullOrWhiteSpace(c.Description) ? string.Empty : $" — Mô tả: {c.Description.Trim()}";
                sb.AppendLine($"- \"{c.Name.Trim()}\": thang điểm 0–{c.MaxScore:0.##}, trọng số {c.WeightPercent}%{desc}");
            }
        }
        else
        {
            sb.AppendLine("[LƯU Ý]: Admin không cấu hình tiêu chí chấm điểm cho phần Bản chép lời; trả mảng criteria rỗng [].");
        }
        AppendBandGuide(sb, bands);
        return sb.ToString();
    }

    public static string BuildEffectiveSpeakingAudioSystemPrompt(AiPromptTemplatesSettings prompts)
    {
        var basePrompt = string.IsNullOrWhiteSpace(prompts.SpeakingAudioSystemPrompt)
            ? AiPromptTemplatesSettings.DefaultSpeakingAudioSystemPrompt
            : prompts.SpeakingAudioSystemPrompt.Trim();
        var audioCriteria = GetSpeakingCriteriaBySource(prompts, SpeakingCriterionConfig.SourceAudio);
        var bands = prompts.SpeakingScoringBands is { Count: > 0 }
            ? prompts.SpeakingScoringBands
            : AiPromptTemplatesSettings.CreateDefaultSpeakingBands();

        var sb = new StringBuilder(basePrompt);
        sb.AppendLine();
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(prompts.SpeakingReferenceStandard))
            sb.AppendLine($"[KHUNG TIÊU CHÍ THAM CHIẾU DO ADMIN CẤU HÌNH]: {prompts.SpeakingReferenceStandard.Trim()}");
        if (audioCriteria.Count > 0)
        {
            sb.AppendLine("[DANH SÁCH TIÊU CHÍ CHẤM BÀI NÓI (PHẦN ÂM THANH) BẮT BUỘC DO ADMIN CẤU HÌNH]");
            sb.AppendLine($"Phải trả đúng {audioCriteria.Count} tiêu chí sau trong mảng criteria với chính xác tên:");
            foreach (var c in audioCriteria)
            {
                var desc = string.IsNullOrWhiteSpace(c.Description) ? string.Empty : $" — Mô tả: {c.Description.Trim()}";
                sb.AppendLine($"- \"{c.Name.Trim()}\": thang điểm 0–{c.MaxScore:0.##}, trọng số {c.WeightPercent}%{desc}");
            }
        }
        else
        {
            sb.AppendLine("[LƯU Ý]: Admin không cấu hình tiêu chí chấm điểm cho phần Âm thanh; trả mảng criteria rỗng [].");
        }
        AppendBandGuide(sb, bands);
        return sb.ToString();
    }

    private static void AppendBandGuide(StringBuilder sb, IReadOnlyList<GradingBandConfig>? bands)
    {
        if (bands is null || bands.Count == 0) return;
        sb.AppendLine();
        sb.AppendLine("[THANG BAND THAM CHIẾU DO ADMIN CẤU HÌNH (BACKEND TỰ QUY ĐỔI TỪ ĐIỂM TỔNG 0–100)]");
        foreach (var b in bands.OrderBy(x => x.MinScore))
        {
            var desc = string.IsNullOrWhiteSpace(b.Descriptor) ? string.Empty : $" — {b.Descriptor.Trim()}";
            sb.AppendLine($"- {b.Label.Trim()} [{b.Code.Trim()}] ({b.MinScore:0.#}–{b.MaxScore:0.#} điểm){desc}");
        }
    }

    public static string BuildGradingUserPrompt(
        string essayText, SubmissionType type, string certificateLevelCode, string? topic)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(certificateLevelCode))
            sb.AppendLine($"[ĐỘ KHÓ THAM CHIẾU CỦA BÀI LUYỆN]: {certificateLevelCode}");
        if (!string.IsNullOrWhiteSpace(topic))
            sb.AppendLine($"[ĐỀ BÀI]: {topic.Trim()}");
        else if (type == SubmissionType.Speaking)
            sb.AppendLine("[CHẾ ĐỘ]: Luyện nói tự do (học viên tự chọn chủ đề)");
        sb.AppendLine("\n[BÀI LÀM CỦA HỌC VIÊN]");
        sb.AppendLine(essayText);
        return sb.ToString();
    }

    public static bool LooksEnglish(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var padded = " " + text.ToLowerInvariant() + " ";
        return EnglishTellSigns.Count(sign => padded.Contains(sign, StringComparison.Ordinal)) >= 2;
    }

    public static string NormalizeForGrounding(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var normalized = text.Normalize(NormalizationForm.FormKC);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (char.IsWhiteSpace(ch) || ch is '「' or '」' or '『' or '』' or '"' or '\'' or '“' or '”' or '‘' or '’'
                or '。' or '、' or '.' or ',' or '!' or '?' or '！' or '？')
                continue;
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    public static (List<EssayCorrectionResponse> Grounded, int FilteredCount) FilterUngroundedCorrections(
        IReadOnlyList<EssayCorrectionResponse>? corrections,
        string sourceText,
        bool enforceGrounding)
    {
        if (corrections is null || corrections.Count == 0)
            return ([], 0);
        if (!enforceGrounding)
            return ([.. corrections], 0);

        var normalizedSource = NormalizeForGrounding(sourceText);
        if (string.IsNullOrEmpty(normalizedSource))
            return ([.. corrections], 0);

        var grounded = new List<EssayCorrectionResponse>(corrections.Count);
        var filtered = 0;

        foreach (var item in corrections)
        {
            if (item is null) continue;
            var normOriginal = NormalizeForGrounding(item.Original);
            if (string.IsNullOrEmpty(normOriginal))
            {
                filtered++;
                continue;
            }
            if (normalizedSource.Contains(normOriginal, StringComparison.Ordinal))
            {
                grounded.Add(item);
            }
            else
            {
                filtered++;
            }
        }

        return (grounded, filtered);
    }

    public static ParsedGradingVerification? TryParseAndVerify(
        string rawJson,
        SubmissionType type,
        string sourceText,
        AiPromptTemplatesSettings prompts,
        AiEvaluationGuardrailsSettings guardrails,
        out string? error)
    {
        var warnings = new List<string>();
        try
        {
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            if (type == SubmissionType.Speaking)
            {
                var feedback = JsonSerializer.Deserialize<SpeakingAiResponse>(rawJson, options);
                if (feedback?.Strengths is null || feedback.Improvements is null || feedback.Corrections is null)
                {
                    error = "thiếu nhận xét ngữ pháp hoặc từ vựng";
                    return null;
                }

                var transcriptCriteria = GetSpeakingCriteriaBySource(prompts, SpeakingCriterionConfig.SourceTranscript);
                var verifiedCriteria = new List<GradingCriterionResponse>();
                if (transcriptCriteria.Count > 0)
                {
                    if (feedback.Criteria is null || feedback.Criteria.Count != transcriptCriteria.Count
                        || feedback.Criteria.Any(c => c is null || string.IsNullOrWhiteSpace(c.Name))
                        || transcriptCriteria.Any(required => feedback.Criteria.Count(c =>
                            string.Equals(c.Name.Trim(), required.Name.Trim(), StringComparison.OrdinalIgnoreCase)) != 1))
                    {
                        var names = string.Join(", ", transcriptCriteria.Select(c => $"\"{c.Name.Trim()}\""));
                        error = $"phải trả đúng {transcriptCriteria.Count} tiêu chí bài nói phần Bản chép lời do Admin cấu hình ({names})";
                        return null;
                    }

                    foreach (var cfg in transcriptCriteria)
                    {
                        var match = feedback.Criteria.Single(c =>
                            string.Equals(c.Name.Trim(), cfg.Name.Trim(), StringComparison.OrdinalIgnoreCase));
                        var maxScore = cfg.MaxScore > 0 ? cfg.MaxScore : 10d;
                        if (match.Score < 0 || match.Score > maxScore)
                        {
                            error = $"điểm tiêu chí \"{cfg.Name.Trim()}\" phải trong khoảng 0-{maxScore:0.##}";
                            return null;
                        }
                        verifiedCriteria.Add(new GradingCriterionResponse
                        {
                            Name = cfg.Name.Trim(),
                            Score = Math.Round(match.Score, 1, MidpointRounding.AwayFromZero),
                            MaxScore = maxScore,
                            WeightPercent = cfg.WeightPercent,
                            EvaluationSource = SpeakingCriterionConfig.SourceTranscript,
                            Comment = match.Comment?.Trim() ?? string.Empty,
                        });
                    }
                }

                var feedbackTexts = feedback.Strengths.Concat(feedback.Improvements)
                    .Concat(feedback.Corrections.Select(c => c.Reason))
                    .Concat(verifiedCriteria.Select(c => c.Comment))
                    .Concat((feedback.NaturalExpressions ?? []).Select(n => n.Explanation));
                if (feedbackTexts.Any(LooksEnglish))
                {
                    error = "nhận xét lẫn tiếng Anh, phải viết hoàn toàn bằng tiếng Việt";
                    return null;
                }

                var (groundedSpeaking, filteredSpeaking) = FilterUngroundedCorrections(
                    feedback.Corrections, sourceText, guardrails.EnforceCorrectionGrounding);
                if (filteredSpeaking > 0)
                {
                    warnings.Add($"Đã lọc bỏ {filteredSpeaking} gợi ý sửa lỗi không khớp nguyên văn bản chép lời (kiểm chứng Grounding).");
                }

                var provisionalScore = ComputeWeightedScore(verifiedCriteria);
                var speakingBands = prompts.SpeakingScoringBands is { Count: > 0 }
                    ? prompts.SpeakingScoringBands
                    : AiPromptTemplatesSettings.CreateDefaultSpeakingBands();
                var awardedBand = provisionalScore.HasValue
                    ? ResolveBand(provisionalScore.Value, speakingBands, prompts.SpeakingReferenceStandard)
                    : null;

                error = null;
                return new ParsedGradingVerification(
                    new GradingResultResponse
                    {
                        OverallScore = provisionalScore,
                        AwardedBand = awardedBand,
                        ReferenceStandard = string.IsNullOrWhiteSpace(prompts.SpeakingReferenceStandard)
                            ? null : prompts.SpeakingReferenceStandard.Trim(),
                        Criteria = verifiedCriteria,
                        Strengths = feedback.Strengths,
                        Improvements = feedback.Improvements,
                        Corrections = groundedSpeaking,
                        NaturalExpressions = feedback.NaturalExpressions ?? [],
                        EvaluationMode = "transcript_only",
                        GradedAt = DateTime.UtcNow,
                        VerificationStatus = warnings.Count > 0 ? "NeedsReview" : "Verified",
                        ConfidenceLevel = warnings.Count > 0 ? "Medium" : "High",
                        VerificationWarnings = warnings.Count > 0 ? warnings : null,
                    },
                    filteredSpeaking,
                    warnings);
            }

            var configuredCriteria = GetEffectiveWritingCriteria(prompts);

            var parsed = JsonSerializer.Deserialize<GradingAiResponse>(rawJson, options);
            if (parsed is null || parsed.Criteria is null || parsed.Criteria.Count == 0)
            {
                error = "thiếu danh sách tiêu chí chấm điểm";
                return null;
            }
            if (parsed.Criteria.Count != configuredCriteria.Count
                || parsed.Criteria.Any(criterion => criterion is null || string.IsNullOrWhiteSpace(criterion.Name))
                || configuredCriteria.Any(required => parsed.Criteria.Count(criterion =>
                    string.Equals(criterion.Name.Trim(), required.Name.Trim(), StringComparison.OrdinalIgnoreCase)) != 1))
            {
                var names = string.Join(", ", configuredCriteria.Select(c => $"\"{c.Name}\""));
                error = $"phải trả đúng {configuredCriteria.Count} tiêu chí do Admin cấu hình ({names})";
                return null;
            }
            if (parsed.OverallScore is < 0 or > 100)
            {
                error = "overallScore phải trong khoảng 0-100";
                return null;
            }

            var verifiedWritingCriteria = new List<GradingCriterionResponse>(configuredCriteria.Count);
            double weightedSum = 0d;
            double totalWeight = 0d;
            foreach (var cfg in configuredCriteria)
            {
                var match = parsed.Criteria.Single(c =>
                    string.Equals(c.Name.Trim(), cfg.Name.Trim(), StringComparison.OrdinalIgnoreCase));
                var maxScore = cfg.MaxScore > 0 ? cfg.MaxScore : 10d;
                if (match.Score < 0 || match.Score > maxScore)
                {
                    error = $"điểm tiêu chí \"{cfg.Name}\" phải trong khoảng 0-{maxScore:0.##}";
                    return null;
                }
                var weight = cfg.WeightPercent > 0 ? cfg.WeightPercent : 1;
                weightedSum += (match.Score / maxScore) * 100d * weight;
                totalWeight += weight;
                verifiedWritingCriteria.Add(new GradingCriterionResponse
                {
                    Name = cfg.Name.Trim(),
                    Score = Math.Round(match.Score, 1, MidpointRounding.AwayFromZero),
                    MaxScore = maxScore,
                    WeightPercent = cfg.WeightPercent,
                    Comment = match.Comment?.Trim() ?? string.Empty,
                });
            }

            var hasExplicitKanjiCriterion = configuredCriteria.Any(c =>
                c.Name.Contains("Kanji", StringComparison.OrdinalIgnoreCase)
                || c.Name.Contains("Hán tự", StringComparison.OrdinalIgnoreCase));
            var effectiveWritingPrompt = string.IsNullOrWhiteSpace(prompts.EssayGradingSystemPrompt)
                ? AiPromptTemplatesSettings.DefaultEssayGradingSystemPrompt
                : prompts.EssayGradingSystemPrompt;
            if (!hasExplicitKanjiCriterion && effectiveWritingPrompt.Contains("Cách dùng Kanji:", StringComparison.OrdinalIgnoreCase))
            {
                var kanjiAssessmentCount = (parsed.Strengths ?? [])
                    .Concat(parsed.Improvements ?? [])
                    .Count(text => text?.TrimStart().StartsWith("Cách dùng Kanji:", StringComparison.OrdinalIgnoreCase) == true);
                if (kanjiAssessmentCount != 1)
                {
                    error = "phải có đúng một nhận xét định tính bắt đầu bằng 'Cách dùng Kanji:' trong strengths hoặc improvements, không chấm điểm";
                    return null;
                }
            }

            var allTexts = verifiedWritingCriteria.Select(c => c.Comment)
                .Concat(parsed.Strengths ?? [])
                .Concat(parsed.Improvements ?? [])
                .Concat((parsed.Corrections ?? []).Select(c => c.Reason))
                .Concat((parsed.NaturalExpressions ?? []).Select(n => n.Explanation));
            if (allTexts.Any(LooksEnglish))
            {
                error = "nhận xét lẫn tiếng Anh, phải viết hoàn toàn bằng tiếng Việt";
                return null;
            }

            var deterministicScore = totalWeight > 0
                ? Math.Round(weightedSum / totalWeight, 1, MidpointRounding.AwayFromZero)
                : 0d;
            var formulaDeviation = Math.Abs(parsed.OverallScore - deterministicScore);
            if (formulaDeviation > guardrails.MaxScoreFormulaDeviationPoints)
            {
                warnings.Add(
                    $"Điểm tổng AI tự báo ({parsed.OverallScore:0.#}) lệch {formulaDeviation:0.#} điểm so với công thức trọng số chuẩn ({deterministicScore:0.#}); hệ thống đã chuẩn hóa theo công thức tất định.");
            }

            var (groundedCorrections, filteredCount) = FilterUngroundedCorrections(
                parsed.Corrections, sourceText, guardrails.EnforceCorrectionGrounding);
            if (filteredCount > 0)
            {
                warnings.Add($"Đã loại bỏ {filteredCount} lỗi trích dẫn không xuất hiện trong bài làm gốc để chống AI suy diễn (Grounding check).");
            }

            var writingBands = prompts.WritingScoringBands is { Count: > 0 }
                ? prompts.WritingScoringBands
                : AiPromptTemplatesSettings.CreateDefaultWritingBands();
            var writingBand = ResolveBand(deterministicScore, writingBands, prompts.WritingReferenceStandard);

            var hasWarnings = warnings.Count > 0;
            error = null;
            return new ParsedGradingVerification(
                new GradingResultResponse
                {
                    OverallScore = deterministicScore,
                    AwardedBand = writingBand,
                    ReferenceStandard = string.IsNullOrWhiteSpace(prompts.WritingReferenceStandard)
                        ? null : prompts.WritingReferenceStandard.Trim(),
                    Criteria = verifiedWritingCriteria,
                    Strengths = parsed.Strengths ?? [],
                    Improvements = parsed.Improvements ?? [],
                    Corrections = groundedCorrections,
                    NaturalExpressions = parsed.NaturalExpressions ?? [],
                    GradedAt = DateTime.UtcNow,
                    VerificationStatus = hasWarnings ? "NeedsReview" : "Verified",
                    ConfidenceLevel = hasWarnings ? "Medium" : "High",
                    VerificationWarnings = hasWarnings ? warnings : null,
                },
                filteredCount,
                warnings);
        }
        catch (JsonException)
        {
            error = "JSON sai định dạng (có thể bị ngắt giữa chừng)";
            return null;
        }
    }

    public static void FinalizeSpeakingGrading(
        GradingResultResponse grading,
        SpeakingAudioFeedback? audioFeedback,
        AiPromptTemplatesSettings prompts)
    {
        var allConfigured = GetEffectiveSpeakingCriteria(prompts);
        var transcriptMap = (grading.Criteria ?? [])
            .Where(c => c is not null && !string.IsNullOrWhiteSpace(c.Name))
            .GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var audioMap = (audioFeedback?.Criteria ?? [])
            .Where(c => c is not null && !string.IsNullOrWhiteSpace(c.Name))
            .GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var mergedCriteria = new List<GradingCriterionResponse>(allConfigured.Count);
        var missingAudioCriteria = false;

        foreach (var cfg in allConfigured)
        {
            var key = cfg.Name.Trim();
            var maxScore = cfg.MaxScore > 0 ? cfg.MaxScore : 10d;
            var source = NormalizeEvaluationSource(cfg.EvaluationSource);

            if (source == SpeakingCriterionConfig.SourceAudio)
            {
                if (audioMap.TryGetValue(key, out var audioItem) && audioItem.Score >= 0 && audioItem.Score <= maxScore)
                {
                    mergedCriteria.Add(new GradingCriterionResponse
                    {
                        Name = key,
                        Score = Math.Round(audioItem.Score, 1, MidpointRounding.AwayFromZero),
                        MaxScore = maxScore,
                        WeightPercent = cfg.WeightPercent,
                        EvaluationSource = SpeakingCriterionConfig.SourceAudio,
                        Comment = audioItem.Comment?.Trim() ?? string.Empty,
                    });
                }
                else
                {
                    missingAudioCriteria = true;
                }
            }
            else if (transcriptMap.TryGetValue(key, out var textItem))
            {
                mergedCriteria.Add(new GradingCriterionResponse
                {
                    Name = key,
                    Score = Math.Round(textItem.Score, 1, MidpointRounding.AwayFromZero),
                    MaxScore = maxScore,
                    WeightPercent = cfg.WeightPercent,
                    EvaluationSource = SpeakingCriterionConfig.SourceTranscript,
                    Comment = textItem.Comment?.Trim() ?? string.Empty,
                });
            }
        }

        grading.SpeakingAudioFeedback = audioFeedback;
        grading.EvaluationMode = audioFeedback is null ? "transcript_only" : "audio_and_transcript";
        grading.AcousticAnalysisAvailable = audioFeedback is not null;
        grading.Criteria = mergedCriteria;
        grading.ReferenceStandard = string.IsNullOrWhiteSpace(prompts.SpeakingReferenceStandard)
            ? null : prompts.SpeakingReferenceStandard.Trim();
        grading.OverallScore = ComputeWeightedScore(mergedCriteria);

        var bands = prompts.SpeakingScoringBands is { Count: > 0 }
            ? prompts.SpeakingScoringBands
            : AiPromptTemplatesSettings.CreateDefaultSpeakingBands();
        grading.AwardedBand = grading.OverallScore.HasValue
            ? ResolveBand(grading.OverallScore.Value, bands, prompts.SpeakingReferenceStandard)
            : null;

        if (missingAudioCriteria && mergedCriteria.Count > 0)
        {
            grading.VerificationWarnings ??= [];
            const string missingAudioMsg = "Chưa có điểm tiêu chí Âm thanh (phát âm/ngữ điệu); điểm tổng và mức Band tạm quy đổi theo các tiêu chí Bản chép lời khả dụng.";
            if (!grading.VerificationWarnings.Contains(missingAudioMsg, StringComparer.Ordinal))
                grading.VerificationWarnings.Add(missingAudioMsg);
            grading.VerificationStatus = "NeedsReview";
            grading.ConfidenceLevel = "Medium";
        }
    }

    public static double? ComputeWeightedScore(IReadOnlyList<GradingCriterionResponse>? criteria)
    {
        if (criteria is null || criteria.Count == 0)
            return null;

        double weightedSum = 0d;
        double totalWeight = 0d;
        foreach (var item in criteria)
        {
            var maxScore = item.MaxScore is > 0 ? item.MaxScore.Value : 10d;
            var weight = item.WeightPercent is > 0 ? item.WeightPercent.Value : 1;
            weightedSum += (Math.Clamp(item.Score, 0d, maxScore) / maxScore) * 100d * weight;
            totalWeight += weight;
        }

        return totalWeight > 0
            ? Math.Round(weightedSum / totalWeight, 1, MidpointRounding.AwayFromZero)
            : null;
    }

    public static void ApplyCrossCheck(
        GradingResultResponse primary,
        GradingResultResponse secondary,
        AiEvaluationGuardrailsSettings guardrails,
        IReadOnlyList<GradingBandConfig>? bands = null,
        string? referenceStandard = null)
    {
        if (!primary.OverallScore.HasValue || !secondary.OverallScore.HasValue)
            return;

        var diff = Math.Round(Math.Abs(primary.OverallScore.Value - secondary.OverallScore.Value), 1, MidpointRounding.AwayFromZero);
        primary.CrossCheckScoreDiff = diff;

        if (diff > guardrails.CrossCheckMaxDiffPoints)
        {
            var averaged = Math.Round((primary.OverallScore.Value + secondary.OverallScore.Value) / 2d, 1, MidpointRounding.AwayFromZero);
            primary.OverallScore = averaged;
            if (bands is { Count: > 0 })
                primary.AwardedBand = ResolveBand(averaged, bands, referenceStandard);
            primary.VerificationStatus = "NeedsReview";
            primary.ConfidenceLevel = "Low";
            primary.VerificationWarnings ??= [];
            primary.VerificationWarnings.Add(
                $"Kiểm chứng chéo 2 lượt có độ lệch {diff:0.#} điểm (vượt ngưỡng {guardrails.CrossCheckMaxDiffPoints:0.#} điểm). Hệ thống tạm lấy trung bình ({averaged:0.#} điểm) và gắn cờ cần rà soát thêm.");
        }
        else if (string.IsNullOrWhiteSpace(primary.VerificationStatus))
        {
            primary.VerificationStatus = "Verified";
            primary.ConfidenceLevel = "High";
        }
    }

    public static bool IsLegacyKanjiCriterion(string? name) =>
        string.Equals(name?.Trim(), LegacyKanjiEssayCriterionName, StringComparison.OrdinalIgnoreCase);
}
