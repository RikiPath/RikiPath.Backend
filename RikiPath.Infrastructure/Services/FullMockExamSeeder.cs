using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Infrastructure.Services;

/// <summary>
/// Seed bộ đề Thi thử JLPT chuẩn (<see cref="ExamKind.FullMockTest"/>) từ N5 đến N2.
/// Hoàn toàn idempotent (kiểm tra theo Title + CertificateLevelId + ExamKind) và không cần migration.
/// </summary>
public sealed class FullMockExamSeeder(
    AppDbContext db,
    ILogger<FullMockExamSeeder> logger)
{
    public sealed record SeedResult(
        bool SchemaReady,
        int ExamsAdded,
        int SectionsAdded,
        int QuestionsAdded);

    public async Task<SeedResult> SeedAsync(CancellationToken ct = default)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            if (!await IsSchemaReadyAsync(ct))
            {
                logger.LogWarning("Database schema is not ready for FullMockExamSeeder; skipping.");
                return new SeedResult(false, 0, 0, 0);
            }

            var levels = await db.CertificateLevels
                .Where(l => !l.IsDeleted)
                .ToListAsync(ct);
            var levelByCode = levels
                .GroupBy(l => l.Code.Trim().ToUpperInvariant())
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var skills = await db.LanguageSkills
                .Where(s => !s.IsDeleted)
                .ToListAsync(ct);

            var vocabSkill = FindSkill(skills, "VOCABULARY", "Vocabulary");
            var grammarSkill = FindSkill(skills, "GRAMMAR", "Grammar");
            var readingSkill = FindSkill(skills, "READING", "Reading");
            var listeningSkill = FindSkill(skills, "LISTENING", "Listening");

            if (vocabSkill is null || grammarSkill is null || readingSkill is null)
            {
                logger.LogWarning("Core JLPT LanguageSkills (Vocabulary/Grammar/Reading) are missing; skipping FullMockExamSeeder.");
                return new SeedResult(true, 0, 0, 0);
            }

            var certificateSections = await db.CertificateSections
                .Where(cs => !cs.IsDeleted)
                .ToListAsync(ct);

            var existingFullMockKeys = (await db.MockTests
                .AsNoTracking()
                .Where(t => !t.IsDeleted && !t.IsArchivedVersion && t.ExamKind == ExamKind.FullMockTest)
                .Select(t => new { t.Title, t.CertificateLevelId })
                .ToListAsync(ct))
                .Select(x => ExamKey(x.Title, x.CertificateLevelId))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var now = DateTime.UtcNow;
            var examsAdded = 0;
            var sectionsAdded = 0;
            var questionsAdded = 0;

            foreach (var examSeed in FullMockExamSeedData.Exams)
            {
                if (!levelByCode.TryGetValue(examSeed.LevelCode, out var level))
                    continue;

                if (existingFullMockKeys.Contains(ExamKey(examSeed.Title, level.Id)))
                    continue;

                var vocabCertSection = FindCertificateSection(certificateSections, level.Id, examSeed.VocabSectionCode, "VOCAB");
                var grammarCertSection = FindCertificateSection(certificateSections, level.Id, examSeed.GrammarSectionCode, "GRAMMAR");
                var readingCertSection = FindCertificateSection(certificateSections, level.Id, examSeed.ReadingSectionCode, "READING");
                var listeningCertSection = FindCertificateSection(certificateSections, level.Id, examSeed.ListeningSectionCode, "LISTENING");

                if (vocabCertSection is null || grammarCertSection is null || readingCertSection is null)
                    continue;

                // Lấy tối đa 4 câu Nghe hiểu có sẵn AudioUrl thực tế cùng cấp độ trong DB (nếu có).
                var listeningTemplates = listeningSkill is not null && listeningCertSection is not null
                    ? await LoadReusableListeningQuestionsAsync(level.Id, listeningSkill.Id, 4, ct)
                    : [];

                var includedSkills = new List<string> { vocabSkill.Name, grammarSkill.Name, readingSkill.Name };
                if (listeningTemplates.Count > 0 && listeningSkill is not null)
                    includedSkills.Add(listeningSkill.Name);

                var exam = new MockTest
                {
                    Title = examSeed.Title,
                    Description = examSeed.Description,
                    TimeLimitMinutes = examSeed.TimeLimitMinutes,
                    CertificateLevelId = level.Id,
                    ExamKind = ExamKind.FullMockTest,
                    Version = 1,
                    IsArchivedVersion = false,
                    IsManagedWorkflow = false,
                    IncludedSkillsJson = JsonSerializer.Serialize(includedSkills),
                    TagsJson = JsonSerializer.Serialize(new[] { "JLPT", examSeed.LevelCode, "FullMockTest" }),
                    SourceType = "Seed",
                    SourceReference = FullMockExamSeedData.SeedSourceReference,
                    CreatedDate = now,
                    Sections = [],
                };

                // 1. Vocabulary section
                var vocabSection = BuildQuestionSection(
                    title: $"Phần 1 · Kiến thức ngôn ngữ – Từ vựng ({examSeed.LevelCode})",
                    sortOrder: 1,
                    languageSkillId: vocabSkill.Id,
                    certificateSectionId: vocabCertSection.Id,
                    durationMinutes: examSeed.VocabDurationMinutes,
                    instructions: "Chọn đáp án đúng nhất cho từng câu hỏi từ vựng và chữ Hán.",
                    questions: examSeed.VocabQuestions,
                    levelCode: examSeed.LevelCode,
                    now: now);
                exam.Sections.Add(vocabSection);
                sectionsAdded++;
                questionsAdded += vocabSection.Questions!.Count;

                // 2. Grammar section
                var grammarSection = BuildQuestionSection(
                    title: $"Phần 2 · Kiến thức ngôn ngữ – Ngữ pháp ({examSeed.LevelCode})",
                    sortOrder: 2,
                    languageSkillId: grammarSkill.Id,
                    certificateSectionId: grammarCertSection.Id,
                    durationMinutes: examSeed.GrammarDurationMinutes,
                    instructions: "Chọn trợ từ, dạng động từ hoặc mẫu ngữ pháp phù hợp nhất với ngữ cảnh.",
                    questions: examSeed.GrammarQuestions,
                    levelCode: examSeed.LevelCode,
                    now: now);
                exam.Sections.Add(grammarSection);
                sectionsAdded++;
                questionsAdded += grammarSection.Questions!.Count;

                // 3. Reading section with shared ContentPassage
                var readingSection = BuildReadingSection(
                    title: $"Phần 3 · Đọc hiểu ({examSeed.LevelCode})",
                    sortOrder: 3,
                    languageSkillId: readingSkill.Id,
                    certificateSectionId: readingCertSection.Id,
                    durationMinutes: examSeed.ReadingDurationMinutes,
                    passageSeed: examSeed.ReadingPassage,
                    levelCode: examSeed.LevelCode,
                    now: now);
                exam.Sections.Add(readingSection);
                sectionsAdded++;
                questionsAdded += readingSection.Questions!.Count;

                // 4. Listening section (chỉ thêm khi có sẵn câu nghe kèm AudioUrl thực tế cùng cấp độ)
                if (listeningTemplates.Count > 0 && listeningSkill is not null && listeningCertSection is not null)
                {
                    var listeningSection = BuildClonedListeningSection(
                        title: $"Phần 4 · Nghe hiểu ({examSeed.LevelCode})",
                        sortOrder: 4,
                        languageSkillId: listeningSkill.Id,
                        certificateSectionId: listeningCertSection.Id,
                        durationMinutes: examSeed.ListeningDurationMinutes,
                        templates: listeningTemplates,
                        levelCode: examSeed.LevelCode,
                        now: now);
                    exam.Sections.Add(listeningSection);
                    sectionsAdded++;
                    questionsAdded += listeningSection.Questions!.Count;
                }

                db.MockTests.Add(exam);
                await db.SaveChangesAsync(ct);

                existingFullMockKeys.Add(ExamKey(examSeed.Title, level.Id));
                examsAdded++;
            }

            if (examsAdded > 0)
            {
                logger.LogInformation(
                    "FullMockExamSeeder completed: +{Exams} full mock exams, +{Sections} sections, +{Questions} questions.",
                    examsAdded,
                    sectionsAdded,
                    questionsAdded);
            }

            return new SeedResult(true, examsAdded, sectionsAdded, questionsAdded);
        });
    }

    private async Task<List<MockQuestion>> LoadReusableListeningQuestionsAsync(
        int certificateLevelId,
        int listeningSkillId,
        int take,
        CancellationToken ct)
    {
        var candidates = await db.Set<MockQuestion>()
            .AsNoTracking()
            .Include(q => q.Options)
            .Include(q => q.Passage)
            .Where(q => !q.IsDeleted &&
                !q.IsArchivedVersion &&
                q.QuestionType == "SingleChoice" &&
                q.MockTestSection != null &&
                !q.MockTestSection.IsDeleted &&
                q.MockTestSection.LanguageSkillId == listeningSkillId &&
                q.MockTestSection.MockTest != null &&
                !q.MockTestSection.MockTest.IsDeleted &&
                q.MockTestSection.MockTest.CertificateLevelId == certificateLevelId &&
                (!string.IsNullOrWhiteSpace(q.AudioUrl) || (q.Passage != null && !string.IsNullOrWhiteSpace(q.Passage.AudioUrl))))
            .OrderBy(q => q.Id)
            .Take(take * 4)
            .ToListAsync(ct);

        var picked = new List<MockQuestion>(take);
        var seenFingerprints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in candidates)
        {
            if (picked.Count >= take)
                break;

            var audioUrl = candidate.AudioUrl ?? candidate.Passage?.AudioUrl;
            if (string.IsNullOrWhiteSpace(audioUrl) || string.IsNullOrWhiteSpace(candidate.QuestionText))
                continue;

            var validOptions = (candidate.Options ?? [])
                .Where(o => !o.IsDeleted &&
                    !string.IsNullOrWhiteSpace(o.OptionText) &&
                    !o.OptionText.Contains("(Chính xác)", StringComparison.OrdinalIgnoreCase) &&
                    !o.OptionText.Contains("(Correct)", StringComparison.OrdinalIgnoreCase))
                .OrderBy(o => o.SortOrder)
                .ThenBy(o => o.Id)
                .ToList();

            if (validOptions.Count < 2)
                continue;
            if (validOptions.Select(o => o.OptionText.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != validOptions.Count)
                continue;
            if (validOptions.Count(o => o.IsCorrect) != 1)
                continue;

            var dedupKey = $"{audioUrl.Trim()}|{candidate.QuestionText.Trim()}";
            if (!seenFingerprints.Add(dedupKey))
                continue;

            picked.Add(candidate);
        }

        return picked;
    }

    private static MockTestSection BuildQuestionSection(
        string title,
        int sortOrder,
        int languageSkillId,
        int certificateSectionId,
        int durationMinutes,
        string instructions,
        FullMockExamSeedData.QuestionSeed[] questions,
        string levelCode,
        DateTime now)
    {
        var section = new MockTestSection
        {
            Title = title,
            SortOrder = sortOrder,
            LanguageSkillId = languageSkillId,
            CertificateSectionId = certificateSectionId,
            DurationMinutes = durationMinutes,
            MaxScore = 60,
            PassingScore = 19,
            Instructions = instructions,
            CreatedDate = now,
            Questions = [],
        };

        for (var i = 0; i < questions.Length; i++)
        {
            var q = questions[i];
            section.Questions.Add(BuildSingleChoiceQuestion(q, i + 1, levelCode, passage: null, now: now));
        }

        return section;
    }

    private static MockTestSection BuildReadingSection(
        string title,
        int sortOrder,
        int languageSkillId,
        int certificateSectionId,
        int durationMinutes,
        FullMockExamSeedData.ReadingPassageSeed passageSeed,
        string levelCode,
        DateTime now)
    {
        var section = new MockTestSection
        {
            Title = title,
            SortOrder = sortOrder,
            LanguageSkillId = languageSkillId,
            CertificateSectionId = certificateSectionId,
            DurationMinutes = durationMinutes,
            MaxScore = 60,
            PassingScore = 19,
            Instructions = passageSeed.Instructions,
            CreatedDate = now,
            Passages = [],
            Questions = [],
        };

        var passage = new ContentPassage
        {
            PassageCode = passageSeed.PassageCode,
            Title = passageSeed.Title,
            Instructions = passageSeed.Instructions,
            PassageText = passageSeed.PassageText,
            SortOrder = 1,
            SourceReference = FullMockExamSeedData.SeedSourceReference,
            ContentFingerprint = ComputeFingerprint($"PASSAGE|{levelCode}|{passageSeed.PassageCode}|{passageSeed.Title}"),
            MockTestSection = section,
            CreatedDate = now,
        };
        section.Passages.Add(passage);

        for (var i = 0; i < passageSeed.Questions.Length; i++)
        {
            var q = passageSeed.Questions[i];
            section.Questions.Add(BuildSingleChoiceQuestion(q, i + 1, levelCode, passage: passage, now: now));
        }

        return section;
    }

    private static MockTestSection BuildClonedListeningSection(
        string title,
        int sortOrder,
        int languageSkillId,
        int certificateSectionId,
        int durationMinutes,
        List<MockQuestion> templates,
        string levelCode,
        DateTime now)
    {
        var section = new MockTestSection
        {
            Title = title,
            SortOrder = sortOrder,
            LanguageSkillId = languageSkillId,
            CertificateSectionId = certificateSectionId,
            DurationMinutes = durationMinutes,
            MaxScore = 60,
            PassingScore = 19,
            Instructions = "Nghe kỹ từng đoạn hội thoại và chọn đáp án đúng nhất.",
            CreatedDate = now,
            Questions = [],
        };

        for (var i = 0; i < templates.Count; i++)
        {
            var src = templates[i];
            var audioUrl = src.AudioUrl ?? src.Passage?.AudioUrl;
            var audioTranscript = src.AudioTranscript ?? src.Passage?.AudioTranscript;
            var validOptions = (src.Options ?? [])
                .Where(o => !o.IsDeleted)
                .OrderBy(o => o.SortOrder)
                .ThenBy(o => o.Id)
                .ToList();

            var cloned = new MockQuestion
            {
                QuestionText = src.QuestionText,
                QuestionType = "SingleChoice",
                AudioUrl = audioUrl,
                AudioTranscript = audioTranscript,
                ImageUrl = src.ImageUrl,
                Explanation = src.Explanation,
                SortOrder = i + 1,
                GroupSortOrder = i + 1,
                Difficulty = levelCode,
                Topic = src.Topic ?? $"Nghe hiểu {levelCode}",
                SourceType = "Seed",
                SourceReference = FullMockExamSeedData.SeedSourceReference,
                ContentFingerprint = ComputeFingerprint($"FULLMOCK-LISTEN|{levelCode}|{i + 1}|{audioUrl}|{src.QuestionText}"),
                CreatedDate = now,
                Options = validOptions.Select((o, optIdx) => new MockQuestionOption
                {
                    OptionText = o.OptionText,
                    ImageUrl = o.ImageUrl,
                    Explanation = o.Explanation,
                    IsCorrect = o.IsCorrect,
                    SortOrder = optIdx + 1,
                    CreatedDate = now,
                }).ToList(),
            };

            section.Questions.Add(cloned);
        }

        return section;
    }

    private static MockQuestion BuildSingleChoiceQuestion(
        FullMockExamSeedData.QuestionSeed seed,
        int sortOrder,
        string levelCode,
        ContentPassage? passage,
        DateTime now)
    {
        var optionCount = seed.Options.Length;
        var shift = optionCount > 1
            ? (sortOrder + (levelCode.Length > 1 ? levelCode[1] : 0)) % optionCount
            : 0;

        var options = new List<MockQuestionOption>(optionCount);
        for (var displayIdx = 0; displayIdx < optionCount; displayIdx++)
        {
            var sourceIdx = (displayIdx + shift) % optionCount;
            var isCorrect = sourceIdx == seed.CorrectIndex;
            options.Add(new MockQuestionOption
            {
                OptionText = seed.Options[sourceIdx],
                IsCorrect = isCorrect,
                Explanation = isCorrect ? seed.Explanation : null,
                SortOrder = displayIdx + 1,
                CreatedDate = now,
            });
        }

        return new MockQuestion
        {
            QuestionText = seed.QuestionText,
            QuestionType = "SingleChoice",
            Explanation = seed.Explanation,
            SortOrder = sortOrder,
            GroupSortOrder = sortOrder,
            Passage = passage,
            Difficulty = levelCode,
            Topic = seed.Topic,
            SourceType = "Seed",
            SourceReference = FullMockExamSeedData.SeedSourceReference,
            ContentFingerprint = ComputeFingerprint($"FULLMOCK|{levelCode}|{sortOrder}|{seed.QuestionText}"),
            CreatedDate = now,
            Options = options,
        };
    }

    private static LanguageSkill? FindSkill(List<LanguageSkill> skills, string code, string name) =>
        skills.FirstOrDefault(s =>
            string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    private static CertificateSection? FindCertificateSection(
        List<CertificateSection> sections,
        int certificateLevelId,
        string exactCode,
        string codeSuffix)
    {
        var levelSections = sections.Where(s => s.CertificateLevelId == certificateLevelId).ToList();
        return levelSections.FirstOrDefault(s => string.Equals(s.Code, exactCode, StringComparison.OrdinalIgnoreCase))
            ?? levelSections.FirstOrDefault(s => s.Code.EndsWith(codeSuffix, StringComparison.OrdinalIgnoreCase))
            ?? levelSections.FirstOrDefault();
    }

    private static string ExamKey(string title, int levelId) =>
        $"{levelId}|{title.Trim().ToUpperInvariant()}";

    private static string ComputeFingerprint(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private async Task<bool> IsSchemaReadyAsync(CancellationToken ct)
    {
        try
        {
            _ = await db.CertificateLevels.AsNoTracking().AnyAsync(ct);
            _ = await db.CertificateSections.AsNoTracking().AnyAsync(ct);
            _ = await db.MockTests.AsNoTracking().AnyAsync(ct);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
