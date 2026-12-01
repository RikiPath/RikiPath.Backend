-- =============================================================================================
-- RikiPath Stage 5 — remove the competency demo seed (DEVELOPMENT / LOCAL ONLY).
-- Deletes only rows created by dev-stage5-competency-demo.sql (identified by its markers).
-- =============================================================================================
DO $cleanup$
DECLARE v_cohort int; v_course int;
BEGIN
  IF current_database() <> 'rikipath_local' THEN RAISE EXCEPTION 'Cleanup runs only on rikipath_local (found %)', current_database(); END IF;
  SELECT "Id" INTO v_cohort FROM "StudyCohorts" WHERE "Name" = '[Demo Stage 5] Lớp JLPT N5 đã hoàn thành';
  SELECT "Id" INTO v_course FROM "StudyCourses" WHERE "LearnerId" = 900009 AND "PurchaseKey" = '5e5d0005-de30-4000-8000-000000900009'::uuid;
  IF v_cohort IS NOT NULL THEN
    DELETE FROM "ClassQuizAssignments" WHERE "QuizId" IN (SELECT "Id" FROM "ClassQuizzes" WHERE "CohortId" = v_cohort);
    DELETE FROM "ClassQuizzes" WHERE "CohortId" = v_cohort;
  END IF;
  DELETE FROM "MockTestSectionResults" WHERE "CreatedBy" = '5e5d0005-de30-4000-8000-000000000005'::uuid;
  DELETE FROM "MockTestAnswers" WHERE "CreatedBy" = '5e5d0005-de30-4000-8000-000000000005'::uuid;
  DELETE FROM "MockTestAttempts" WHERE "CreatedBy" = '5e5d0005-de30-4000-8000-000000000005'::uuid AND "UserId" = 900009 AND "AttemptKind" = 2;
  DELETE FROM "GradingResults" WHERE "CreatedBy" = '5e5d0005-de30-4000-8000-000000000005'::uuid;
  DELETE FROM "HomeworkSubmissions" WHERE "CreatedBy" = '5e5d0005-de30-4000-8000-000000000005'::uuid;
  DELETE FROM "HomeworkAssignments" WHERE "CreatedBy" = '5e5d0005-de30-4000-8000-000000000005'::uuid;
  IF v_course IS NOT NULL THEN
    DELETE FROM "StudyCourseSessions" WHERE "CourseId" = v_course;
    DELETE FROM "StudyCourses" WHERE "Id" = v_course;
  END IF;
  IF v_cohort IS NOT NULL THEN
    DELETE FROM "StudyCohortSessions" WHERE "CohortId" = v_cohort;
    DELETE FROM "StudyCohorts" WHERE "Id" = v_cohort;
  END IF;
  DELETE FROM "MentorAvailabilities" WHERE "CreatedBy" = '5e5d0005-de30-4000-8000-000000000005'::uuid AND "MentorId" = 900002;
  RAISE NOTICE 'Stage 5 demo removed (cohort %, enrollment %)', v_cohort, v_course;
END
$cleanup$;
