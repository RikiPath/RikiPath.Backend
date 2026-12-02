-- RikiPath Stage 5 — remove ONLY the demo in-class quizzes of the Stage 5 demo class (DEVELOPMENT / LOCAL ONLY).
DO $cleanup$
DECLARE v_cohort int; v_attempts int[];
BEGIN
  IF current_database() <> 'rikipath_local' THEN RAISE EXCEPTION 'Cleanup runs only on rikipath_local (found %)', current_database(); END IF;
  SELECT "Id" INTO v_cohort FROM "StudyCohorts" WHERE "Name" = '[Demo Stage 5] Lớp JLPT N5 đã hoàn thành';
  IF v_cohort IS NULL THEN RETURN; END IF;
  SELECT array_agg(a."AttemptId") INTO v_attempts FROM "ClassQuizAssignments" a JOIN "ClassQuizzes" q ON q."Id" = a."QuizId"
   WHERE q."CohortId" = v_cohort AND q."Title" LIKE 'Kiểm tra kiến thức lần %' AND a."AttemptId" IS NOT NULL;
  DELETE FROM "ClassQuizAssignments" WHERE "QuizId" IN (SELECT "Id" FROM "ClassQuizzes" WHERE "CohortId" = v_cohort AND "Title" LIKE 'Kiểm tra kiến thức lần %');
  DELETE FROM "ClassQuizzes" WHERE "CohortId" = v_cohort AND "Title" LIKE 'Kiểm tra kiến thức lần %';
  DELETE FROM "MockTestSectionResults" WHERE "MockTestAttemptId" = ANY(coalesce(v_attempts, ARRAY[]::int[]));
  DELETE FROM "MockTestAnswers" WHERE "PracticeTestAttemptId" = ANY(coalesce(v_attempts, ARRAY[]::int[]));
  DELETE FROM "MockTestAttempts" WHERE "Id" = ANY(coalesce(v_attempts, ARRAY[]::int[])) AND "UserId" = 900009 AND "AttemptKind" = 2;
  RAISE NOTICE 'Demo quizzes removed for cohort %', v_cohort;
END
$cleanup$;
