using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Infrastructure.Services;

/// <summary>
/// Idempotent Development seeder for Kanken (10-kyu – 5-kyu) and JSST (LV1-3 – LV9-10) Placement Assessments.
/// - Reuses existing PlacementAssessmentConfig, PlacementAssessmentSkillConfig, MockTest (ExamKind.Placement),
///   MockTestSection, MockQuestion, and MockQuestionOption tables — zero new entities or migrations.
/// - Kanken assessments combine Kanji MCQ questions + interactive KanjiHandwriting freehand drawing tasks.
/// - JSST assessments combine Listening (TTS audioScript) MCQ questions + interactive SpeakingPrompt voice tasks.
/// </summary>
public sealed class KankenJsstPlacementSeeder(
    AppDbContext db,
    ILogger<KankenJsstPlacementSeeder> logger)
{
    public const string SeedSourceReference = "RikiPath.Seed.KankenJsstPlacement.v1";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public sealed record SeedResult(
        bool SchemaReady,
        int ConfigsAdded,
        int ExamsAdded,
        int QuestionsAdded);

    private sealed record McqSeed(
        string QuestionText,
        string[] Options,
        int CorrectIndex,
        string Explanation,
        string? AudioScript = null,
        double AudioRate = 0.92,
        string? ContextLabel = null);

    private sealed record KanjiHandwritingSeed(
        string QuestionText,
        string Reading,
        string Meaning,
        string HanViet,
        string ContextSentence,
        int StrokeCountHint,
        string TargetChar,
        string[] AcceptedChars,
        string Explanation);

    private sealed record SpeakingPromptSeed(
        string QuestionText,
        string Scenario,
        string PromptJa,
        string PromptVi,
        string[] SuggestedPointsVi,
        string[] ExpectedKeywords,
        int MinCharLength,
        int MinKeywordMatches,
        double AudioRate,
        string Explanation);

    private sealed record KankenLevelSeed(
        string LevelCode,
        string DisplayName,
        McqSeed[] KanjiMcqs,
        KanjiHandwritingSeed[] HandwritingTasks);

    private sealed record JsstLevelSeed(
        string LevelCode,
        string DisplayName,
        McqSeed[] ListeningMcqs,
        SpeakingPromptSeed[] SpeakingTasks);

    public async Task<SeedResult> SeedAsync(CancellationToken ct = default)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            if (!await IsSchemaReadyAsync(ct))
            {
                logger.LogWarning("Database schema is not ready for KankenJsstPlacementSeeder; skipping.");
                return new SeedResult(false, 0, 0, 0);
            }

            var now = DateTime.UtcNow;

            var levels = await db.CertificateLevels
                .Where(l => !l.IsDeleted)
                .ToListAsync(ct);
            var levelByCode = levels
                .GroupBy(l => l.Code.Trim().ToUpperInvariant())
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var skills = await db.LanguageSkills
                .Where(s => !s.IsDeleted)
                .ToListAsync(ct);

            var kanjiSkill = await EnsureSkillAsync(skills, "KANJI", "Kanji", now, ct);
            var writingSkill = await EnsureSkillAsync(skills, "WRITING", "Writing", now, ct);
            var listeningSkill = await EnsureSkillAsync(skills, "LISTENING", "Listening", now, ct);
            var speakingSkill = await EnsureSkillAsync(skills, "SPEAKING", "Speaking", now, ct);

            var certSections = await db.CertificateSections
                .Where(cs => !cs.IsDeleted)
                .ToListAsync(ct);

            var existingConfigLevelIds = (await db.PlacementAssessmentConfigs
                .AsNoTracking()
                .Where(c => !c.IsDeleted && c.CertificateLevelId.HasValue)
                .Select(c => c.CertificateLevelId!.Value)
                .ToListAsync(ct))
                .ToHashSet();

            var existingPlacementKeys = (await db.MockTests
                .AsNoTracking()
                .Where(t => !t.IsDeleted && !t.IsArchivedVersion && t.ExamKind == ExamKind.Placement)
                .Select(t => new { t.Title, t.CertificateLevelId })
                .ToListAsync(ct))
                .Select(x => $"{x.CertificateLevelId}::{x.Title.Trim()}")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var configsAdded = 0;
            var examsAdded = 0;
            var questionsAdded = 0;

            // 1. Seed Kanken (10-kyu – 5-kyu): Kanji MCQ + KanjiHandwriting
            foreach (var kanken in KankenSeeds)
            {
                if (!levelByCode.TryGetValue(kanken.LevelCode, out var level))
                    continue;

                if (!existingConfigLevelIds.Contains(level.Id))
                {
                    db.PlacementAssessmentConfigs.Add(new PlacementAssessmentConfig
                    {
                        CertificateLevelId = level.Id,
                        TimeLimitMinutes = 15,
                        MinSkillsForRadarChart = 3,
                        IsActive = true,
                        CreatedDate = now,
                        ModifiedDate = now,
                        IsDeleted = false,
                        Skills =
                        [
                            new PlacementAssessmentSkillConfig
                            {
                                LanguageSkillId = kanjiSkill.Id,
                                IncludeInAssessment = true,
                                QuestionCount = 4,
                                IsOptional = false,
                                MinimumQuestionsRequired = 3,
                                MinimumScorePercent = 70,
                                AssessmentOrder = 1,
                                ShowOnResultChart = true,
                                ShowAsZeroWhenMissing = false,
                                ChartDisplayOrder = 1,
                                CreatedDate = now,
                                ModifiedDate = now,
                                IsDeleted = false,
                            },
                            new PlacementAssessmentSkillConfig
                            {
                                LanguageSkillId = writingSkill.Id,
                                IncludeInAssessment = true,
                                QuestionCount = 3,
                                IsOptional = false,
                                MinimumQuestionsRequired = 2,
                                MinimumScorePercent = 60,
                                AssessmentOrder = 2,
                                ShowOnResultChart = true,
                                ShowAsZeroWhenMissing = false,
                                ChartDisplayOrder = 2,
                                CreatedDate = now,
                                ModifiedDate = now,
                                IsDeleted = false,
                            },
                        ],
                    });
                    existingConfigLevelIds.Add(level.Id);
                    configsAdded++;
                }

                var title = $"Đánh giá năng lực {kanken.DisplayName} (Đọc Hán tự & Viết tay)";
                var examKey = $"{level.Id}::{title}";
                if (existingPlacementKeys.Contains(examKey))
                    continue;

                var kanjiCertSection = await EnsureCertificateSectionAsync(
                    certSections, level.Id,
                    preferredCodes: ["KANJI", "READING", "YOMI"],
                    fallbackCode: $"KANKEN_{kanken.LevelCode.Replace("-", "_")}_KANJI",
                    fallbackName: $"Đọc & Nhận diện Hán tự ({kanken.DisplayName})",
                    sortOrder: 1, now, ct);

                var writingCertSection = await EnsureCertificateSectionAsync(
                    certSections, level.Id,
                    preferredCodes: ["WRITING", "KAKI", "HANDWRITING"],
                    fallbackCode: $"KANKEN_{kanken.LevelCode.Replace("-", "_")}_WRITING",
                    fallbackName: $"Viết tay Hán tự ({kanken.DisplayName})",
                    sortOrder: 2, now, ct);

                var exam = new MockTest
                {
                    Title = title,
                    Description = $"Bài đánh giá đầu vào chứng chỉ {kanken.DisplayName}: kiểm tra đọc hiểu chữ Hán, âm On/Kun và thực hành viết tay Kanji trực tiếp.",
                    TimeLimitMinutes = 15,
                    CertificateLevelId = level.Id,
                    ExamKind = ExamKind.Placement,
                    Version = 1,
                    IsArchivedVersion = false,
                    IsManagedWorkflow = false,
                    IncludedSkillsJson = JsonSerializer.Serialize(new[] { kanjiSkill.Name, writingSkill.Name }, JsonOptions),
                    TagsJson = JsonSerializer.Serialize(new[] { "Kanken", kanken.LevelCode, "Placement", "KanjiHandwriting" }, JsonOptions),
                    SourceType = "Seed",
                    SourceReference = SeedSourceReference,
                    CreatedDate = now,
                    Sections = [],
                };

                var kanjiSection = new MockTestSection
                {
                    Title = $"Phần 1 · Đọc & Nhận diện Hán tự ({kanken.DisplayName})",
                    SortOrder = 1,
                    LanguageSkillId = kanjiSkill.Id,
                    CertificateSectionId = kanjiCertSection.Id,
                    DurationMinutes = 7,
                    MaxScore = 50,
                    PassingScore = 35,
                    Instructions = "Chọn cách đọc hoặc ý nghĩa chính xác của chữ Hán trong câu.",
                    CreatedDate = now,
                    Questions = [],
                };

                for (var i = 0; i < kanken.KanjiMcqs.Length; i++)
                {
                    var q = kanken.KanjiMcqs[i];
                    kanjiSection.Questions.Add(BuildMcqQuestion(kanken.LevelCode, "KANJI", i + 1, q, now));
                    questionsAdded++;
                }

                var writingSection = new MockTestSection
                {
                    Title = $"Phần 2 · Thực hành viết tay Hán tự ({kanken.DisplayName})",
                    SortOrder = 2,
                    LanguageSkillId = writingSkill.Id,
                    CertificateSectionId = writingCertSection.Id,
                    DurationMinutes = 8,
                    MaxScore = 50,
                    PassingScore = 30,
                    Instructions = "Dùng chuột, cảm ứng hoặc điện thoại vẽ chữ Hán tương ứng với cách đọc và ý nghĩa gợi ý.",
                    CreatedDate = now,
                    Questions = [],
                };

                for (var i = 0; i < kanken.HandwritingTasks.Length; i++)
                {
                    var hw = kanken.HandwritingTasks[i];
                    writingSection.Questions.Add(BuildHandwritingQuestion(kanken.LevelCode, i + 1, hw, now));
                    questionsAdded++;
                }

                exam.Sections.Add(kanjiSection);
                exam.Sections.Add(writingSection);
                db.MockTests.Add(exam);
                existingPlacementKeys.Add(examKey);
                examsAdded++;
            }

            // 2. Seed JSST (LV1-3 – LV9-10): Listening (TTS audioScript) + SpeakingPrompt
            foreach (var jsst in JsstSeeds)
            {
                if (!levelByCode.TryGetValue(jsst.LevelCode, out var level))
                    continue;

                if (!existingConfigLevelIds.Contains(level.Id))
                {
                    db.PlacementAssessmentConfigs.Add(new PlacementAssessmentConfig
                    {
                        CertificateLevelId = level.Id,
                        TimeLimitMinutes = 15,
                        MinSkillsForRadarChart = 3,
                        IsActive = true,
                        CreatedDate = now,
                        ModifiedDate = now,
                        IsDeleted = false,
                        Skills =
                        [
                            new PlacementAssessmentSkillConfig
                            {
                                LanguageSkillId = listeningSkill.Id,
                                IncludeInAssessment = true,
                                QuestionCount = 4,
                                IsOptional = false,
                                MinimumQuestionsRequired = 3,
                                MinimumScorePercent = 70,
                                AssessmentOrder = 1,
                                ShowOnResultChart = true,
                                ShowAsZeroWhenMissing = false,
                                ChartDisplayOrder = 1,
                                CreatedDate = now,
                                ModifiedDate = now,
                                IsDeleted = false,
                            },
                            new PlacementAssessmentSkillConfig
                            {
                                LanguageSkillId = speakingSkill.Id,
                                IncludeInAssessment = true,
                                QuestionCount = 3,
                                IsOptional = false,
                                MinimumQuestionsRequired = 2,
                                MinimumScorePercent = 60,
                                AssessmentOrder = 2,
                                ShowOnResultChart = true,
                                ShowAsZeroWhenMissing = false,
                                ChartDisplayOrder = 2,
                                CreatedDate = now,
                                ModifiedDate = now,
                                IsDeleted = false,
                            },
                        ],
                    });
                    existingConfigLevelIds.Add(level.Id);
                    configsAdded++;
                }

                var title = $"Đánh giá năng lực {jsst.DisplayName} (Nghe hiểu & Nói phản xạ)";
                var examKey = $"{level.Id}::{title}";
                if (existingPlacementKeys.Contains(examKey))
                    continue;

                var listeningCertSection = await EnsureCertificateSectionAsync(
                    certSections, level.Id,
                    preferredCodes: ["LISTENING", "LISTEN", "COMPREHENSION"],
                    fallbackCode: $"JSST_{jsst.LevelCode.Replace("-", "_")}_LISTENING",
                    fallbackName: $"Nghe hiểu hội thoại ({jsst.DisplayName})",
                    sortOrder: 1, now, ct);

                var speakingCertSection = await EnsureCertificateSectionAsync(
                    certSections, level.Id,
                    preferredCodes: ["SPEAKING", "SPEAK", "ORAL", "CONVERSATION"],
                    fallbackCode: $"JSST_{jsst.LevelCode.Replace("-", "_")}_SPEAKING",
                    fallbackName: $"Nói phản xạ tiếng Nhật ({jsst.DisplayName})",
                    sortOrder: 2, now, ct);

                var exam = new MockTest
                {
                    Title = title,
                    Description = $"Bài đánh giá đầu vào chứng chỉ {jsst.DisplayName}: kiểm tra kỹ năng Nghe hiểu tình huống thực tế và Nói phản xạ tiếng Nhật.",
                    TimeLimitMinutes = 15,
                    CertificateLevelId = level.Id,
                    ExamKind = ExamKind.Placement,
                    Version = 1,
                    IsArchivedVersion = false,
                    IsManagedWorkflow = false,
                    IncludedSkillsJson = JsonSerializer.Serialize(new[] { listeningSkill.Name, speakingSkill.Name }, JsonOptions),
                    TagsJson = JsonSerializer.Serialize(new[] { "JSST", jsst.LevelCode, "Placement", "Listening", "SpeakingPrompt" }, JsonOptions),
                    SourceType = "Seed",
                    SourceReference = SeedSourceReference,
                    CreatedDate = now,
                    Sections = [],
                };

                var listeningSection = new MockTestSection
                {
                    Title = $"Phần 1 · Nghe hiểu tình huống ({jsst.DisplayName})",
                    SortOrder = 1,
                    LanguageSkillId = listeningSkill.Id,
                    CertificateSectionId = listeningCertSection.Id,
                    DurationMinutes = 7,
                    MaxScore = 50,
                    PassingScore = 35,
                    Instructions = "Nhấn phát âm thanh tiếng Nhật để nghe đoạn hội thoại và chọn phương án phù hợp nhất.",
                    CreatedDate = now,
                    Questions = [],
                };

                for (var i = 0; i < jsst.ListeningMcqs.Length; i++)
                {
                    var q = jsst.ListeningMcqs[i];
                    listeningSection.Questions.Add(BuildMcqQuestion(jsst.LevelCode, "LISTENING", i + 1, q, now));
                    questionsAdded++;
                }

                var speakingSection = new MockTestSection
                {
                    Title = $"Phần 2 · Nói phản xạ tiếng Nhật ({jsst.DisplayName})",
                    SortOrder = 2,
                    LanguageSkillId = speakingSkill.Id,
                    CertificateSectionId = speakingCertSection.Id,
                    DurationMinutes = 8,
                    MaxScore = 50,
                    PassingScore = 30,
                    Instructions = "Nghe hoặc đọc câu hỏi tình huống, sau đó nhấn micro nói câu trả lời tự nhiên bằng tiếng Nhật.",
                    CreatedDate = now,
                    Questions = [],
                };

                for (var i = 0; i < jsst.SpeakingTasks.Length; i++)
                {
                    var sp = jsst.SpeakingTasks[i];
                    speakingSection.Questions.Add(BuildSpeakingQuestion(jsst.LevelCode, i + 1, sp, now));
                    questionsAdded++;
                }

                exam.Sections.Add(listeningSection);
                exam.Sections.Add(speakingSection);
                db.MockTests.Add(exam);
                existingPlacementKeys.Add(examKey);
                examsAdded++;
            }

            if (configsAdded > 0 || examsAdded > 0)
            {
                await db.SaveChangesAsync(ct);
                logger.LogInformation(
                    "KankenJsstPlacementSeeder completed: {Configs} placement configs, {Exams} placement exams, {Questions} questions added.",
                    configsAdded, examsAdded, questionsAdded);
            }

            return new SeedResult(true, configsAdded, examsAdded, questionsAdded);
        });
    }

    private async Task<bool> IsSchemaReadyAsync(CancellationToken ct)
    {
        try
        {
            _ = await db.CertificateLevels.AsNoTracking().AnyAsync(ct);
            _ = await db.PlacementAssessmentConfigs.AsNoTracking().AnyAsync(ct);
            _ = await db.MockTests.AsNoTracking().AnyAsync(ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task<LanguageSkill> EnsureSkillAsync(
        List<LanguageSkill> skills,
        string code,
        string name,
        DateTime now,
        CancellationToken ct)
    {
        var existing = skills.FirstOrDefault(s =>
            string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            return existing;

        var created = new LanguageSkill
        {
            Code = code,
            Name = name,
            CreatedDate = now,
            ModifiedDate = now,
            IsDeleted = false,
        };
        db.LanguageSkills.Add(created);
        await db.SaveChangesAsync(ct);
        skills.Add(created);
        return created;
    }

    private async Task<CertificateSection> EnsureCertificateSectionAsync(
        List<CertificateSection> sections,
        int certificateLevelId,
        string[] preferredCodes,
        string fallbackCode,
        string fallbackName,
        int sortOrder,
        DateTime now,
        CancellationToken ct)
    {
        var levelSections = sections.Where(s => s.CertificateLevelId == certificateLevelId).ToList();
        foreach (var keyword in preferredCodes)
        {
            var matched = levelSections.FirstOrDefault(s =>
                (!string.IsNullOrWhiteSpace(s.Code) && s.Code.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(s.Name) && s.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
            if (matched is not null)
                return matched;
        }

        if (levelSections.Count > 0)
            return levelSections[0];

        var created = new CertificateSection
        {
            CertificateLevelId = certificateLevelId,
            Code = fallbackCode,
            Name = fallbackName,
            Description = fallbackName,
            DurationMinutes = 15,
            MaxScore = 50,
            PassingScore = 30,
            SortOrder = sortOrder,
            CreatedDate = now,
            ModifiedDate = now,
            IsDeleted = false,
        };
        db.CertificateSections.Add(created);
        await db.SaveChangesAsync(ct);
        sections.Add(created);
        return created;
    }

    private static MockQuestion BuildMcqQuestion(
        string levelCode,
        string skillTag,
        int sortOrder,
        McqSeed seed,
        DateTime now)
    {
        string? interactionJson = !string.IsNullOrWhiteSpace(seed.AudioScript)
            ? JsonSerializer.Serialize(new
            {
                audioScript = seed.AudioScript,
                audioRate = seed.AudioRate,
                contextLabel = seed.ContextLabel ?? "Hội thoại tình huống JSST",
            }, JsonOptions)
            : null;

        return new MockQuestion
        {
            QuestionText = seed.QuestionText,
            QuestionType = "SingleChoice",
            InteractionDataJson = interactionJson,
            AudioTranscript = seed.AudioScript,
            Explanation = seed.Explanation,
            SortOrder = sortOrder,
            GroupSortOrder = sortOrder,
            SourceType = "Seed",
            SourceReference = SeedSourceReference,
            ContentFingerprint = ComputeFingerprint($"{levelCode}|{skillTag}|MCQ|{sortOrder}|{seed.QuestionText}"),
            CreatedDate = now,
            Options = seed.Options.Select((optText, idx) => new MockQuestionOption
            {
                OptionText = optText,
                IsCorrect = idx == seed.CorrectIndex,
                SortOrder = idx + 1,
                CreatedDate = now,
            }).ToList(),
        };
    }

    private static MockQuestion BuildHandwritingQuestion(
        string levelCode,
        int sortOrder,
        KanjiHandwritingSeed seed,
        DateTime now)
    {
        var interactionJson = JsonSerializer.Serialize(new
        {
            prompt = seed.QuestionText,
            reading = seed.Reading,
            meaning = seed.Meaning,
            hanViet = seed.HanViet,
            contextSentence = seed.ContextSentence,
            strokeCountHint = seed.StrokeCountHint,
        }, JsonOptions);

        var answerKeyJson = JsonSerializer.Serialize(new
        {
            targetChar = seed.TargetChar,
            acceptedChars = seed.AcceptedChars,
        }, JsonOptions);

        return new MockQuestion
        {
            QuestionText = seed.QuestionText,
            QuestionType = "KanjiHandwriting",
            InteractionDataJson = interactionJson,
            AnswerKeyJson = answerKeyJson,
            Explanation = seed.Explanation,
            SortOrder = sortOrder,
            GroupSortOrder = sortOrder,
            SourceType = "Seed",
            SourceReference = SeedSourceReference,
            ContentFingerprint = ComputeFingerprint($"{levelCode}|WRITING|HW|{sortOrder}|{seed.TargetChar}|{seed.Reading}"),
            CreatedDate = now,
            Options = [],
        };
    }

    private static MockQuestion BuildSpeakingQuestion(
        string levelCode,
        int sortOrder,
        SpeakingPromptSeed seed,
        DateTime now)
    {
        var interactionJson = JsonSerializer.Serialize(new
        {
            scenario = seed.Scenario,
            promptJa = seed.PromptJa,
            promptVi = seed.PromptVi,
            suggestedPointsVi = seed.SuggestedPointsVi,
            audioRate = seed.AudioRate,
        }, JsonOptions);

        var answerKeyJson = JsonSerializer.Serialize(new
        {
            expectedKeywords = seed.ExpectedKeywords,
            minCharLength = seed.MinCharLength,
            minKeywordMatches = seed.MinKeywordMatches,
        }, JsonOptions);

        return new MockQuestion
        {
            QuestionText = seed.QuestionText,
            QuestionType = "SpeakingPrompt",
            InteractionDataJson = interactionJson,
            AnswerKeyJson = answerKeyJson,
            Explanation = seed.Explanation,
            SortOrder = sortOrder,
            GroupSortOrder = sortOrder,
            SourceType = "Seed",
            SourceReference = SeedSourceReference,
            ContentFingerprint = ComputeFingerprint($"{levelCode}|SPEAKING|SP|{sortOrder}|{seed.PromptJa}"),
            CreatedDate = now,
            Options = [],
        };
    }

    private static string ComputeFingerprint(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes)[..32];
    }

    // =========================================================================
    // KANKEN PLACEMENT DATA (10-kyu – 5-kyu): 5 Kanji MCQ + 4 KanjiHandwriting / level
    // =========================================================================
    private static readonly KankenLevelSeed[] KankenSeeds =
    [
        new("10-KYU", "Kanken 10-kyu (10級)",
            KanjiMcqs:
            [
                new("Cách đọc đúng của chữ Hán trong ngoặc: 「【山】に のぼります。」", ["やま", "かわ", "もり", "はやし"], 0, "山 (Sơn) đọc là やま (núi)."),
                new("Cách đọc đúng của từ 「【学校】へ いきます。」 là gì?", ["がっこう", "だいがく", "せんせい", "がくせい"], 0, "学校 đọc là がっこう (trường học)."),
                new("Chữ Hán nào sau đây có nghĩa là 「mưa」?", ["雨", "雪", "雲", "空"], 0, "雨 (Vũ - あめ) nghĩa là mưa."),
                new("Cách đọc đúng của chữ Hán trong ngoặc: 「【白い】はなが さきました。」", ["しろい", "あかい", "あおい", "くろい"], 0, "白い đọc là しろい (màu trắng)."),
                new("Từ 「【左手】」 có cách đọc đúng là gì?", ["ひだりて", "みぎて", "りょうて", "あし"], 0, "左手 đọc là ひだりて (tay trái)."),
            ],
            HandwritingTasks:
            [
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「たかい（　）に のぼります。」", "やま", "Núi", "SƠN", "たかい（　）に のぼります。", 3, "山", ["山"], "Chữ cần viết là 山 (やま - núi, 3 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「つめたい（　）を のみます。」", "みず", "Nước", "THỦY", "つめたい（　）を のみます。", 4, "水", ["水"], "Chữ cần viết là 水 (みず - nước, 4 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「（　）ようびに やすみます。」", "にち / ひ", "Ngày; mặt trời", "NHẬT", "（　）ようびに やすみます。", 4, "日", ["日"], "Chữ cần viết là 日 (にち / ひ - mặt trời/ngày, 4 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「あの（　）は しんせつです。」", "ひと", "Người", "NHÂN", "あの（　）は しんせつです。", 2, "人", ["人"], "Chữ cần viết là 人 (ひと - người, 2 nét)."),
            ]),

        new("9-KYU", "Kanken 9-kyu (9級)",
            KanjiMcqs:
            [
                new("Cách đọc đúng của từ 「【春休み】」 là gì?", ["はるやすみ", "なつやすみ", "あきやすみ", "ふゆやすみ"], 0, "春休み đọc là はるやすみ (kỳ nghỉ xuân)."),
                new("Cách đọc đúng của chữ Hán trong ngoặc: 「【新しい】くつを かいました。」", ["あたらしい", "ふるい", "たかい", "やすい"], 0, "新しい đọc là あたらしい (mới)."),
                new("Từ 「【図書館】」 mang ý nghĩa nào?", ["Thư viện", "Bệnh viện", "Bưu điện", "Bảo tàng"], 0, "図書館 (としょかん) nghĩa là thư viện."),
                new("Cách đọc đúng của 「【毎日】べんきょうします。」 là gì?", ["まいにち", "まいあさ", "まいばん", "まいしゅう"], 0, "毎日 đọc là まいにち (mỗi ngày)."),
                new("Chữ Hán nào chỉ hành động 「nói chuyện」?", ["話", "読", "書", "聞"], 0, "話 (Thoại - はなす) nghĩa là nói chuyện."),
            ],
            HandwritingTasks:
            [
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「ともだちと ほんを（　）みます。」", "よ(む)", "Đọc", "ĐỘC", "ともだちと ほんを（　）みます。", 14, "読", ["読"], "Chữ cần viết là 読 (よむ - đọc)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「なつに（　）へ およぎに いきます。」", "うみ", "Biển", "HẢI", "なつに（　）へ およぎに いきます。", 9, "海", ["海"], "Chữ cần viết là 海 (うみ - biển, 9 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「てがみを（　）きます。」", "か(く)", "Viết", "THƯ", "てがみを（　）きます。", 10, "書", ["書"], "Chữ cần viết là 書 (かく - viết, 10 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「（　）の まえで まちます。」", "いえ / うち", "Ngôi nhà, gia đình", "GIA", "（　）の まえで まちます。", 10, "家", ["家"], "Chữ cần viết là 家 (いえ - ngôi nhà, 10 nét)."),
            ]),

        new("8-KYU", "Kanken 8-kyu (8級)",
            KanjiMcqs:
            [
                new("Cách đọc đúng của từ 「【出発】します。」 là gì?", ["しゅっぱつ", "とうちゃく", "しゅっせき", "しゅっちょう"], 0, "出発 đọc là しゅっぱつ (xuất phát)."),
                new("Cách đọc đúng của từ 「【研究】をつづけます。」 là gì?", ["けんきゅう", "れんしゅう", "ふくしゅう", "よしゅう"], 0, "研究 đọc là けんきゅう (nghiên cứu)."),
                new("Chữ Hán nào xuất hiện trong từ 「【　】業 (công nghiệp/ngành nghề)」?", ["産", "散", "酸", "算"], 0, "産業 (さんぎょう) nghĩa là công nghiệp/ngành nghề."),
                new("Cách đọc đúng của 「【決める】」 là gì?", ["きめる", "はじめる", "つづける", "やめる"], 0, "決める đọc là きめる (quyết định)."),
                new("Từ 「【急行】でんしゃ」 nghĩa là gì?", ["Tàu tốc hành", "Tàu địa phương", "Tàu điện ngầm", "Tàu chở hàng"], 0, "急行 (きゅうこう) là tàu tốc hành."),
            ],
            HandwritingTasks:
            [
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「あしたの よていを（　）めます。」", "き(める)", "Quyết định", "QUYẾT", "あしたの よていを（　）めます。", 7, "決", ["決"], "Chữ cần viết là 決 (きめる - quyết định, 7 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「にほんごの（　）を はじめます。」", "しゅう / なら(う)", "Học tập, luyện tập (trong 練習・学習)", "TẬP", "れん（　）を まいにち します。", 11, "習", ["習"], "Chữ cần viết là 習 (ならう / しゅう - học tập, luyện tập)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「じかんが ないので（　）ぎます。」", "いそ(ぐ)", "Vội vã, khẩn cấp", "CẤP", "じかんが ないので（　）ぎます。", 9, "急", ["急"], "Chữ cần viết là 急 (いそぐ - vội vã, 9 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「おんがくを きいて（　）しくなりました。」", "たの(しい)", "Vui vẻ; âm nhạc", "LẠC / NHẠC", "（　）しい りょこうでした。", 13, "楽", ["楽"], "Chữ cần viết là 楽 (たのしい - vui vẻ, 13 nét)."),
            ]),

        new("7-KYU", "Kanken 7-kyu (7級)",
            KanjiMcqs:
            [
                new("Cách đọc đúng của từ 「【努力】を惜しまない。」 là gì?", ["どりょく", "きょうりょく", "のうりょく", "じつりょく"], 0, "努力 đọc là どりょく (nỗ lực)."),
                new("Cách đọc đúng của 「【希望】を伝える。」 là gì?", ["きぼう", "しぼう", "よぼう", "ちゅうぼう"], 0, "希望 đọc là きぼう (hy vọng, nguyện vọng)."),
                new("Từ 「【参加】する」 mang nghĩa nào?", ["Tham gia", "Tham khảo", "Thảo luận", "Chuẩn bị"], 0, "参加 (さんか) nghĩa là tham gia."),
                new("Cách đọc đúng của 「【失敗】から学ぶ。」 là gì?", ["しっぱい", "せいこう", "しんぱい", "しつれい"], 0, "失敗 đọc là しっぱい (thất bại)."),
                new("Chữ Hán nào đúng cho từ 「しぜん (tự nhiên)」?", ["自然", "自由", "自身", "自信"], 0, "自然 (しぜん) nghĩa là thiên nhiên, tự nhiên."),
            ],
            HandwritingTasks:
            [
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「みんなで かいぎに 参（　）します。」", "か / くわ(える)", "Thêm vào, tham gia (trong 参加)", "GIA", "かいぎに 参（　）します。", 5, "加", ["加"], "Chữ cần viết là 加 (か / くわえる - thêm vào, 5 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「もくひょうに 向かって 努（　）します。」", "りょく / ちから", "Sức lực (trong 努力)", "LỰC", "まいにち 努（　）します。", 2, "力", ["力"], "Chữ cần viết là 力 (りょく / ちから - sức lực, 2 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「（　）信をもって はなします。」", "じ / みずか(ら)", "Tự bản thân (trong 自信・自然)", "TỰ", "（　）信をもって はなします。", 6, "自", ["自"], "Chữ cần viết là 自 (じ - tự bản thân, 6 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「やくそくを（　）ります。」", "まも(る)", "Giữ gìn, tuân thủ, bảo vệ", "THỦ", "やくそくを（　）ります。", 6, "守", ["守"], "Chữ cần viết là 守 (まもる - tuân thủ/bảo vệ, 6 nét)."),
            ]),

        new("6-KYU", "Kanken 6-kyu (6級)",
            KanjiMcqs:
            [
                new("Cách đọc đúng của từ 「【環境】を守る。」 là gì?", ["かんきょう", "けいきょう", "きょうかい", "かんけい"], 0, "環境 đọc là かんきょう (môi trường)."),
                new("Cách đọc đúng của từ 「【責任】を果たす。」 là gì?", ["せきにん", "きにん", "にんむ", "せきにんしゃ"], 0, "責任 đọc là せきにん (trách nhiệm)."),
                new("Từ 「【評価】が高い」 có nghĩa là gì?", ["Được đánh giá cao", "Chi phí cao", "Tốc độ cao", "Hiệu suất cao"], 0, "評価 (ひょうか) nghĩa là đánh giá."),
                new("Cách đọc đúng của 「【貿易】が盛んだ。」 là gì?", ["ぼうえき", "こうえき", "りえき", "えきまえ"], 0, "貿易 đọc là ぼうえき (mậu dịch, thương mại)."),
                new("Từ 「【提案】を出す」 dùng trong ngữ cảnh nào?", ["Đưa ra đề xuất", "Nộp đơn xin nghỉ", "Hủy kế hoạch", "Ký hợp đồng"], 0, "提案 (ていあん) nghĩa là đề xuất, kiến nghị."),
            ],
            HandwritingTasks:
            [
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「あたらしい プロジェクトを 提（　）します。」", "あん", "Phương án, đề án (trong 提案)", "ÁN", "あたらしい きかくを 提（　）します。", 10, "案", ["案"], "Chữ cần viết là 案 (あん - phương án, 10 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「データの 結（　）を まとめます。」", "か", "Kết quả, trái cây (trong 結果)", "QUẢ", "テストの 結（　）が でました。", 8, "果", ["果"], "Chữ cần viết là 果 (か - kết quả, 8 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「チームで（　）力して しごとを します。」", "きょう", "Hợp tác, hiệp lực (trong 協力)", "HIỆP", "みんなで（　）力しましょう。", 8, "協", ["協"], "Chữ cần viết là 協 (きょう - hiệp lực, 8 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「しごとの（　）任を もつ。」", "せき", "Trách nhiệm (trong 責任)", "TRÁCH", "さいごまで（　）任を もちます。", 11, "責", ["責"], "Chữ cần viết là 責 (せき - trách nhiệm, 11 nét)."),
            ]),

        new("5-KYU", "Kanken 5-kyu (5級)",
            KanjiMcqs:
            [
                new("Cách đọc đúng của từ 「【改善】に取り組む。」 là gì?", ["かいぜん", "かいせい", "かいかく", "かいしゅう"], 0, "改善 đọc là かいぜん (cải thiện)."),
                new("Cách đọc đúng của từ 「【憲法】を尊重する。」 là gì?", ["けんぽう", "ほうりつ", "けんり", "ぎむ"], 0, "憲法 đọc là けんぽう (hiến pháp)."),
                new("Từ 「【創造】力」 có nghĩa là gì?", ["Năng lực sáng tạo", "Năng lực phán đoán", "Năng lực lãnh đạo", "Năng lực phân tích"], 0, "創造 (そうぞう) nghĩa là sáng tạo."),
                new("Cách đọc đúng của 「【議論】を深める。」 là gì?", ["ぎろん", "けつろん", "りろん", "とうろん"], 0, "議論 đọc là ぎろん (thảo luận, nghị luận)."),
                new("Cách đọc đúng của 「【純粋】な気持ち」 là gì?", ["じゅんすい", "たんじゅん", "しんけん", "せいじつ"], 0, "純粋 đọc là じゅんすい (thuần khiết, trong sáng)."),
            ],
            HandwritingTasks:
            [
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「システムを（　）善して べんりに します。」", "かい / あらた(める)", "Cải cách, sửa đổi (trong 改善)", "CẢI", "もんだいを（　）善します。", 7, "改", ["改"], "Chữ cần viết là 改 (かい / あらためる - cải tiến, 7 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「しごとの（　）割を きめます。」", "やく", "Vai trò, nhiệm vụ (trong 役割)", "DỊCH", "チームの（　）割を きめます。", 7, "役", ["役"], "Chữ cần viết là 役 (やく - vai trò, 7 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「（　）論を まとめて はっぴょうします。」", "けつ", "Kết luận (trong 結論)", "KẾT", "かいぎの（　）論を だします。", 12, "結", ["結"], "Chữ cần viết là 結 (けつ - kết luận, 12 nét)."),
                new("Vẽ chữ Hán thích hợp điền vào chỗ trống: 「しょうらいの（　）済について まなびます。」", "けい", "Kinh tế, trải qua (trong 経済・経験)", "KINH", "にほんの（　）済を けんきゅうします。", 11, "経", ["経"], "Chữ cần viết là 経 (けい - kinh tế/kinh nghiệm, 11 nét)."),
            ]),
    ];

    // =========================================================================
    // JSST PLACEMENT DATA (LV1-3 – LV9-10): 5 Listening (TTS) + 4 SpeakingPrompt / level
    // =========================================================================
    private static readonly JsstLevelSeed[] JsstSeeds =
    [
        new("LV1-3", "JSST LV1-3 (Sơ cấp)",
            ListeningMcqs:
            [
                new(
                    "Nghe đoạn giới thiệu và chọn thông tin đúng về người nói.",
                    ["Là sinh viên và thích xem phim", "Là nhân viên công ty và thích bơi lội", "Là giáo viên và thích nấu ăn", "Là bác sĩ và thích du lịch"],
                    0,
                    "Người nói giới thiệu: 大学生です (sinh viên đại học) và 趣味は映画を見ることです (sở thích xem phim).",
                    AudioScript: "はじめまして。ミンです。ベトナムから来ました。大学生です。趣味は映画を見ることです。よろしくお願いします。",
                    AudioRate: 0.88,
                    ContextLabel: "Tự giới thiệu bản thân"),
                new(
                    "Nghe hội thoại tại quán cà phê: Khách hàng gọi món gì?",
                    ["Một ly cà phê nóng và một chiếc bánh mì", "Hai ly trà đá", "Một ly nước cam và cơm cà ri", "Một ly cà phê đá không đường"],
                    0,
                    "Khách gọi: ホットコーヒーを一つと、パンを一つお願いします (1 cà phê nóng và 1 bánh mì).",
                    AudioScript: "店員：いらっしゃいませ。ご注文はお決まりですか。客：ホットコーヒーを一つと、パンを一つお願いします。",
                    AudioRate: 0.88,
                    ContextLabel: "Gọi món tại quán cà phê"),
                new(
                    "Nghe đoạn hội thoại: Hai người hẹn gặp nhau lúc mấy giờ?",
                    ["10 giờ sáng tại trước nhà ga", "9 giờ sáng tại công viên", "2 giờ chiều tại siêu thị", "11 giờ trưa tại thư viện"],
                    0,
                    "Họ thống nhất: 午前十時に駅の前で会いましょう (10 giờ sáng trước nhà ga).",
                    AudioScript: "女：あした、何時に会いましょうか。男：午前十時はどうですか。女：いいですね。駅の前で会いましょう。",
                    AudioRate: 0.88,
                    ContextLabel: "Hẹn lịch gặp bạn"),
                new(
                    "Nghe người nói kể về thói quen buổi sáng: Họ đi học bằng phương tiện nào?",
                    ["Đi bằng xe buýt", "Đi bộ", "Đi bằng tàu điện ngầm", "Đi bằng xe đạp"],
                    0,
                    "Người nói cho biết: 毎日バスで学校へ行きます (mỗi ngày đi học bằng xe buýt).",
                    AudioScript: "毎朝七時に起きます。朝ごはんを食べてから、八時に家を出ます。毎日バスで学校へ行きます。",
                    AudioRate: 0.88,
                    ContextLabel: "Sinh hoạt buổi sáng"),
                new(
                    "Nghe đoạn hỏi đường: Hiệu sách nằm ở đâu?",
                    ["Bên cạnh ngân hàng", "Đối diện bệnh viện", "Phía sau bưu điện", "Trong công viên"],
                    0,
                    "Người chỉ đường nói: 本屋は銀行のとなりにあります (hiệu sách nằm ngay cạnh ngân hàng).",
                    AudioScript: "男：すみません、本屋はどこですか。女：まっすぐ行ってください。本屋は銀行のとなりにありますよ。",
                    AudioRate: 0.88,
                    ContextLabel: "Hỏi đường đi hằng ngày"),
            ],
            SpeakingTasks:
            [
                new(
                    "Phản xạ giới thiệu bản thân bằng tiếng Nhật (tên, quê quán hoặc công việc/học tập).",
                    "Gặp gỡ người Nhật lần đầu tại lớp học",
                    "はじめまして。お名前とお仕事を教えてください。",
                    "Xin chào lần đầu gặp mặt. Hãy cho biết tên và công việc/học tập của bạn.",
                    ["Chào hỏi (はじめまして)", "Giới thiệu tên (わたしは〜です)", "Nói nghề nghiệp/học tập và câu kết (よろしくおねがいします)"],
                    ["はじめまして", "です", "よろしく", "なまえ", "がくせい", "かいしゃいん", "べとなむ"],
                    6, 1, 0.88,
                    "Gợi ý mẫu: はじめまして。わたしは〜です。ベトナムからきました。よろしくお願いします。"),
                new(
                    "Trả lời câu hỏi về sở thích cuối tuần của bạn bằng tiếng Nhật.",
                    "Trò chuyện cùng bạn bè về ngày nghỉ",
                    "休みの日はいつも何をしますか。",
                    "Vào ngày nghỉ bạn thường làm gì?",
                    ["Nêu 1 hoạt động quen thuộc (xem phim, nghe nhạc, đọc sách, nấu ăn...)", "Kết thúc bằng thể lịch sự ます / です"],
                    ["やすみ", "ます", "です", "えいが", "おんがく", "ほん", "りょこう", "ともだち", "べんきょう", "かいもの"],
                    6, 1, 0.88,
                    "Gợi ý mẫu: 休みの日はいつも映画を見たり、音楽を聞いたりします。"),
                new(
                    "Đặt món tại nhà hàng Nhật Bản bằng tiếng Nhật.",
                    "Gọi món với nhân viên phục vụ",
                    "いらっしゃいませ。ご注文は何になさいますか。",
                    "Kính chào quý khách. Quý khách muốn gọi món gì ạ?",
                    ["Nêu tên món ăn hoặc đồ uống (ラーメン, すし, コーヒー, みず...)", "Dùng mẫu câu 〜を おねがいします hoặc 〜を ください"],
                    ["おねがいします", "ください", "こーひー", "らーめん", "すし", "みず", "おちゃ", "ひとつ"],
                    5, 1, 0.88,
                    "Gợi ý mẫu: ラーメンと冷たいお茶をお願いします。"),
                new(
                    "Trả lời câu hỏi về món ăn yêu thích của bạn.",
                    "Giao tiếp hằng ngày với đồng nghiệp",
                    "どんな食べ物が好きですか。",
                    "Bạn thích món ăn nào?",
                    ["Nêu tên món ăn bạn thích", "Dùng mẫu 〜が すきです và thêm lý do ngắn (おいしいです)"],
                    ["すき", "です", "おいしい", "たべもの", "すし", "らーめん", "ふぉー", "にほんりょうり"],
                    5, 1, 0.88,
                    "Gợi ý mẫu: すしが好きです。とてもおいしいですから。"),
            ]),

        new("LV4-6", "JSST LV4-6 (Sơ trung cấp)",
            ListeningMcqs:
            [
                new(
                    "Nghe thông báo thay đổi lịch hẹn: Cuộc họp được dời sang lúc nào?",
                    ["3 giờ chiều thứ Năm", "2 giờ chiều thứ Tư", "10 giờ sáng thứ Sáu", "4 giờ chiều thứ Ba"],
                    0,
                    "Thông báo nêu: 水曜日の会議は木曜日の午後三時に変更になりました (dời sang 3 giờ chiều thứ Năm).",
                    AudioScript: "お疲れ様です。連絡があります。今週の水曜日に予定していた会議ですが、部長の出張のため、木曜日の午後三時に変更になりました。",
                    AudioRate: 0.92,
                    ContextLabel: "Thay đổi lịch họp công ty"),
                new(
                    "Nghe hội thoại tại siêu thị: Tại sao người phụ nữ lại chọn mua táo ở góc bên phải?",
                    ["Vì đang giảm giá và trông rất tươi", "Vì táo màu xanh ngọt hơn", "Vì túi táo bên trái đã hết hàng", "Vì nhân viên tặng kèm hộp đựng"],
                    0,
                    "Người nói giải thích: 右のりんごは安くて新鮮そうだから (rẻ và trông tươi ngon).",
                    AudioScript: "女：りんごを買いたいんだけど、どっちがいいかな。男：左は大きいね。女：でも右のほうが安いし、新鮮そうだから、右のにするよ。",
                    AudioRate: 0.92,
                    ContextLabel: "Mua sắm ở siêu thị"),
                new(
                    "Nghe câu chuyện về chuyến du lịch Kyoto: Điều khiến người nói ấn tượng nhất là gì?",
                    ["Cảnh lá đỏ ở ngôi chùa rất đẹp", "Món ăn đường phố rất rẻ", "Khách sạn nằm ngay cạnh ga tàu", "Thời tiết ấm áp suốt tuần"],
                    0,
                    "Người nói nhấn mạnh: 特に、お寺の紅葉がとてもきれいで感動しました (đặc biệt ấn tượng với lá đỏ ở chùa).",
                    AudioScript: "先月、友達と京都へ旅行に行きました。美味しい抹茶スイーツも食べましたが、特に、お寺の紅葉がとてもきれいで感動しました。",
                    AudioRate: 0.92,
                    ContextLabel: "Kể lại chuyến du lịch"),
                new(
                    "Nghe cuộc gọi đặt lịch khám bệnh: Bệnh nhân cần mang theo thứ gì?",
                    ["Thẻ bảo hiểm y tế", "Hộ chiếu gốc", "Giấy giới thiệu công ty", "Ảnh thẻ 3x4"],
                    0,
                    "Lễ tân dặn: 初めてですので、保険証を忘れずにお持ちください (đừng quên mang theo thẻ bảo hiểm).",
                    AudioScript: "受付：明日の午前十一時でご予約をお取りしました。当院は初めてですので、保険証を忘れずにお持ちください。",
                    AudioRate: 0.92,
                    ContextLabel: "Đặt lịch khám phòng khám"),
                new(
                    "Nghe đoạn trao đổi về việc học tiếng Nhật: Người nam đang gặp khó khăn nhất ở kỹ năng nào?",
                    ["Nghe hội thoại tốc độ tự nhiên của người Nhật", "Viết bảng chữ Hiragana", "Đọc biển báo trên tàu điện", "Gõ bàn phím tiếng Nhật"],
                    0,
                    "Người nam chia sẻ: 日本人が普通に話すスピードだと、まだ聞き取るのが難しいです (nghe tốc độ nói bình thường còn khó).",
                    AudioScript: "女：日本語の勉強はどうですか。男：漢字は少しずつ覚えましたが、日本人が普通に話すスピードだと、まだ聞き取るのが難しいです。",
                    AudioRate: 0.92,
                    ContextLabel: "Trao đổi kinh nghiệm học tập"),
            ],
            SpeakingTasks:
            [
                new(
                    "Kể lại một trải nghiệm cuối tuần gần đây của bạn bằng tiếng Nhật (2–3 câu).",
                    "Trò chuyện sáng thứ Hai với đồng nghiệp",
                    "先週の週末はいかがでしたか。どこかへ出かけましたか。",
                    "Cuối tuần vừa rồi của bạn thế nào? Bạn có đi đâu chơi không?",
                    ["Kể địa điểm đã đi hoặc việc đã làm bằng thì quá khứ (〜ました)", "Nêu cảm nhận (たのしかったです / よかったです)"],
                    ["ました", "たのしかった", "よかった", "しゅうまつ", "いきました", "みました", "たべました", "やすみました"],
                    8, 1, 0.92,
                    "Gợi ý mẫu: 先週の週末は友達とカフェへ行きました。おいしいケーキを食べて、とても楽しかったです。"),
                new(
                    "Giải thích lý do bạn muốn xin nghỉ hoặc đi làm muộn với cấp trên một cách lịch sự.",
                    "Báo cáo lịch sự qua điện thoại",
                    "どうしましたか。今日の出勤時間に間に合いそうですか。",
                    "Có chuyện gì vậy? Hôm nay bạn có kịp giờ đi làm không?",
                    ["Xin lỗi mở đầu (すみません / もうしわけありません)", "Nêu lý do ngắn gọn (でんしゃがおくれました / たいちょうがわるい...)", "Nêu thời gian dự kiến đến hoặc xin phép nghỉ"],
                    ["すみません", "もうしわけ", "おくれ", "でんしゃ", "やすみ", "たいちょう", "じかん", "ます"],
                    8, 1, 0.92,
                    "Gợi ý mẫu: すみません。電車が遅れていて、十五分ほど遅刻しそうです。到着したらすぐご連絡します。"),
                new(
                    "Giới thiệu ngắn gọn về thành phố hoặc quê hương của bạn cho một người bạn Nhật.",
                    "Giao lưu văn hóa với bạn Nhật",
                    "あなたの出身地はどんなところですか。おすすめはありますか。",
                    "Quê hương bạn là nơi như thế nào? Có điểm gì gợi ý không?",
                    ["Mô tả đặc điểm (にぎやか / しずか / きれい...)", "Gợi ý 1 món ăn hoặc địa danh nổi tiếng (〜が ゆうめいです / おすすめです)"],
                    ["ゆうめい", "おすすめ", "おいしい", "きれい", "にぎやか", "まち", "です", "ます"],
                    8, 1, 0.92,
                    "Gợi ý mẫu: 私の出身地はハノイです。にぎやかな街で、フォーがとても美味しいのでおすすめです。"),
                new(
                    "Nói về mục tiêu học tiếng Nhật của bạn trong 1 năm tới.",
                    "Phỏng vấn định hướng học tập",
                    "これから日本語を使って、どんなことをしたいですか。",
                    "Sắp tới bạn muốn dùng tiếng Nhật để làm những việc gì?",
                    ["Dùng mẫu 〜たいです / 〜ようになりたいです", "Nêu mục tiêu cụ thể (công việc, du lịch, thi chứng chỉ...)"],
                    ["たいです", "にほんご", "しごと", "はなせる", "りょこう", "にほん", "べんきょう", "ます"],
                    8, 1, 0.92,
                    "Gợi ý mẫu: 日本語でスムーズに会話できるようになりたいです。将来は日本の会社で働きたいです。"),
            ]),

        new("LV7-8", "JSST LV7-8 (Trung cấp)",
            ListeningMcqs:
            [
                new(
                    "Nghe cuộc trao đổi dự án: Việc đầu tiên nhân viên cần hoàn thành trước 5 giờ chiều là gì?",
                    ["Gửi bản dự thảo báo cáo tiến độ cho trưởng nhóm kiểm tra", "Đặt phòng họp cho tuần sau", "In toàn bộ tài liệu cho khách hàng", "Lên lịch tuyển dụng nhân sự mới"],
                    0,
                    "Trưởng nhóm yêu cầu: まず今日の午後五時までに、進捗報告の下書きを送ってもらえますか.",
                    AudioScript: "上司：来週のクライアント会議に向けて準備を進めよう。まず今日の午後五時までに、進捗報告の下書きをメールで送ってもらえますか。部下：承知いたしました。すぐに取り掛かります。",
                    AudioRate: 0.96,
                    ContextLabel: "Phân công nhiệm vụ dự án"),
                new(
                    "Nghe ý kiến về làm việc từ xa (テレワーク): Điểm bất lợi lớn nhất người nói đề cập là gì?",
                    ["Khó trao đổi nhanh và dễ thiếu kết nối trong nhóm", "Chi phí điện nước tại nhà tăng cao", "Tốc độ mạng internet thường xuyên chậm", "Khó quản lý giờ ăn trưa"],
                    0,
                    "Người nói nêu: ちょっとした相談がしにくく、チーム内のコミュニケーションが減ってしまう点が課題です.",
                    AudioScript: "テレワークは通勤時間がなくなって効率的ですが、ちょっとした相談がしにくく、チーム内のコミュニケーションが減ってしまう点が一番の課題だと感じています。",
                    AudioRate: 0.96,
                    ContextLabel: "Thảo luận môi trường làm việc"),
                new(
                    "Nghe phản hồi của khách hàng về ứng dụng mới: Khách hàng đánh giá cao điều gì và muốn cải thiện điều gì?",
                    ["Giao diện dễ nhìn nhưng tốc độ tìm kiếm cần nhanh hơn", "Giá gói dịch vụ rẻ nhưng thiếu phiên bản di động", "Hỗ trợ khách hàng nhanh nhưng màu sắc quá tối", "Có nhiều tính năng nhưng khó đăng ký tài khoản"],
                    0,
                    "Khách nhận xét: デザインは見やすくなりましたが、検索機能もう少し速くなると助かります.",
                    AudioScript: "今回のアップデートでデザインはとても見やすくなりました。ただ、データが多いときに検索結果が出るまで少し時間がかかるので、そこを改善していただけると助かります。",
                    AudioRate: 0.96,
                    ContextLabel: "Tiếp nhận góp ý khách hàng"),
                new(
                    "Nghe thông báo đào tạo nội bộ: Nhân viên cần đăng ký tham gia bằng cách nào?",
                    ["Điền form trên hệ thống nội bộ trước thứ Sáu", "Gọi trực tiếp cho phòng nhân sự", "Gửi đơn giấy cho quản lý trực tiếp", "Không cần đăng ký trước, cứ đến thẳng hội trường"],
                    0,
                    "Thông báo dặn: 今週の金曜日までに社内ポータルのフォームから申し込んでください.",
                    AudioScript: "来月開催されるビジネスマナー研修のお知らせです。参加を希望される方は、今週の金曜日までに社内ポータルのフォームから申し込んでください。",
                    AudioRate: 0.96,
                    ContextLabel: "Thông báo đào tạo doanh nghiệp"),
                new(
                    "Nghe cuộc trao đổi khi gặp sự cố giao hàng: Phương án xử lý ngay lập tức là gì?",
                    ["Xin lỗi khách hàng và gửi hàng thay thế qua chuyển phát nhanh", "Hoàn tiền toàn bộ và hủy đơn hàng", "Chờ đến tuần sau kiểm tra lại kho", "Yêu cầu khách hàng tự đến đổi tại cửa hàng"],
                    0,
                    "Họ quyết định: すぐにお客様へお詫びの連絡をして、代替品を速達でお送りしましょう.",
                    AudioScript: "男：大変です、昨日の出荷分に商品違いがあったそうです。女：それは大変ですね。すぐにお客様へお詫びの連絡をして、代替品を速達でお送りしましょう。",
                    AudioRate: 0.96,
                    ContextLabel: "Xử lý sự cố khách hàng"),
            ],
            SpeakingTasks:
            [
                new(
                    "Bày tỏ quan điểm của bạn về làm việc từ xa (テレワーク) so với làm việc tại văn phòng (出社).",
                    "Thảo luận trong cuộc họp công ty",
                    "テレワークと出社、あなたはどちらの働き方が良いと思いますか。理由も教えてください。",
                    "Giữa làm việc từ xa và đến văn phòng, bạn thấy cách nào tốt hơn? Hãy nêu lý do.",
                    ["Nêu quan điểm rõ ràng (〜と思います / どちらもメリットがあります)", "Đưa ra ít nhất 1–2 lý do cụ thể (thời gian di chuyển, hiệu suất, giao tiếp nhóm...)"],
                    ["おもいます", "てれわーく", "しゅっしゃ", "りゆう", "つうきん", "こみゅにけーしょん", "こうりつ", "です", "ます"],
                    10, 1, 0.96,
                    "Gợi ý mẫu: 私はテレワークと出社を組み合わせるのが良いと思います。通勤時間を減らせる一方で、対面で相談する時間も大切だからです。"),
                new(
                    "Đề xuất giải pháp lịch sự với cấp trên khi tiến độ dự án bị chậm so với kế hoạch.",
                    "Báo cáo & đề xuất phương án (報連相)",
                    "プロジェクトが少し遅れているようですが、これからどう対応する予定ですか。",
                    "Dự án có vẻ hơi chậm tiến độ, sắp tới bạn dự định xử lý thế nào?",
                    ["Xác nhận tình hình và nhận trách nhiệm", "Đề xuất giải pháp cụ thể (ưu tiên đầu việc, phân bổ lại, cập nhật tiến độ hằng ngày)"],
                    ["もうしわけ", "たいおう", "よてい", "ゆうせん", "ほうこく", "きょうりょく", "じかん", "ます", "いたします"],
                    10, 1, 0.96,
                    "Gợi ý mẫu: ご心配をおかけして申し訳ありません。優先度の高い作業から集中して進め、毎日夕方に進捗をご報告いたします。"),
                new(
                    "Giải thích cách bạn giải tỏa căng thẳng sau giờ làm việc hoặc học tập.",
                    "Phỏng vấn giao tiếp trung cấp JSST",
                    "仕事や勉強でストレスがたまったとき、どのようにリフレッシュしていますか。",
                    "Khi bị căng thẳng vì công việc hoặc học tập, bạn thường thư giãn bằng cách nào?",
                    ["Nêu hoạt động giúp thư giãn (thể thao, nghe nhạc, đi dạo, trò chuyện...)", "Nêu hiệu quả mang lại (気分転換になります / 集中できます)"],
                    ["すとれす", "りふれっしゅ", "うんどう", "おんがく", "さんぽ", "きぶん", "やすみ", "ます", "です"],
                    10, 1, 0.96,
                    "Gợi ý mẫu: ストレスがたまったときは、公園を散歩したり好きな音楽を聴いたりします。体を動かすと良い気分転換になります。"),
                new(
                    "Trả lời câu hỏi tình huống: Nếu khách hàng phàn nàn về lỗi sản phẩm, bạn sẽ phản hồi bước đầu như thế nào?",
                    "Ứng xử chăm sóc khách hàng bằng kính ngữ",
                    "お客様から「届いた商品に傷がある」と連絡がありました。最初になんと伝えますか。",
                    "Khách hàng báo sản phẩm nhận được bị trầy xước. Câu đầu tiên bạn sẽ nói gì?",
                    ["Xin lỗi chân thành bằng kính ngữ (大変申し訳ございません)", "Cam kết kiểm tra và đổi mới nhanh chóng (確認いたします / 新しい商品をお送りいたします)"],
                    ["もうしわけ", "ごめいわく", "かくにん", "こうかん", "おくり", "いたします", "ございます"],
                    10, 1, 0.96,
                    "Gợi ý mẫu: このたびは大変ご迷惑をおかけし、誠に申し訳ございません。すぐに状況を確認し、新しい商品と交換させていただきます。"),
            ]),

        new("LV9-10", "JSST LV9-10 (Cao cấp)",
            ListeningMcqs:
            [
                new(
                    "Nghe bài phát biểu chiến lược của giám đốc: Yếu tố cốt lõi để công ty tăng trưởng bền vững trong 3 năm tới là gì?",
                    ["Nâng cao năng lực chuyển đổi số gắn liền với đào tạo nhân sự hiện có", "Cắt giảm toàn bộ chi nhánh địa phương", "Chỉ tập trung giảm giá sản phẩm để cạnh tranh", "Thuê ngoài hoàn toàn bộ phận phát triển sản phẩm"],
                    0,
                    "Giám đốc nhấn mạnh: デジタル化の推進と同時に、既存社員のリスキリングへの投資が不可欠です.",
                    AudioScript: "今後三年間の持続的な成長を実現するためには、単なるコスト削減ではなく、デジタル化の推進と同時に、既存社員のリスキリングへの投資が不可欠であると考えております。",
                    AudioRate: 1.0,
                    ContextLabel: "Phát biểu chiến lược doanh nghiệp"),
                new(
                    "Nghe đoạn đàm phán hợp đồng: Điều kiện để phía đối tác chấp nhận rút ngắn thời hạn giao hàng là gì?",
                    ["Phía đặt hàng xác nhận chốt yêu cầu kỹ thuật trước thứ Tư tuần này", "Tăng gấp đôi ngân sách toàn bộ dự án", "Bỏ qua giai đoạn kiểm thử chất lượng", "Thay đổi điều khoản bảo hành xuống còn 1 tháng"],
                    0,
                    "Đối tác đề nghị: 今週の水曜日までに最終仕様を確定していただければ、納期の短縮に対応可能です.",
                    AudioScript: "ご要望の納期短縮につきましては、今週の水曜日までに最終仕様を確定していただければ、開発体制を調整して対応可能でございます。",
                    AudioRate: 1.0,
                    ContextLabel: "Đàm phán điều khoản đối tác"),
                new(
                    "Nghe buổi tọa đàm xã hội về AI trong giáo dục: Chuyên gia lưu ý điều gì quan trọng nhất?",
                    ["AI là công cụ hỗ trợ cá nhân hóa, không thay thế vai trò định hướng tư duy của giáo viên", "Nên cấm hoàn toàn học sinh sử dụng AI", "AI có thể chấm điểm và giảng dạy thay 100% giáo viên", "Chi phí triển khai AI là rào cản duy nhất"],
                    0,
                    "Chuyên gia nhận định: AIは個別最適化を助ける道具であり、思考力を育てる教師の役割を置き換えるものではない.",
                    AudioScript: "教育現場におけるAI活用は、学習の個別最適化を大きく前進させますが、あくまで補助ツールであり、生徒の批判的思考力を育てる教師の役割を置き換えるものではありません。",
                    AudioRate: 1.0,
                    ContextLabel: "Tọa đàm chuyên môn về AI"),
                new(
                    "Nghe báo cáo phân tích thị trường: Nguyên nhân chính giúp doanh số quý 3 vượt mục tiêu là gì?",
                    ["Tỷ lệ khách hàng quay lại tăng mạnh nhờ cải thiện dịch vụ hậu mãi", "Chiến dịch quảng cáo truyền hình tăng ngân sách gấp ba", "Đối thủ cạnh tranh rút khỏi thị trường", "Tỷ giá ngoại tệ biến động thuận lợi"],
                    0,
                    "Báo cáo chỉ rõ: アフターサポートの強化によりリピート率が大幅に向上したことが最大の要因です.",
                    AudioScript: "第三四半期の売上が目標を上回った最大の要因は、新規広告よりも、アフターサポートの強化によって既存顧客のリピート率が大幅に向上した点にあります。",
                    AudioRate: 1.0,
                    ContextLabel: "Báo cáo kinh doanh quý"),
                new(
                    "Nghe cuộc trao đổi lãnh đạo về mở rộng thị trường quốc tế: Bước đi đầu tiên được thống nhất là gì?",
                    ["Thử nghiệm quy mô nhỏ với đối tác bản địa để kiểm chứng nhu cầu", "Mở ngay 5 văn phòng đại diện cùng lúc", "Giữ nguyên toàn bộ sản phẩm nội địa không chỉnh sửa", "Dừng kế hoạch mở rộng trong 5 năm"],
                    0,
                    "Họ kết luận: まずは現地パートナーと連携し、小規模なテストマーケティングから始めるべきです.",
                    AudioScript: "海外展開のリスクを抑えるためにも、最初から大規模投資をするのではなく、まずは現地パートナーと連携し、小規模なテストマーケティングから始めて需要を検証すべきだと考えます。",
                    AudioRate: 1.0,
                    ContextLabel: "Hoạch định mở rộng thị trường"),
            ],
            SpeakingTasks:
            [
                new(
                    "Trình bày quan điểm có cấu trúc (luận điểm – dẫn chứng – kết luận) về tác động của AI đối với thị trường lao động.",
                    "Thảo luận chuyên sâu cấp cao (JSST LV9-10)",
                    "AIの普及によって人間の働き方はどのように変わるとお考えですか。メリットと課題の両面からお話しください。",
                    "Bạn nghĩ sự phổ biến của AI sẽ làm thay đổi cách làm việc của con người như thế nào? Hãy trình bày cả mặt tích cực và thách thức.",
                    ["Nêu mặt tích cực (tự động hóa việc lặp lại, tăng năng suất)", "Nêu thách thức (cần học kỹ năng mới, kiểm chứng thông tin)", "Kết luận về vai trò sáng tạo/giao tiếp của con người"],
                    ["おもいます", "かんがえ", "めりっと", "かだい", "こうりつ", "にんげん", "すきる", "かつよう", "たいせつ", "ます"],
                    14, 1, 1.0,
                    "Gợi ý mẫu: AIの普及により定型業務が効率化される一方、新しいスキルを学び続ける姿勢が求められます。最終的な判断や創造性は人間の強みとして一層重要になると考えます。"),
                new(
                    "Thuyết phục khách hàng hoặc ban giám đốc thông qua một phương án cải tiến quy trình làm việc.",
                    "Thuyết trình đề xuất chiến lược (Business Pitch)",
                    "業務効率を高めるために、あなたの職場やチームにどのような改善案を提案しますか。",
                    "Để nâng cao hiệu suất công việc, bạn sẽ đề xuất giải pháp cải tiến nào cho nhóm hoặc tổ chức của mình?",
                    ["Chỉ ra vấn đề hiện tại ngắn gọn", "Đề xuất giải pháp khả thi", "Nêu kỳ vọng kết quả đo lường được (giảm thời gian, giảm sai sót...)"],
                    ["ていあん", "かいぜん", "こうりつ", "もんだい", "じかん", "ちーむ", "きょうゆう", "おもいます", "ます"],
                    14, 1, 1.0,
                    "Gợi ý mẫu: 情報共有のルールを統一し、週次の進捗を可視化する仕組みを提案します。これにより確認の手間を減らし、本来の業務に集中できる環境を作れると考えます。"),
                new(
                    "Xử lý tình huống đàm phán khó: Đối tác yêu cầu giảm giá sâu nhưng bạn cần giữ nguyên chất lượng và giá trị dịch vụ.",
                    "Đàm phán thương mại bằng kính ngữ cao cấp",
                    "取引先から「予算が厳しいので大幅に値引きしてほしい」と言われました。関係を保ちながらどう交渉しますか。",
                    "Đối tác yêu cầu giảm giá mạnh vì ngân sách hạn hẹp. Bạn sẽ đàm phán thế nào để vẫn giữ quan hệ tốt đẹp?",
                    ["Thể hiện sự thấu hiểu ngân sách của đối tác", "Giải thích lý do khó giảm giá trực tiếp để đảm bảo chất lượng", "Đề xuất phương án thay thế (chia giai đoạn, điều chỉnh phạm vi)"],
                    ["ごよさん", "ひんしつ", "ていあん", "だんかい", "はんい", "きょうりょく", "いたしかね", "ございます", "ます"],
                    14, 1, 1.0,
                    "Gợi ý mẫu: ご予算のご事情は十分に理解しております。ただ、品質を維持するため大幅な値引きは難しく、代わりに導入範囲を段階的に分けるプランをご提案させていただけますでしょうか。"),
                new(
                    "Phân tích một yếu tố văn hóa giao tiếp quan trọng khi làm việc trong môi trường đa quốc gia Nhật – Việt.",
                    "Giao tiếp liên văn hóa cấp cao",
                    "日本人と外国人が一緒に働くうえで、誤解を防ぐために最も大切なことは何だと思いますか。",
                    "Khi người Nhật và người nước ngoài làm việc cùng nhau, bạn cho rằng điều quan trọng nhất để tránh hiểu nhầm là gì?",
                    ["Nêu giá trị cốt lõi (báo cáo sớm 報連相, tôn trọng khác biệt, xác nhận rõ kỳ vọng)", "Đưa ví dụ thực tế ngắn gọn"],
                    ["ぶんか", "そんちょう", "こみゅにけーしょん", "ほうこく", "かくにん", "ごかい", "たいせつ", "おもいます", "ます"],
                    14, 1, 1.0,
                    "Gợi ý mẫu: 互いの文化の違いを前提として、曖昧な点をそのままにせず言葉で確認し合うことが最も大切だと思います。早めの報告と丁寧なすり合わせが信頼関係につながります。"),
            ]),
    ];
}
