using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Infrastructure.Services;

/// <summary>
/// Seed bộ bài học &amp; bài luyện tập Speaking và Writing từ cơ bản (N5) đến đi làm / công sở (N2).
/// Hoàn toàn idempotent (kiểm tra theo SourceProvenance + tiêu đề/cấp độ/kỹ năng) và không cần migration.
/// </summary>
public sealed class SpeakingWritingCurriculumSeeder(
    AppDbContext db,
    ILogger<SpeakingWritingCurriculumSeeder> logger)
{
    public sealed record SeedResult(
        bool SchemaReady,
        int TopicsAdded,
        int LessonsAdded,
        int VocabulariesAdded,
        int GrammarsAdded,
        int QuickCheckExercisesAdded,
        int SelfPracticeSetsAdded);

    public async Task<SeedResult> SeedAsync(CancellationToken ct = default)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            if (!await IsSchemaReadyAsync(ct))
            {
                logger.LogWarning("Database schema is not ready for SpeakingWritingCurriculumSeeder; skipping.");
                return new SeedResult(false, 0, 0, 0, 0, 0, 0);
            }

            // Đảm bảo luôn có 2 kỹ năng WRITING và SPEAKING (kể cả trên DB mới migrate chưa nạp snapshot).
            var skills = await db.LanguageSkills
                .Where(s => !s.IsDeleted)
                .ToListAsync(ct);

            var writingSkill = skills.FirstOrDefault(s => string.Equals(s.Code, "WRITING", StringComparison.OrdinalIgnoreCase));
            if (writingSkill is null)
            {
                writingSkill = new LanguageSkill
                {
                    Code = "WRITING",
                    Name = "Writing",
                    Description = "Japanese writing skill from basic sentences to workplace business communication.",
                    CreatedDate = DateTime.UtcNow,
                };
                db.LanguageSkills.Add(writingSkill);
                await db.SaveChangesAsync(ct);
            }

            var speakingSkill = skills.FirstOrDefault(s => string.Equals(s.Code, "SPEAKING", StringComparison.OrdinalIgnoreCase));
            if (speakingSkill is null)
            {
                speakingSkill = new LanguageSkill
                {
                    Code = "SPEAKING",
                    Name = "Speaking",
                    Description = "Japanese speaking skill from everyday conversations to workplace meetings and keigo.",
                    CreatedDate = DateTime.UtcNow,
                };
                db.LanguageSkills.Add(speakingSkill);
                await db.SaveChangesAsync(ct);
            }

            var skillByCode = new Dictionary<string, LanguageSkill>(StringComparer.OrdinalIgnoreCase)
            {
                ["WRITING"] = writingSkill,
                ["SPEAKING"] = speakingSkill,
            };

            var levels = await db.CertificateLevels
                .Where(l => !l.IsDeleted)
                .ToListAsync(ct);
            var levelByCode = levels
                .GroupBy(l => l.Code.Trim().ToUpperInvariant())
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var existingTopics = await db.Topics
                .Where(t => !t.IsDeleted)
                .ToListAsync(ct);
            var topicByTitle = existingTopics
                .GroupBy(t => t.Title.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var existingLessons = await db.Lessons
                .Where(l => !l.IsDeleted && (l.LanguageSkillId == writingSkill.Id || l.LanguageSkillId == speakingSkill.Id))
                .Select(l => new { l.Title, l.CertificateLevelId, l.LanguageSkillId, l.SourceProvenance })
                .ToListAsync(ct);
            var existingLessonKeys = new HashSet<string>(
                existingLessons.Select(l => LessonKey(l.Title, l.CertificateLevelId, l.LanguageSkillId)),
                StringComparer.OrdinalIgnoreCase);

            var existingSelfPractice = await db.PracticeExercises
                .Where(e => !e.IsDeleted && e.Scope == PracticeExerciseScopes.SelfPractice
                    && (e.LanguageSkillId == writingSkill.Id || e.LanguageSkillId == speakingSkill.Id))
                .Select(e => new { e.Title, e.CertificateLevelId, e.LanguageSkillId })
                .ToListAsync(ct);
            var existingSelfPracticeKeys = new HashSet<string>(
                existingSelfPractice.Select(e => LessonKey(e.Title, e.CertificateLevelId, e.LanguageSkillId)),
                StringComparer.OrdinalIgnoreCase);

            var topicsAdded = 0;
            var lessonsAdded = 0;
            var vocabsAdded = 0;
            var grammarsAdded = 0;
            var quickChecksAdded = 0;
            var selfPracticeAdded = 0;

            await using var tx = await db.Database.BeginTransactionAsync(ct);

            foreach (var spec in SpeakingWritingCurriculumSeedData.Lessons)
            {
                if (!skillByCode.TryGetValue(spec.SkillCode, out var skill)) continue;
                if (!levelByCode.TryGetValue(spec.LevelCode, out var level)) continue;

                var lessonKey = LessonKey(spec.Title, level.Id, skill.Id);
                if (existingLessonKeys.Contains(lessonKey)) continue;

                if (!topicByTitle.TryGetValue(spec.TopicTitle, out var topic))
                {
                    topic = new Topic
                    {
                        Title = spec.TopicTitle,
                        Description = spec.TopicDescription,
                        CreatedDate = DateTime.UtcNow,
                    };
                    db.Topics.Add(topic);
                    await db.SaveChangesAsync(ct);
                    topicByTitle[spec.TopicTitle] = topic;
                    topicsAdded++;
                }

                var lesson = new Lesson
                {
                    Title = spec.Title,
                    Description = spec.Description,
                    LearningObjectives = spec.LearningObjectives,
                    EstimatedMinutes = spec.EstimatedMinutes,
                    SortOrder = spec.SortOrder,
                    TopicId = topic.Id,
                    CertificateLevelId = level.Id,
                    LanguageSkillId = skill.Id,
                    Status = ContentStatus.Published,
                    Version = 1,
                    SourceProvenance = SpeakingWritingCurriculumSeedData.ProvenanceTag,
                    CreatedDate = DateTime.UtcNow,
                };
                db.Lessons.Add(lesson);
                await db.SaveChangesAsync(ct);
                existingLessonKeys.Add(lessonKey);
                lessonsAdded++;

                foreach (var v in spec.Vocabularies)
                {
                    var vocab = new Vocabulary
                    {
                        Word = v.Word,
                        Reading = v.Reading,
                        Meaning = v.Meaning,
                        ExampleSentence = v.ExampleSentence,
                        ExampleSentenceMeaning = v.ExampleMeaning,
                        Status = ContentStatus.Published,
                        Version = 1,
                        CreatedDate = DateTime.UtcNow,
                    };
                    db.Vocabularies.Add(vocab);
                    await db.SaveChangesAsync(ct);
                    vocabsAdded++;

                    db.LessonVocabularies.Add(new LessonVocabulary
                    {
                        LessonId = lesson.Id,
                        VocabularyId = vocab.Id,
                    });
                    db.ContentLevelMappings.Add(new ContentLevelMapping
                    {
                        CertificateLevelId = level.Id,
                        VocabularyId = vocab.Id,
                        CreatedDate = DateTime.UtcNow,
                    });
                }

                foreach (var g in spec.Grammars)
                {
                    var grammar = new GrammarPattern
                    {
                        Title = g.Title,
                        Structure = g.Structure,
                        UsageNotes = g.UsageNotes,
                        ExampleSentence = g.ExampleSentence,
                        ExampleSentenceMeaning = g.ExampleMeaning,
                        Status = ContentStatus.Published,
                        Version = 1,
                        CreatedDate = DateTime.UtcNow,
                    };
                    db.GrammarPatterns.Add(grammar);
                    await db.SaveChangesAsync(ct);
                    grammarsAdded++;

                    db.LessonGrammars.Add(new LessonGrammar
                    {
                        LessonId = lesson.Id,
                        GrammarPatternId = grammar.Id,
                    });
                    db.ContentLevelMappings.Add(new ContentLevelMapping
                    {
                        CertificateLevelId = level.Id,
                        GrammarPatternId = grammar.Id,
                        CreatedDate = DateTime.UtcNow,
                    });
                }

                if (spec.QuickCheckQuestions.Length > 0)
                {
                    var exercise = new PracticeExercise
                    {
                        Title = $"Kiểm tra nhanh · {spec.Title}",
                        Description = "Củng cố mẫu câu, ngữ cảnh giao tiếp và cách diễn đạt tự nhiên sau bài học.",
                        Scope = PracticeExerciseScopes.LessonQuickCheck,
                        LessonId = lesson.Id,
                        TopicId = topic.Id,
                        CertificateLevelId = level.Id,
                        LanguageSkillId = skill.Id,
                        SortOrder = spec.SortOrder,
                        PassingScorePercent = 60,
                        CreatedDate = DateTime.UtcNow,
                    };
                    db.PracticeExercises.Add(exercise);
                    await db.SaveChangesAsync(ct);
                    quickChecksAdded++;

                    for (var qi = 0; qi < spec.QuickCheckQuestions.Length; qi++)
                    {
                        var q = spec.QuickCheckQuestions[qi];
                        var question = new PracticeQuestion
                        {
                            PracticeExerciseId = exercise.Id,
                            QuestionText = q.QuestionText,
                            Explanation = q.Explanation,
                            SortOrder = qi + 1,
                            Points = 1.0,
                            CreatedDate = DateTime.UtcNow,
                        };
                        db.PracticeQuestions.Add(question);
                        await db.SaveChangesAsync(ct);

                        for (var oi = 0; oi < q.Options.Length; oi++)
                        {
                            db.PracticeQuestionOptions.Add(new PracticeQuestionOption
                            {
                                PracticeQuestionId = question.Id,
                                OptionText = q.Options[oi],
                                IsCorrect = oi == q.CorrectOptionIndex,
                                SortOrder = oi + 1,
                                CreatedDate = DateTime.UtcNow,
                            });
                        }
                    }
                }

                await db.SaveChangesAsync(ct);
            }

            foreach (var set in SpeakingWritingCurriculumSeedData.SelfPracticeSets)
            {
                if (!skillByCode.TryGetValue(set.SkillCode, out var skill)) continue;
                if (!levelByCode.TryGetValue(set.LevelCode, out var level)) continue;

                var setKey = LessonKey(set.Title, level.Id, skill.Id);
                if (existingSelfPracticeKeys.Contains(setKey)) continue;

                var exercise = new PracticeExercise
                {
                    Title = set.Title,
                    Description = set.Description,
                    Scope = PracticeExerciseScopes.SelfPractice,
                    CertificateLevelId = level.Id,
                    LanguageSkillId = skill.Id,
                    SortOrder = set.SortOrder,
                    PassingScorePercent = 60,
                    CreatedDate = DateTime.UtcNow,
                };
                db.PracticeExercises.Add(exercise);
                await db.SaveChangesAsync(ct);
                existingSelfPracticeKeys.Add(setKey);
                selfPracticeAdded++;

                for (var pi = 0; pi < set.Prompts.Length; pi++)
                {
                    var p = set.Prompts[pi];
                    db.PracticeQuestions.Add(new PracticeQuestion
                    {
                        PracticeExerciseId = exercise.Id,
                        QuestionText = p.QuestionText,
                        Explanation = p.Explanation,
                        SortOrder = pi + 1,
                        Points = 1.0,
                        CreatedDate = DateTime.UtcNow,
                    });
                }

                await db.SaveChangesAsync(ct);
            }

            await tx.CommitAsync(ct);

            if (lessonsAdded > 0 || selfPracticeAdded > 0)
            {
                logger.LogInformation(
                    "Speaking & Writing curriculum seeded: {Topics} topics, {Lessons} lessons, {Vocabs} vocabularies, {Grammars} grammars, {QuickChecks} quick-checks, {SelfPractice} level self-practice sets.",
                    topicsAdded, lessonsAdded, vocabsAdded, grammarsAdded, quickChecksAdded, selfPracticeAdded);
            }

            return new SeedResult(true, topicsAdded, lessonsAdded, vocabsAdded, grammarsAdded, quickChecksAdded, selfPracticeAdded);
        });
    }

    private async Task<bool> IsSchemaReadyAsync(CancellationToken ct)
    {
        try
        {
            _ = await db.Lessons.AsNoTracking().Select(l => l.Id).FirstOrDefaultAsync(ct);
            _ = await db.PracticeExercises.AsNoTracking().Select(e => e.Id).FirstOrDefaultAsync(ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string LessonKey(string title, int? levelId, int? skillId)
        => $"{title.Trim()}|{levelId ?? 0}|{skillId ?? 0}";
}
