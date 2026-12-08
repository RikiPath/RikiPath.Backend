-- Nguon: Lessons.csv (Id = 1) va PracticeExercise_missing_160.xlsx, sheet "Practice Exercise", dong 2-5.
-- PostgreSQL. Chay toan bo script trong mot lan; neu kiem tra that bai, transaction se rollback.
BEGIN;

DO $import$
DECLARE
    exercise_id integer;
    question_id integer;
    item record;
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM "Lessons"
        WHERE "Id" = 1
          AND "Title" = 'Kanji 01 - Mặt trời, mặt trăng, cây, gốc'
          AND "CertificationLevelId" = 1
          AND "SkillId" = 2
          AND "IsDeleted" = false
    ) THEN
        RAISE EXCEPTION 'LessonId = 1 khong ton tai hoac khong khop Lessons.csv';
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM "LanguageSkills"
        WHERE "Id" = 2 AND "Code" = 'KANJI' AND "IsDeleted" = false
    ) THEN
        RAISE EXCEPTION 'LanguageSkillId = 2 khong phai KANJI';
    END IF;

    IF EXISTS (
        SELECT 1 FROM "PracticeExercises"
        WHERE "LessonId" = 1
          AND "Title" = 'Kanji 01 - Mặt trời, mặt trăng, cây, gốc - Bài luyện'
          AND "IsDeleted" = false
    ) THEN
        RAISE EXCEPTION 'Bai luyen cua LessonId = 1 da ton tai';
    END IF;

    INSERT INTO "PracticeExercises" (
        "Title", "Description", "Scope", "LessonId", "CertificateLevelId",
        "LanguageSkillId", "SortOrder", "PassingScorePercent", "CreatedDate", "IsDeleted"
    ) VALUES (
        'Kanji 01 - Mặt trời, mặt trăng, cây, gốc - Bài luyện',
        'Ôn kanji của bài học và đối chiếu phần giải thích.',
        'LessonQuickCheck', 1, 1, 2, 1, 70, timezone('UTC', now()), false
    ) RETURNING "Id" INTO exercise_id;

    FOR item IN
        SELECT * FROM (VALUES
            (1, 'Âm Hán Việt của 「日」 là gì?',
                '「日」 có âm Hán Việt NHẬT, nghĩa mặt trời; ngày.',
                ARRAY['NHẬT', 'HỘI', 'DANH', 'VŨ'], 1),
            (2, 'Âm Hán Việt của 「月」 là gì?',
                '「月」 có âm Hán Việt NGUYỆT, nghĩa mặt trăng; tháng.',
                ARRAY['TỨ', 'NGUYỆT', 'KIM', 'HẠ'], 2),
            (3, 'Âm Hán Việt của 「木」 là gì?',
                '「木」 có âm Hán Việt MỘC, nghĩa cây; gỗ.',
                ARRAY['VŨ', 'NHẬT', 'MỘC', 'HÀNH'], 3),
            (4, 'Âm Hán Việt của 「本」 là gì?',
                '「本」 có âm Hán Việt BẢN, nghĩa gốc, cội; sách.',
                ARRAY['QUỐC', 'THỰC', 'TỬ', 'BẢN'], 4)
        ) AS source(sort_order, question_text, explanation, options, correct_option)
    LOOP
        INSERT INTO "PracticeQuestions" (
            "QuestionText", "Explanation", "SortOrder", "Points",
            "PracticeExerciseId", "CreatedDate", "IsDeleted"
        ) VALUES (
            item.question_text, item.explanation, item.sort_order, 1,
            exercise_id, timezone('UTC', now()), false
        ) RETURNING "Id" INTO question_id;

        INSERT INTO "PracticeQuestionOptions" (
            "OptionText", "IsCorrect", "SortOrder", "PracticeQuestionId", "CreatedDate", "IsDeleted"
        )
        SELECT answer.option_text, answer.ordinal = item.correct_option,
               answer.ordinal::integer, question_id, timezone('UTC', now()), false
        FROM unnest(item.options) WITH ORDINALITY AS answer(option_text, ordinal);
    END LOOP;
END
$import$;

COMMIT;

SELECT pe."Id", pe."LessonId", pe."Title", pe."PassingScorePercent",
       COUNT(DISTINCT pq."Id") AS "QuestionCount", COUNT(pqo."Id") AS "OptionCount"
FROM "PracticeExercises" pe
LEFT JOIN "PracticeQuestions" pq ON pq."PracticeExerciseId" = pe."Id" AND pq."IsDeleted" = false
LEFT JOIN "PracticeQuestionOptions" pqo ON pqo."PracticeQuestionId" = pq."Id" AND pqo."IsDeleted" = false
WHERE pe."LessonId" = 1 AND pe."IsDeleted" = false
GROUP BY pe."Id", pe."LessonId", pe."Title", pe."PassingScorePercent";
