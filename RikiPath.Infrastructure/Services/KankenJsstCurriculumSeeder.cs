using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Infrastructure.Services;

/// <summary>
/// Idempotent Development seeder providing complete structured curriculum Lessons
/// (Topics, Lessons, Vocabularies, Kanjis, Grammars, QuickChecks, GroupQuizzes, and StageAssessments)
/// for all 6 Kanken levels (10-kyu – 5-kyu) and all 4 JSST levels (LV1-3 – LV9-10).
/// Reuses existing curriculum entities — zero new tables or migrations.
/// </summary>
public sealed class KankenJsstCurriculumSeeder(
    AppDbContext db,
    ILogger<KankenJsstCurriculumSeeder> logger)
{
    public const string ProvenanceTag = "RikiPath.Seed.KankenJsstCurriculum.v1";

    public sealed record SeedResult(
        bool SchemaReady,
        int TopicsAdded,
        int LessonsAdded,
        int ExercisesAdded);

    private sealed record VocabItem(string Word, string Reading, string Meaning, string Example, string ExampleVi);
    private sealed record GrammarItem(string Title, string Structure, string UsageNotes, string Example, string ExampleVi);
    private sealed record QuizItem(string Question, string[] Options, int CorrectIndex, string Explanation);

    private sealed record LessonSpec(
        string LevelCode,
        string SkillCode,
        string StageCode,
        string TopicTitle,
        string TopicDescription,
        string Title,
        string Description,
        string LearningObjectives,
        int EstimatedMinutes,
        int SortOrder,
        string[] KanjiChars,
        VocabItem[] Vocabularies,
        GrammarItem[] Grammars,
        QuizItem[] QuickChecks);

    private sealed record LevelCurriculumSpec(
        string CertificateName,
        string LevelCode,
        string DisplayName,
        string PrimarySkillCode,
        string SecondarySkillCode,
        string Stage1Title,
        string Stage1Desc,
        string Stage2Title,
        string Stage2Desc,
        string Stage3Title,
        string Stage3Desc,
        LessonSpec[] Lessons,
        QuizItem[] StageAssessmentQuestions);

    public async Task<SeedResult> SeedAsync(CancellationToken ct = default)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            if (!await IsSchemaReadyAsync(ct))
            {
                logger.LogWarning("Database schema is not ready for KankenJsstCurriculumSeeder; skipping.");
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

            var skillByCode = new Dictionary<string, LanguageSkill>(StringComparer.OrdinalIgnoreCase)
            {
                ["KANJI"] = kanjiSkill,
                ["WRITING"] = writingSkill,
                ["LISTENING"] = listeningSkill,
                ["SPEAKING"] = speakingSkill,
            };

            var existingTopics = await db.Topics
                .Where(t => !t.IsDeleted)
                .ToListAsync(ct);
            var topicByTitle = existingTopics
                .GroupBy(t => t.Title.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var existingLessons = await db.Lessons
                .AsNoTracking()
                .Where(l => !l.IsDeleted)
                .Select(l => new { l.Title, l.CertificateLevelId, l.LanguageSkillId })
                .ToListAsync(ct);
            var existingLessonKeys = new HashSet<string>(
                existingLessons.Select(l => $"{l.Title.Trim()}|{l.CertificateLevelId ?? 0}|{l.LanguageSkillId ?? 0}"),
                StringComparer.OrdinalIgnoreCase);

            var existingExercises = await db.PracticeExercises
                .AsNoTracking()
                .Where(e => !e.IsDeleted && (e.Scope == PracticeExerciseScopes.GroupQuiz || e.Scope == PracticeExerciseScopes.StageAssessment))
                .Select(e => new { e.Scope, e.TopicId, e.CertificateLevelId, e.Title })
                .ToListAsync(ct);
            var existingGroupQuizTopicIds = existingExercises
                .Where(e => e.Scope == PracticeExerciseScopes.GroupQuiz && e.TopicId.HasValue)
                .Select(e => e.TopicId!.Value)
                .ToHashSet();
            var existingStageAssessmentLevelIds = existingExercises
                .Where(e => e.Scope == PracticeExerciseScopes.StageAssessment && e.CertificateLevelId.HasValue)
                .Select(e => e.CertificateLevelId!.Value)
                .ToHashSet();

            var kanjiByChar = (await db.Kanjis
                .AsNoTracking()
                .Where(k => !k.IsDeleted && k.Status == ContentStatus.Published)
                .Select(k => new { k.Id, k.Character })
                .ToListAsync(ct))
                .GroupBy(k => k.Character.Trim(), StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);

            var topicsAdded = 0;
            var lessonsAdded = 0;
            var exercisesAdded = 0;

            await using var tx = await db.Database.BeginTransactionAsync(ct);

            foreach (var curriculum in BuildCurricula())
            {
                if (!levelByCode.TryGetValue(curriculum.LevelCode, out var level))
                    continue;

                var touchedTopics = new Dictionary<int, (Topic Topic, LanguageSkill Skill, List<QuizItem> Quizzes)>();

                foreach (var spec in curriculum.Lessons)
                {
                    if (!skillByCode.TryGetValue(spec.SkillCode, out var skill))
                        continue;

                    if (!topicByTitle.TryGetValue(spec.TopicTitle, out var topic))
                    {
                        topic = new Topic
                        {
                            Title = spec.TopicTitle,
                            Description = spec.TopicDescription,
                            CreatedDate = now,
                        };
                        db.Topics.Add(topic);
                        await db.SaveChangesAsync(ct);
                        topicByTitle[spec.TopicTitle] = topic;
                        topicsAdded++;
                    }

                    if (!touchedTopics.ContainsKey(topic.Id))
                    {
                        touchedTopics[topic.Id] = (topic, skill, []);
                    }
                    touchedTopics[topic.Id].Quizzes.AddRange(spec.QuickChecks);

                    var lessonKey = $"{spec.Title.Trim()}|{level.Id}|{skill.Id}";
                    if (existingLessonKeys.Contains(lessonKey))
                        continue;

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
                        SourceProvenance = ProvenanceTag,
                        CreatedDate = now,
                    };
                    db.Lessons.Add(lesson);
                    await db.SaveChangesAsync(ct);
                    existingLessonKeys.Add(lessonKey);
                    lessonsAdded++;

                    // Link existing Kanjis when available (great for Kanken Kanji & Writing lessons)
                    var linkedKanjiIds = new HashSet<int>();
                    foreach (var ch in spec.KanjiChars)
                    {
                        if (kanjiByChar.TryGetValue(ch, out var kanjiId) && linkedKanjiIds.Add(kanjiId))
                        {
                            db.LessonKanjis.Add(new LessonKanji
                            {
                                LessonId = lesson.Id,
                                KanjiId = kanjiId,
                            });
                        }
                    }

                    foreach (var v in spec.Vocabularies)
                    {
                        var vocab = new Vocabulary
                        {
                            Word = v.Word,
                            Reading = v.Reading,
                            Meaning = v.Meaning,
                            ExampleSentence = v.Example,
                            ExampleSentenceMeaning = v.ExampleVi,
                            Status = ContentStatus.Published,
                            Version = 1,
                            CreatedDate = now,
                        };
                        db.Vocabularies.Add(vocab);
                        await db.SaveChangesAsync(ct);

                        db.LessonVocabularies.Add(new LessonVocabulary
                        {
                            LessonId = lesson.Id,
                            VocabularyId = vocab.Id,
                        });
                        db.ContentLevelMappings.Add(new ContentLevelMapping
                        {
                            CertificateLevelId = level.Id,
                            VocabularyId = vocab.Id,
                            CreatedDate = now,
                        });
                    }

                    foreach (var g in spec.Grammars)
                    {
                        var grammar = new GrammarPattern
                        {
                            Title = g.Title,
                            Structure = g.Structure,
                            UsageNotes = g.UsageNotes,
                            ExampleSentence = g.Example,
                            ExampleSentenceMeaning = g.ExampleVi,
                            Status = ContentStatus.Published,
                            Version = 1,
                            CreatedDate = now,
                        };
                        db.GrammarPatterns.Add(grammar);
                        await db.SaveChangesAsync(ct);

                        db.LessonGrammars.Add(new LessonGrammar
                        {
                            LessonId = lesson.Id,
                            GrammarPatternId = grammar.Id,
                        });
                        db.ContentLevelMappings.Add(new ContentLevelMapping
                        {
                            CertificateLevelId = level.Id,
                            GrammarPatternId = grammar.Id,
                            CreatedDate = now,
                        });
                    }

                    if (spec.QuickChecks.Length > 0)
                    {
                        await AddPracticeExerciseAsync(
                            title: $"Kiểm tra nhanh · {spec.Title}",
                            description: "Củng cố kiến thức trọng tâm ngay sau khi hoàn thành bài học.",
                            scope: PracticeExerciseScopes.LessonQuickCheck,
                            lessonId: lesson.Id,
                            topicId: topic.Id,
                            certificateLevelId: level.Id,
                            languageSkillId: skill.Id,
                            sortOrder: spec.SortOrder,
                            passingScore: 60,
                            questions: spec.QuickChecks,
                            now: now,
                            ct: ct);
                        exercisesAdded++;
                    }

                    await db.SaveChangesAsync(ct);
                }

                // Seed one GroupQuiz checkpoint per topic (chặng) if missing
                var groupSort = 1;
                foreach (var (topicId, info) in touchedTopics)
                {
                    if (existingGroupQuizTopicIds.Contains(topicId) || info.Quizzes.Count == 0)
                        continue;

                    var picked = info.Quizzes.Take(3).ToArray();
                    await AddPracticeExerciseAsync(
                        title: $"Quiz củng cố chặng · {info.Topic.Title}",
                        description: $"Tổng hợp câu hỏi kiểm tra sau khi hoàn thành chặng {info.Topic.Title}.",
                        scope: PracticeExerciseScopes.GroupQuiz,
                        lessonId: null,
                        topicId: topicId,
                        certificateLevelId: level.Id,
                        languageSkillId: info.Skill.Id,
                        sortOrder: groupSort++,
                        passingScore: 65,
                        questions: picked,
                        now: now,
                        ct: ct);
                    existingGroupQuizTopicIds.Add(topicId);
                    exercisesAdded++;
                }

                // Seed one StageAssessment checkpoint per level if missing
                if (!existingStageAssessmentLevelIds.Contains(level.Id) && curriculum.StageAssessmentQuestions.Length > 0)
                {
                    var primarySkill = skillByCode[curriculum.PrimarySkillCode];
                    await AddPracticeExerciseAsync(
                        title: $"Đánh giá tổng kết cấp độ {curriculum.DisplayName}",
                        description: $"Bài kiểm tra tổng hợp kiến thức trọng tâm của toàn bộ lộ trình {curriculum.DisplayName}.",
                        scope: PracticeExerciseScopes.StageAssessment,
                        lessonId: null,
                        topicId: null,
                        certificateLevelId: level.Id,
                        languageSkillId: primarySkill.Id,
                        sortOrder: 99,
                        passingScore: 70,
                        questions: curriculum.StageAssessmentQuestions,
                        now: now,
                        ct: ct);
                    existingStageAssessmentLevelIds.Add(level.Id);
                    exercisesAdded++;
                }
            }

            await tx.CommitAsync(ct);

            if (lessonsAdded > 0 || exercisesAdded > 0)
            {
                logger.LogInformation(
                    "KankenJsstCurriculumSeeder completed: {Topics} topics, {Lessons} lessons, {Exercises} practice checkpoints added.",
                    topicsAdded, lessonsAdded, exercisesAdded);
            }

            return new SeedResult(true, topicsAdded, lessonsAdded, exercisesAdded);
        });
    }

    private async Task AddPracticeExerciseAsync(
        string title,
        string description,
        string scope,
        int? lessonId,
        int? topicId,
        int certificateLevelId,
        int languageSkillId,
        int sortOrder,
        double passingScore,
        QuizItem[] questions,
        DateTime now,
        CancellationToken ct)
    {
        var exercise = new PracticeExercise
        {
            Title = title,
            Description = description,
            Scope = scope,
            LessonId = lessonId,
            TopicId = topicId,
            CertificateLevelId = certificateLevelId,
            LanguageSkillId = languageSkillId,
            SortOrder = sortOrder,
            PassingScorePercent = passingScore,
            CreatedDate = now,
        };
        db.PracticeExercises.Add(exercise);
        await db.SaveChangesAsync(ct);

        for (var qi = 0; qi < questions.Length; qi++)
        {
            var q = questions[qi];
            var question = new PracticeQuestion
            {
                PracticeExerciseId = exercise.Id,
                QuestionText = q.Question,
                Explanation = q.Explanation,
                SortOrder = qi + 1,
                Points = 1.0,
                CreatedDate = now,
            };
            db.PracticeQuestions.Add(question);
            await db.SaveChangesAsync(ct);

            for (var oi = 0; oi < q.Options.Length; oi++)
            {
                db.PracticeQuestionOptions.Add(new PracticeQuestionOption
                {
                    PracticeQuestionId = question.Id,
                    OptionText = q.Options[oi],
                    IsCorrect = oi == q.CorrectIndex,
                    SortOrder = oi + 1,
                    CreatedDate = now,
                });
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task<bool> IsSchemaReadyAsync(CancellationToken ct)
    {
        try
        {
            _ = await db.Lessons.AsNoTracking().Select(l => l.Id).FirstOrDefaultAsync(ct);
            _ = await db.CertificateLevels.AsNoTracking().Select(l => l.Id).FirstOrDefaultAsync(ct);
            _ = await db.PracticeExercises.AsNoTracking().Select(e => e.Id).FirstOrDefaultAsync(ct);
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
        if (existing is not null) return existing;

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

    // =========================================================================
    // STRUCTURED CURRICULA: 6 KANKEN LEVELS + 4 JSST LEVELS (6 LESSONS / LEVEL = 60 LESSONS)
    // =========================================================================
    private static List<LevelCurriculumSpec> BuildCurricula()
    {
        var list = new List<LevelCurriculumSpec>
        {
            BuildKankenCurriculum("10-KYU", "Kanken 10-kyu (10級)",
                "Hán tự nền tảng thiên nhiên & con số (80 chữ lớp 1)",
                ["山", "川", "水", "火", "日", "月", "人", "木", "土", "雨"],
                ("山", "やま", "Núi", "高い山に登ります。", "Tôi leo lên ngọn núi cao."),
                ("学校", "がっこう", "Trường học", "毎日学校へ行きます。", "Mỗi ngày tôi đến trường."),
                ("左手", "ひだりて", "Tay trái", "左手でかばんを持ちます。", "Tôi cầm cặp bằng tay trái."),
                ("白い花", "しろいはな", "Hoa màu trắng", "庭に白い花が咲きました。", "Hoa màu trắng đã nở trong vườn.")),

            BuildKankenCurriculum("9-KYU", "Kanken 9-kyu (9級)",
                "Hán tự đời sống & mùa vụ (160 chữ lớp 2)",
                ["春", "夏", "秋", "冬", "海", "読", "書", "話", "家", "新"],
                ("春休み", "はるやすみ", "Kỳ nghỉ xuân", "春休みに旅行へ行きます。", "Tôi sẽ đi du lịch vào kỳ nghỉ xuân."),
                ("図書館", "としょかん", "Thư viện", "図書館で本を読みます。", "Tôi đọc sách ở thư viện."),
                ("毎日", "まいにち", "Mỗi ngày", "毎日漢字を練習します。", "Mỗi ngày tôi đều luyện chữ Hán."),
                ("新しい家", "あたらしいいえ", "Ngôi nhà mới", "駅近くに新しい家を建てました。", "Đã xây ngôi nhà mới gần ga.")),

            BuildKankenCurriculum("8-KYU", "Kanken 8-kyu (8級)",
                "Hán tự học tập, di chuyển & xã hội cơ bản (200 chữ lớp 3)",
                ["決", "習", "急", "楽", "研", "究", "発", "産", "業", "行"],
                ("出発", "しゅっぱつ", "Xuất phát", "午前八時に出発します。", "Xuất phát lúc 8 giờ sáng."),
                ("研究", "けんきゅう", "Nghiên cứu", "大学で日本語を研究しています。", "Tôi đang nghiên cứu tiếng Nhật ở đại học."),
                ("急行", "きゅうこう", "Tàu tốc hành", "急行電車に乗りました。", "Tôi đã lên chuyến tàu tốc hành."),
                ("決める", "きめる", "Quyết định", "明日の予定を決めます。", "Tôi quyết định lịch trình ngày mai.")),

            BuildKankenCurriculum("7-KYU", "Kanken 7-kyu (7級)",
                "Hán tự học thuật & hành động xã hội (202 chữ lớp 4)",
                ["努", "力", "参", "加", "自", "然", "守", "希", "望", "失"],
                ("努力", "どりょく", "Nỗ lực", "目標に向かって努力します。", "Nỗ lực hướng tới mục tiêu."),
                ("参加", "さんか", "Tham gia", "会議に参加します。", "Tôi tham gia cuộc họp."),
                ("自然", "しぜん", "Tự nhiên, thiên nhiên", "豊かな自然を守ります。", "Bảo vệ thiên nhiên trù phú."),
                ("希望", "きぼう", "Hy vọng, nguyện vọng", "将来の希望を話しました。", "Tôi đã chia sẻ nguyện vọng tương lai.")),

            BuildKankenCurriculum("6-KYU", "Kanken 6-kyu (6級)",
                "Hán tự công việc, môi trường & kinh tế (193 chữ lớp 5)",
                ["環", "境", "責", "任", "提", "案", "結", "果", "協", "評"],
                ("環境", "かんきょう", "Môi trường", "地球の環境を大切にします。", "Trân trọng môi trường trái đất."),
                ("責任", "せきにん", "Trách nhiệm", "最後まで責任を持ちます。", "Giữ trách nhiệm đến cùng."),
                ("提案", "ていあん", "Đề xuất, phương án", "新しい企画を提案します。", "Tôi đề xuất kế hoạch mới."),
                ("結果", "けっか", "Kết quả", "調査の結果を報告します。", "Báo cáo kết quả khảo sát.")),

            BuildKankenCurriculum("5-KYU", "Kanken 5-kyu (5級)",
                "Hán tự nghị luận, cải tiến & văn bản chính thức (191 chữ lớp 6)",
                ["改", "善", "役", "割", "結", "論", "経", "済", "議", "創"],
                ("改善", "かいぜん", "Cải thiện, cải tiến", "業務の流れを改善します。", "Cải tiến quy trình làm việc."),
                ("役割", "やくわり", "Vai trò, nhiệm vụ", "チーム内の役割を決めます。", "Phân chia vai trò trong nhóm."),
                ("結論", "けつろん", "Kết luận", "議論の結論をまとめます。", "Tổng kết kết luận của buổi thảo luận."),
                ("創造", "そうぞう", "Sáng tạo", "新しい価値を創造します。", "Sáng tạo ra giá trị mới.")),

            BuildJsstCurriculum("LV1-3", "JSST LV1-3 (Sơ cấp)",
                "Giao tiếp sinh tồn & đời sống hằng ngày",
                ("はじめまして", "はじめまして", "Rất hân hạnh được gặp", "はじめまして。ミンです。よろしくお願いします。", "Xin chào lần đầu gặp, tôi là Minh. Rất mong được giúp đỡ."),
                ("注文", "ちゅうもん", "Gọi món, đặt hàng", "ホットコーヒーを一つお願いします。", "Cho tôi một ly cà phê nóng ạ."),
                ("道案内", "みちあんない", "Hỏi & chỉ đường", "すみません、駅はどこですか。", "Xin lỗi, nhà ga ở đâu ạ?"),
                ("休みの日", "やすみのひ", "Ngày nghỉ cuối tuần", "休みの日は映画を見たり、音楽を聞いたりします。", "Ngày nghỉ tôi xem phim và nghe nhạc."),
                "N は N です / N を お願いします",
                "Mẫu câu nền tảng chào hỏi, giới thiệu bản thân và yêu cầu lịch sự trong sinh hoạt hằng ngày."),

            BuildJsstCurriculum("LV4-6", "JSST LV4-6 (Sơ trung cấp)",
                "Hội thoại mô tả trải nghiệm & xử lý tình huống quen thuộc",
                ("予定変更", "よていへんこう", "Thay đổi lịch hẹn", "会議の時間を木曜日に変更してもいいですか。", "Tôi đổi giờ họp sang thứ Năm được không?"),
                ("感想", "かんそう", "Cảm nhận, ấn tượng", "京都の紅葉がとてもきれいで感動しました。", "Lá đỏ ở Kyoto rất đẹp khiến tôi xúc động."),
                ("理由説明", "りゆうせつめい", "Giải thích lý do lịch sự", "電車が遅れているので、十分ほど遅刻しそうです。", "Vì tàu bị trễ nên tôi có thể đến muộn khoảng 10 phút."),
                ("おすすめ", "おすすめ", "Gợi ý, đề xuất", "ベトナムのフォーはとても美味しいのでおすすめです。", "Phở Việt Nam rất ngon nên tôi gợi ý bạn nên thử."),
                "～んですが、～てもいいですか / ～ので、～と思います",
                "Mẫu câu mở lời mềm mỏng, trình bày nguyên nhân và diễn đạt trải nghiệm mạch lạc 2–3 câu."),

            BuildJsstCurriculum("LV7-8", "JSST LV7-8 (Trung cấp)",
                "Giao tiếp công sở, báo cáo 報連相 & thảo luận quan điểm",
                ("進捗報告", "しんちょくほうこく", "Báo cáo tiến độ công việc", "本日の夕方までに進捗をご報告いたします。", "Tôi xin báo cáo tiến độ trước chiều tối nay ạ."),
                ("テレワーク", "てれわーく", "Làm việc từ xa", "テレワークと出社を組み合わせるのが効率的だと思います。", "Tôi thấy kết hợp làm việc từ xa và lên văn phòng là hiệu quả."),
                ("お詫び", "おわび", "Lời xin lỗi trang trọng", "ご迷惑をおかけし、大変申し訳ございません。", "Tôi thành thật xin lỗi vì đã gây phiền hà ạ."),
                ("改善提案", "かいぜんていあん", "Đề xuất cải thiện", "検索速度を改善していただけると助かります。", "Nếu cải thiện được tốc độ tìm kiếm thì rất hữu ích ạ."),
                "～と考えております / ～させていただきます",
                "Kính ngữ thực chiến trong công việc: báo cáo tiến độ, xin lỗi khách hàng và đề xuất giải pháp."),

            BuildJsstCurriculum("LV9-10", "JSST LV9-10 (Cao cấp)",
                "Thuyết trình chiến lược, đàm phán & tranh luận chuyên sâu",
                ("持続的成長", "じぞくてきせいちょう", "Tăng trưởng bền vững", "デジタル化と人材育成の両立が不可欠です。", "Việc kết hợp chuyển đổi số và đào tạo nhân sự là không thể thiếu."),
                ("納期調整", "のうきちょうせい", "Đàm phán thời hạn giao hàng", "水曜日までに仕様を確定いただければ対応可能です。", "Nếu chốt đặc tả trước thứ Tư, chúng tôi có thể đáp ứng."),
                ("異文化理解", "いぶんかりかい", "Thấu hiểu đa văn hóa", "文化の違いを前提に丁寧なすり合わせが重要です。", "Việc trao đổi kỹ lưỡng trên nền tôn trọng khác biệt văn hóa là rất quan trọng."),
                ("段階的導入", "だんかいてきどうにゅう", "Triển khai theo giai đoạn", "品質を保つため段階的な導入プランをご提案いたします。", "Để giữ chất lượng, tôi xin đề xuất phương án triển khai theo giai đoạn."),
                "～である一方で、～と捉えております / ～いたしかねます",
                "Diễn đạt lập luận sắc bén, từ chối mềm mỏng bằng kính ngữ cao cấp và chốt đàm phán thuyết phục."),
        };

        return list;
    }

    private static LevelCurriculumSpec BuildKankenCurriculum(
        string levelCode,
        string displayName,
        string themeDesc,
        string[] kanjiChars,
        (string Word, string Reading, string Meaning, string Ex, string ExVi) v1,
        (string Word, string Reading, string Meaning, string Ex, string ExVi) v2,
        (string Word, string Reading, string Meaning, string Ex, string ExVi) v3,
        (string Word, string Reading, string Meaning, string Ex, string ExVi) v4)
    {
        var s1Title = $"Chặng 1 · Đọc & Nhận diện Hán tự ({displayName})";
        var s2Title = $"Chặng 2 · Quy tắc nét & Luyện viết tay ({displayName})";
        var s3Title = $"Chặng 3 · Ứng dụng từ ghép & Tổng ôn ({displayName})";

        var lessons = new[]
        {
            new LessonSpec(
                levelCode, "KANJI", $"KANKEN_{levelCode}_S1", s1Title, themeDesc,
                $"Nhận diện mặt chữ & âm On/Kun cốt lõi ({displayName})",
                $"Làm quen nhóm chữ Hán trọng tâm của {displayName}: phân biệt âm đọc Kun/On và nghĩa Hán Việt.",
                $"Đọc chính xác và hiểu nghĩa các chữ Hán nền tảng trong {displayName}.",
                20, 1, kanjiChars.Take(5).ToArray(),
                [new(v1.Word, v1.Reading, v1.Meaning, v1.Ex, v1.ExVi), new(v2.Word, v2.Reading, v2.Meaning, v2.Ex, v2.ExVi)],
                [new($"Quy tắc đọc âm On và Kun ({displayName})", "Đứng một mình thường đọc Kun; ghép 2 chữ Hán thường đọc On", "Ghi nhớ cặp từ ghép giúp nhớ âm On nhanh hơn gấp đôi.", v2.Ex, v2.ExVi)],
                [
                    new($"Cách đọc đúng của 「{v1.Word}」 là gì?", [v1.Reading, v2.Reading, v3.Reading, v4.Reading], 0, $"{v1.Word} đọc là {v1.Reading} ({v1.Meaning})."),
                    new($"Nghĩa tiếng Việt của từ 「{v2.Word}」 là gì?", [v2.Meaning, v1.Meaning, v3.Meaning, v4.Meaning], 0, $"{v2.Word} ({v2.Reading}) nghĩa là {v2.Meaning}."),
                    new($"Chọn câu dùng đúng từ 「{v1.Word}」:", [v1.Ex, v2.Ex, v3.Ex, v4.Ex], 0, $"Câu đúng: {v1.Ex} ({v1.ExVi})."),
                ]),
            new LessonSpec(
                levelCode, "KANJI", $"KANKEN_{levelCode}_S1", s1Title, themeDesc,
                $"Mở rộng từ ghép Kanji & ngữ cảnh đọc hiểu ({displayName})",
                $"Thực hành đọc từ ghép 2–3 chữ Hán xuất hiện thường xuyên trong đề thi {displayName}.",
                $"Nhận diện nhanh từ ghép và đoán nghĩa dựa vào bộ thủ trong {displayName}.",
                20, 2, kanjiChars.Skip(5).Take(5).ToArray(),
                [new(v3.Word, v3.Reading, v3.Meaning, v3.Ex, v3.ExVi), new(v4.Word, v4.Reading, v4.Meaning, v4.Ex, v4.ExVi)],
                [new($"Phân tích bộ thủ đoán nghĩa ({displayName})", "Bộ thủ (部首) + phần biểu âm", "Xác định bộ thủ giúp phân biệt nhanh các chữ gần giống nhau.", v3.Ex, v3.ExVi)],
                [
                    new($"Cách đọc chính xác của 「{v3.Word}」 là gì?", [v3.Reading, v1.Reading, v2.Reading, v4.Reading], 0, $"{v3.Word} đọc là {v3.Reading} ({v3.Meaning})."),
                    new($"Từ 「{v4.Word}」 có nghĩa là gì?", [v4.Meaning, v1.Meaning, v2.Meaning, v3.Meaning], 0, $"{v4.Word} ({v4.Reading}) có nghĩa là {v4.Meaning}."),
                    new($"Đâu là cách đọc đúng của 「{v4.Word}」?", [v4.Reading, v3.Reading, v2.Reading, v1.Reading], 0, $"{v4.Word} đọc là {v4.Reading}."),
                ]),
            new LessonSpec(
                levelCode, "WRITING", $"KANKEN_{levelCode}_S2", s2Title, $"Rèn kỹ năng viết đúng thứ tự nét, cân đối hình chữ cho {displayName}.",
                $"Quy tắc thứ tự nét & cân đối khung chữ ({displayName})",
                $"Nắm vững nguyên tắc bút thuận (từ trên xuống dưới, từ trái sang phải) và luyện viết các chữ chuẩn {displayName}.",
                $"Viết chính xác thứ tự nét, không thiếu/thừa móc và giữ tỉ lệ hài hòa trong ô vuông.",
                25, 3, kanjiChars.Take(5).ToArray(),
                [new(v1.Word, v1.Reading, v1.Meaning, v1.Ex, v1.ExVi), new(v3.Word, v3.Reading, v3.Meaning, v3.Ex, v3.ExVi)],
                [new("3 nguyên tắc vàng thứ tự nét (書き順)", "Trên → Dưới · Trái → Phải · Nét ngang trước nét sổ", "Viết đúng bút thuận giúp chữ cân đối và bộ nhận dạng vẽ tay nhận chính xác nhất.", v1.Ex, v1.ExVi)],
                [
                    new("Nguyên tắc cơ bản khi viết thứ tự nét chữ Hán là gì?", ["Từ trên xuống dưới, từ trái sang phải", "Từ dưới lên trên, từ phải sang trái", "Viết nét đóng khung trước rồi mới điền bên trong", "Không cần theo thứ tự cố định"], 0, "Quy tắc chuẩn của Kanken luôn ưu tiên từ trên xuống dưới, từ trái sang phải và đóng đáy sau cùng."),
                    new($"Khi cần viết từ có nghĩa 「{v1.Meaning}」 ({v1.Reading}), chọn chữ đúng:", [v1.Word, v2.Word, v3.Word, v4.Word], 0, $"Đáp án đúng là {v1.Word} ({v1.Reading})."),
                    new($"Khi cần viết từ có nghĩa 「{v3.Meaning}」 ({v3.Reading}), chọn chữ đúng:", [v3.Word, v1.Word, v2.Word, v4.Word], 0, $"Đáp án đúng là {v3.Word} ({v3.Reading})."),
                ]),
            new LessonSpec(
                levelCode, "WRITING", $"KANKEN_{levelCode}_S2", s2Title, $"Rèn kỹ năng viết đúng thứ tự nét, cân đối hình chữ cho {displayName}.",
                $"Luyện viết tay Kanji điền vào ngữ cảnh câu ({displayName})",
                $"Chuyển đổi từ Hiragana sang chữ Hán chính xác trong câu thực tế — dạng bài chiếm tỷ trọng cao nhất trong kỳ thi Kanken.",
                $"Tự nhớ và viết được chữ Hán đúng khi chỉ nhìn cách đọc Hiragana và nghĩa câu.",
                25, 4, kanjiChars.Skip(5).Take(5).ToArray(),
                [new(v2.Word, v2.Reading, v2.Meaning, v2.Ex, v2.ExVi), new(v4.Word, v4.Reading, v4.Meaning, v4.Ex, v4.ExVi)],
                [new("Kỹ thuật luyện viết không nhìn mẫu (書き取り)", "Đọc câu ngữ cảnh → xác định nghĩa → viết nhẩm từng bộ thủ → viết hoàn chỉnh", "Kết hợp luyện viết theo cặp từ ghép giúp nhớ lâu cả mặt chữ lẫn ngữ cảnh.", v4.Ex, v4.ExVi)],
                [
                    new($"Chọn chữ Hán đúng cho cách đọc 「{v2.Reading}」 ({v2.Meaning}):", [v2.Word, v1.Word, v3.Word, v4.Word], 0, $"{v2.Reading} ứng với chữ {v2.Word}."),
                    new($"Chọn chữ Hán đúng cho cách đọc 「{v4.Reading}」 ({v4.Meaning}):", [v4.Word, v1.Word, v2.Word, v3.Word], 0, $"{v4.Reading} ứng với chữ {v4.Word}."),
                    new($"Trong câu 「{v2.Ex}」, từ 「{v2.Word}」 có nghĩa là gì?", [v2.Meaning, v4.Meaning, v1.Meaning, v3.Meaning], 0, $"{v2.Word} nghĩa là {v2.Meaning}."),
                ]),
            new LessonSpec(
                levelCode, "KANJI", $"KANKEN_{levelCode}_S3", s3Title, $"Tổng hợp tránh bẫy chữ gần giống và luyện đề chuẩn {displayName}.",
                $"Phân biệt chữ Hán đồng âm & tránh lỗi dễ nhầm ({displayName})",
                $"Hệ thống các cặp chữ dễ viết sai nét hoặc nhầm nghĩa trong đề thi thật {displayName}.",
                $"Nhận biết sự khác nhau giữa các chữ cùng âm đọc để không mất điểm đáng tiếc.",
                20, 5, kanjiChars,
                [new(v1.Word, v1.Reading, v1.Meaning, v1.Ex, v1.ExVi), new(v4.Word, v4.Reading, v4.Meaning, v4.Ex, v4.ExVi)],
                [new("Cách tránh nhầm chữ đồng âm (同音異字)", "Luôn kiểm tra nghĩa Hán Việt và từ đi kèm trong câu trước khi chọn chữ", "Một âm đọc có thể ứng với nhiều chữ Hán khác nghĩa, ngữ cảnh là chìa khóa.", v3.Ex, v3.ExVi)],
                [
                    new($"Từ nào diễn tả đúng ý 「{v3.Meaning}」?", [v3.Word, v2.Word, v1.Word, v4.Word], 0, $"{v3.Word} ({v3.Reading}) mang nghĩa {v3.Meaning}."),
                    new($"Từ nào diễn tả đúng ý 「{v4.Meaning}」?", [v4.Word, v1.Word, v2.Word, v3.Word], 0, $"{v4.Word} ({v4.Reading}) mang nghĩa {v4.Meaning}."),
                    new($"Cách đọc nào khớp với 「{v2.Word}」?", [v2.Reading, v1.Reading, v3.Reading, v4.Reading], 0, $"{v2.Word} đọc là {v2.Reading}."),
                ]),
            new LessonSpec(
                levelCode, "WRITING", $"KANKEN_{levelCode}_S3", s3Title, $"Tổng hợp tránh bẫy chữ gần giống và luyện đề chuẩn {displayName}.",
                $"Tổng ôn đọc – viết & chiến lược làm bài {displayName}",
                $"Rà soát toàn bộ chữ Hán trọng điểm và luyện nhịp phân bổ thời gian cho bài thi {displayName}.",
                $"Hoàn thiện phản xạ đọc – viết chính xác đạt ngưỡng 70%–80% của kỳ thi {displayName}.",
                25, 6, kanjiChars,
                [new(v2.Word, v2.Reading, v2.Meaning, v2.Ex, v2.ExVi), new(v3.Word, v3.Reading, v3.Meaning, v3.Ex, v3.ExVi)],
                [new("Chiến lược đạt điểm cao Kanken", "Làm nhanh phần Đọc (読み) trong 1/3 thời gian, dành 2/3 thời gian rà nét phần Viết (書き取り)", "Kiểm tra lại các nét móc, nét chấm (点) và nét phẩy trước khi nộp bài.", v2.Ex, v2.ExVi)],
                [
                    new($"Câu nào sử dụng đúng 「{v3.Word}」?", [v3.Ex, v1.Ex, v2.Ex, v4.Ex], 0, $"Đáp án đúng: {v3.Ex} ({v3.ExVi})."),
                    new($"Câu nào sử dụng đúng 「{v4.Word}」?", [v4.Ex, v1.Ex, v2.Ex, v3.Ex], 0, $"Đáp án đúng: {v4.Ex} ({v4.ExVi})."),
                    new("Trong kỳ thi Kanken, nên ưu tiên kiểm tra lại yếu tố nào ở phần Viết?", ["Số nét, nét chấm/phẩy và đúng chữ theo ngữ cảnh", "Viết thật to chiếm hết giấy", "Chỉ viết bằng Hiragana", "Bỏ qua phần đọc hiểu câu"], 0, "Kanken chấm rất chặt chi tiết nét (とめ・はね・はらい) và tính đúng ngữ cảnh."),
                ]),
        };

        var stageAssessment = new[]
        {
            new QuizItem($"[Tổng kết {displayName}] Cách đọc đúng của 「{v1.Word}」 là gì?", [v1.Reading, v2.Reading, v3.Reading, v4.Reading], 0, $"{v1.Word} đọc là {v1.Reading}."),
            new QuizItem($"[Tổng kết {displayName}] Chọn chữ Hán ứng với 「{v2.Reading}」 ({v2.Meaning}):", [v2.Word, v1.Word, v3.Word, v4.Word], 0, $"{v2.Reading} là {v2.Word}."),
            new QuizItem($"[Tổng kết {displayName}] Ý nghĩa của từ 「{v3.Word}」 là gì?", [v3.Meaning, v1.Meaning, v2.Meaning, v4.Meaning], 0, $"{v3.Word} có nghĩa là {v3.Meaning}."),
            new QuizItem($"[Tổng kết {displayName}] Chọn chữ Hán đúng trong câu: 「{v4.ExVi}」", [v4.Word, v1.Word, v2.Word, v3.Word], 0, $"Chữ trọng tâm của câu là {v4.Word} ({v4.Reading})."),
        };

        return new LevelCurriculumSpec(
            "Kanken", levelCode, displayName, "KANJI", "WRITING",
            s1Title, themeDesc, s2Title, themeDesc, s3Title, themeDesc,
            lessons, stageAssessment);
    }

    private static LevelCurriculumSpec BuildJsstCurriculum(
        string levelCode,
        string displayName,
        string themeDesc,
        (string Word, string Reading, string Meaning, string Ex, string ExVi) v1,
        (string Word, string Reading, string Meaning, string Ex, string ExVi) v2,
        (string Word, string Reading, string Meaning, string Ex, string ExVi) v3,
        (string Word, string Reading, string Meaning, string Ex, string ExVi) v4,
        string grammarPattern,
        string grammarNote)
    {
        var s1Title = $"Chặng 1 · Nghe hiểu cốt lõi & Phản xạ nhanh ({displayName})";
        var s2Title = $"Chặng 2 · Hội thoại thực chiến theo tình huống ({displayName})";
        var s3Title = $"Chặng 3 · Mở rộng câu trả lời & Mô phỏng {displayName}";

        var lessons = new[]
        {
            new LessonSpec(
                levelCode, "LISTENING", $"JSST_{levelCode}_S1", s1Title, themeDesc,
                $"Nghe nắm từ khóa & ý chính hội thoại ({displayName})",
                $"Rèn phản xạ nghe câu hỏi tự nhiên và nắm nhanh mục đích người nói trong bối cảnh {displayName}.",
                $"Nghe hiểu chính xác yêu cầu câu hỏi mà không bị lúng túng trước tốc độ hội thoại.",
                20, 1, [],
                [new(v1.Word, v1.Reading, v1.Meaning, v1.Ex, v1.ExVi), new(v2.Word, v2.Reading, v2.Meaning, v2.Ex, v2.ExVi)],
                [new($"Cấu trúc trọng tâm {displayName}", grammarPattern, grammarNote, v1.Ex, v1.ExVi)],
                [
                    new($"Trong tình huống {displayName}, cụm 「{v1.Word}」 ({v1.Reading}) có nghĩa là gì?", [v1.Meaning, v2.Meaning, v3.Meaning, v4.Meaning], 0, $"{v1.Word} ({v1.Reading}) nghĩa là {v1.Meaning}."),
                    new($"Câu 「{v1.Ex}」 dùng trong bối cảnh nào?", [v1.ExVi, v2.ExVi, v3.ExVi, v4.ExVi], 0, $"Ý nghĩa đúng: {v1.ExVi}."),
                    new($"Từ khóa 「{v2.Word}」 mang nghĩa nào?", [v2.Meaning, v1.Meaning, v3.Meaning, v4.Meaning], 0, $"{v2.Word} nghĩa là {v2.Meaning}."),
                ]),
            new LessonSpec(
                levelCode, "SPEAKING", $"JSST_{levelCode}_S1", s1Title, themeDesc,
                $"Phản xạ trả lời tự nhiên trong 15 giây ({displayName})",
                $"Luyện mở đầu câu nói mạch lạc, chọn đúng mức độ lịch sự và tránh khoảng lặng dài khi trả lời JSST.",
                $"Phản xạ bật ra câu tiếng Nhật hoàn chỉnh ngay sau khi nghe câu hỏi.",
                20, 2, [],
                [new(v1.Word, v1.Reading, v1.Meaning, v1.Ex, v1.ExVi), new(v3.Word, v3.Reading, v3.Meaning, v3.Ex, v3.ExVi)],
                [new("Công thức phản xạ 3 bước (JSST)", "Xác nhận câu hỏi → Trả lời trực tiếp → Thêm 1 ý bổ sung", "Giữ nhịp nói ổn định, phát âm rõ ràng giúp AI và giám khảo JSST chấm điểm cao.", v2.Ex, v2.ExVi)],
                [
                    new($"Đâu là câu phản hồi phù hợp nhất cho ý 「{v2.ExVi}」?", [v2.Ex, v1.Ex, v3.Ex, v4.Ex], 0, $"Câu chuẩn: {v2.Ex}."),
                    new("Khi gặp câu hỏi bất ngờ trong bài thi nói JSST, cách xử lý tự nhiên nhất là gì?", ["Dùng từ đệm lịch sự (そうですね / えっと) rồi trả lời ngắn gọn theo ý chính", "Im lặng hoàn toàn suốt 45 giây", "Chỉ nói 1 từ đơn không có động từ", "Trả lời bằng tiếng Việt"], 0, "Dùng từ đệm tự nhiên giúp duy trì mạch hội thoại như người bản xứ."),
                    new($"Cụm từ 「{v3.Word}」 đọc như thế nào?", [v3.Reading, v1.Reading, v2.Reading, v4.Reading], 0, $"{v3.Word} đọc là {v3.Reading}."),
                ]),
            new LessonSpec(
                levelCode, "LISTENING", $"JSST_{levelCode}_S2", s2Title, $"Xử lý hội thoại đời sống / công việc theo chuẩn {displayName}.",
                $"Nghe phân tích chi tiết & sắc thái người nói ({displayName})",
                $"Luyện nghe các đoạn trao đổi nhiều lượt, nắm thông tin thay đổi lịch, yêu cầu hoặc góp ý.",
                $"Phân biệt thông tin cốt lõi và chi tiết gây nhiễu trong đoạn hội thoại.",
                20, 3, [],
                [new(v3.Word, v3.Reading, v3.Meaning, v3.Ex, v3.ExVi), new(v4.Word, v4.Reading, v4.Meaning, v4.Ex, v4.ExVi)],
                [new($"Dấu hiệu chuyển ý khi nghe ({displayName})", "ただ / でも / 特に / まず", "Chú ý những từ nối chuyển ý vì đáp án thường nằm ngay phía sau.", v3.Ex, v3.ExVi)],
                [
                    new($"Câu 「{v3.Ex}」 truyền đạt nội dung nào?", [v3.ExVi, v1.ExVi, v2.ExVi, v4.ExVi], 0, $"Nghĩa đúng: {v3.ExVi}."),
                    new($"Từ 「{v4.Word}」 ({v4.Reading}) có ý nghĩa là gì?", [v4.Meaning, v1.Meaning, v2.Meaning, v3.Meaning], 0, $"{v4.Word} nghĩa là {v4.Meaning}."),
                    new("Trong hội thoại tiếng Nhật, thông tin quan trọng nhất thường nằm sau từ nối nào?", ["ただ・特に・まず (Tuy nhiên / Đặc biệt / Trước hết)", "Chỉ nằm ở câu chào đầu tiên", "Không liên quan đến từ nối", "Luôn nằm ở chữ đầu tiên"], 0, "Người Nhật thường đặt trọng tâm hoặc yêu cầu chính sau các từ nối chuyển ý."),
                ]),
            new LessonSpec(
                levelCode, "SPEAKING", $"JSST_{levelCode}_S2", s2Title, $"Xử lý hội thoại đời sống / công việc theo chuẩn {displayName}.",
                $"Thực hành hội thoại tình huống thực tế ({displayName})",
                $"Đóng vai xử lý tình huống điển hình của {displayName}: trình bày lý do, đưa gợi ý hoặc phối hợp công việc.",
                $"Diễn đạt trôi chảy 2–4 câu liên kết có mở đầu, nội dung chính và câu kết lịch sự.",
                25, 4, [],
                [new(v2.Word, v2.Reading, v2.Meaning, v2.Ex, v2.ExVi), new(v4.Word, v4.Reading, v4.Meaning, v4.Ex, v4.ExVi)],
                [new($"Mở rộng câu nói theo ngữ cảnh ({displayName})", grammarPattern, grammarNote, v4.Ex, v4.ExVi)],
                [
                    new($"Câu nào diễn đạt đúng ý 「{v4.ExVi}」?", [v4.Ex, v1.Ex, v2.Ex, v3.Ex], 0, $"Câu phù hợp: {v4.Ex}."),
                    new($"Khi muốn nói về 「{v3.Meaning}」, cụm từ nào phù hợp?", [v3.Word, v1.Word, v2.Word, v4.Word], 0, $"{v3.Word} ({v3.Reading}) dùng cho tình huống này."),
                    new($"Cách đọc của 「{v4.Word}」 là gì?", [v4.Reading, v1.Reading, v2.Reading, v3.Reading], 0, $"{v4.Word} đọc là {v4.Reading}."),
                ]),
            new LessonSpec(
                levelCode, "SPEAKING", $"JSST_{levelCode}_S3", s3Title, $"Hoàn thiện phát âm, ngữ điệu và mô phỏng trọn vẹn bài thi {displayName}.",
                $"Nâng cấp ngữ điệu, trường âm & độ tự nhiên ({displayName})",
                $"Luyện phát âm chuẩn trường âm, âm ngắt (っ), trọng âm câu và dùng câu nối mượt mà.",
                $"Nói tròn vành rõ chữ, kiểm soát tốc độ vừa phải và tự tin khi thu âm.",
                25, 5, [],
                [new(v1.Word, v1.Reading, v1.Meaning, v1.Ex, v1.ExVi), new(v4.Word, v4.Reading, v4.Meaning, v4.Ex, v4.ExVi)],
                [new("3 tiêu chí chấm điểm cao trong JSST", "Đúng trọng tâm (Task) · Trôi chảy & Phát âm · Ngữ pháp & Độ lịch sự phù hợp", "Ưu tiên câu hoàn chỉnh, rõ nghĩa và đúng mức độ lịch sự hơn là nói quá nhanh.", v1.Ex, v1.ExVi)],
                [
                    new("Yếu tố nào giúp câu trả lời JSST được đánh giá cao nhất?", ["Trả lời đúng trọng tâm, đủ ý, phát âm rõ và dùng mức lịch sự phù hợp", "Nói thật nhanh bất kể sai ngữ pháp", "Lặp đi lặp lại một câu duy nhất", "Tránh dùng bất kỳ từ nối nào"], 0, "JSST đánh giá toàn diện khả năng thực hiện nhiệm vụ giao tiếp và độ tự nhiên."),
                    new($"Chọn cách diễn đạt đúng ý 「{v1.ExVi}」:", [v1.Ex, v2.Ex, v3.Ex, v4.Ex], 0, $"Đáp án đúng: {v1.Ex}."),
                    new($"Cụm từ nào tương ứng với 「{v2.Meaning}」?", [v2.Word, v1.Word, v3.Word, v4.Word], 0, $"{v2.Word} ({v2.Reading}) nghĩa là {v2.Meaning}."),
                ]),
            new LessonSpec(
                levelCode, "LISTENING", $"JSST_{levelCode}_S3", s3Title, $"Hoàn thiện phát âm, ngữ điệu và mô phỏng trọn vẹn bài thi {displayName}.",
                $"Mô phỏng phỏng vấn nghe – nói tổng hợp ({displayName})",
                $"Kết hợp nghe câu hỏi liên hoàn và thực hành trả lời đầy đủ cấu trúc như bài thi {displayName} thực tế.",
                $"Sẵn sàng hoàn thành mượt mà trọn bộ 10 câu hỏi nghe – nói của bài thi {displayName}.",
                25, 6, [],
                [new(v2.Word, v2.Reading, v2.Meaning, v2.Ex, v2.ExVi), new(v3.Word, v3.Reading, v3.Meaning, v3.Ex, v3.ExVi)],
                [new($"Tổng kết chiến lược thi {displayName}", "Nghe hết câu hỏi → Chốt từ khóa → Trả lời 2–4 câu rõ ràng → Kết câu trọn vẹn", "Luyện tập ghi âm hằng ngày trong mục Luyện nói JSST để tăng độ trôi chảy.", v3.Ex, v3.ExVi)],
                [
                    new($"Trong tình huống tổng hợp, câu nào đúng với ý 「{v3.ExVi}」?", [v3.Ex, v1.Ex, v2.Ex, v4.Ex], 0, $"Câu đúng: {v3.Ex}."),
                    new($"Trong tình huống tổng hợp, câu nào đúng với ý 「{v4.ExVi}」?", [v4.Ex, v1.Ex, v2.Ex, v3.Ex], 0, $"Câu đúng: {v4.Ex}."),
                    new("Trước khi bắt đầu nói trong bài thi JSST, bạn nên làm gì trong 2–3 giây đầu?", ["Xác định nhanh ý chính và mức lịch sự phù hợp với vai trò tình huống", "Bỏ qua câu hỏi của giám khảo", "Đọc bảng chữ cái Hiragana", "Tắt micro"], 0, "Chốt nhanh vai trò giao tiếp giúp bạn chọn đúng thể lịch sự (です/ます hoặc Kính ngữ)."),
                ]),
        };

        var stageAssessment = new[]
        {
            new QuizItem($"[Tổng kết {displayName}] Chọn ý nghĩa đúng của 「{v1.Word}」:", [v1.Meaning, v2.Meaning, v3.Meaning, v4.Meaning], 0, $"{v1.Word} nghĩa là {v1.Meaning}."),
            new QuizItem($"[Tổng kết {displayName}] Câu nào diễn đạt đúng: 「{v2.ExVi}」?", [v2.Ex, v1.Ex, v3.Ex, v4.Ex], 0, $"Đáp án đúng: {v2.Ex}."),
            new QuizItem($"[Tổng kết {displayName}] Chọn cách đọc đúng của 「{v3.Word}」:", [v3.Reading, v1.Reading, v2.Reading, v4.Reading], 0, $"{v3.Word} đọc là {v3.Reading}."),
            new QuizItem($"[Tổng kết {displayName}] Câu nào phù hợp nhất cho ý 「{v4.ExVi}」?", [v4.Ex, v1.Ex, v2.Ex, v3.Ex], 0, $"Đáp án đúng: {v4.Ex}."),
        };

        return new LevelCurriculumSpec(
            "JSST", levelCode, displayName, "SPEAKING", "LISTENING",
            s1Title, themeDesc, s2Title, themeDesc, s3Title, themeDesc,
            lessons, stageAssessment);
    }
}
