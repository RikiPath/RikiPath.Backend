START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129090000_PersistClassSessionLifecycle') THEN
    ALTER TABLE "StudyCohortSessions" ADD "Status" character varying(20);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129090000_PersistClassSessionLifecycle') THEN
    ALTER TABLE "StudyCohortSessions" ADD "ActualStartedAtUtc" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129090000_PersistClassSessionLifecycle') THEN
    ALTER TABLE "StudyCohortSessions" ADD "ActualEndedAtUtc" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129090000_PersistClassSessionLifecycle') THEN
    UPDATE "StudyCohortSessions" s SET "Status" = 'Completed'
    WHERE EXISTS (
        SELECT 1 FROM "StudyCourseSessions" cs JOIN "StudyCourses" c ON c."Id" = cs."CourseId"
        WHERE cs."AvailabilityId" = s."AvailabilityId" AND c."CohortId" = s."CohortId"
            AND c."PaymentStatus" IN ('Paid', 'PartiallyRefunded')
            AND c."Status" IN ('Ready', 'Active', 'Completed')
    ) AND NOT EXISTS (
        SELECT 1 FROM "StudyCourses" c WHERE c."CohortId" = s."CohortId"
            AND c."PaymentStatus" IN ('Paid', 'PartiallyRefunded')
            AND c."Status" IN ('Ready', 'Active', 'Completed')
            AND NOT EXISTS (SELECT 1 FROM "StudyCourseSessions" cs
                WHERE cs."CourseId" = c."Id" AND cs."AvailabilityId" = s."AvailabilityId"
                AND cs."Status" IN ('Present', 'Absent', 'ExcusedAbsent', 'Completed'))
    );
    UPDATE "StudyCohortSessions" s SET "Status" = 'Cancelled'
    FROM "StudyCohorts" c WHERE c."Id" = s."CohortId" AND c."Status" = 'Cancelled' AND s."Status" IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129090000_PersistClassSessionLifecycle') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261129090000_PersistClassSessionLifecycle', '8.0.8');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    ALTER TABLE "CohortComplaints" ADD "Title" character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    ALTER TABLE "CohortComplaints" ADD "CourseSessionId" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    ALTER TABLE "CohortComplaints" ADD "MentorDisclosure" character varying(2000);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    ALTER TABLE "CohortComplaints" ADD "MentorAccessGrantedAtUtc" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    ALTER TABLE "CohortComplaints" ADD "MentorEvidenceAllowed" boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    ALTER TABLE "CohortComplaintEvents" ADD "EvidenceUrl" character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    ALTER TABLE "CohortComplaints" DROP CONSTRAINT "CK_CohortComplaint_Status";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    ALTER TABLE "CohortComplaints" ADD CONSTRAINT "CK_CohortComplaint_Status" CHECK ("Status" IN ('Open', 'UnderReview', 'NeedsInformation', 'Resolved', 'Rejected', 'Withdrawn'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    CREATE INDEX "IX_CohortComplaints_CourseSessionId" ON "CohortComplaints" ("CourseSessionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    ALTER TABLE "CohortComplaints" ADD CONSTRAINT "FK_CohortComplaints_StudyCourseSessions_CourseSessionId" FOREIGN KEY ("CourseSessionId") REFERENCES "StudyCourseSessions" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    CREATE TABLE "CohortLearningFeedback" (
        "Id" integer GENERATED BY DEFAULT AS IDENTITY,
        "CourseId" integer NOT NULL,
        "CourseSessionId" integer,
        "LearnerId" integer NOT NULL,
        "MentorId" integer NOT NULL,
        "RespondedById" integer,
        "Topic" character varying(30) NOT NULL,
        "Message" character varying(2000) NOT NULL,
        "EvidenceUrl" character varying(500),
        "Response" character varying(2000),
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "RespondedAtUtc" timestamp with time zone,
        "IdempotencyKey" uuid NOT NULL,
        "Revision" integer NOT NULL,
        CONSTRAINT "PK_CohortLearningFeedback" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CohortLearningFeedback_StudyCourses_CourseId" FOREIGN KEY ("CourseId") REFERENCES "StudyCourses" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_CohortLearningFeedback_StudyCourseSessions_CourseSessionId" FOREIGN KEY ("CourseSessionId") REFERENCES "StudyCourseSessions" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_CohortLearningFeedback_Users_LearnerId" FOREIGN KEY ("LearnerId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_CohortLearningFeedback_Users_MentorId" FOREIGN KEY ("MentorId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_CohortLearningFeedback_Users_RespondedById" FOREIGN KEY ("RespondedById") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    CREATE INDEX "IX_CohortLearningFeedback_CourseId" ON "CohortLearningFeedback" ("CourseId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    CREATE INDEX "IX_CohortLearningFeedback_CourseSessionId" ON "CohortLearningFeedback" ("CourseSessionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    CREATE INDEX "IX_CohortLearningFeedback_MentorId" ON "CohortLearningFeedback" ("MentorId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    CREATE INDEX "IX_CohortLearningFeedback_RespondedById" ON "CohortLearningFeedback" ("RespondedById");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    CREATE UNIQUE INDEX "IX_CohortLearningFeedback_LearnerId_IdempotencyKey" ON "CohortLearningFeedback" ("LearnerId", "IdempotencyKey");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129110000_AddLearningFeedbackAndComplaintWorkflow') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261129110000_AddLearningFeedbackAndComplaintWorkflow', '8.0.8');
    END IF;
END $EF$;
COMMIT;

