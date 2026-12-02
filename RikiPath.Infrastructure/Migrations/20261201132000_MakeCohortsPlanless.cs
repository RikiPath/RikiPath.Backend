using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MakeCohortsPlanless : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Level",
                table: "StudyCohorts",
                type: "character varying(12)",
                maxLength: 12,
                nullable: true);

            // Retain legacy class identity and tuition before removing the plan relationship.
            migrationBuilder.Sql("""
                UPDATE "StudyCohorts" AS c
                SET "Level" = upper(btrim(l."Code")),
                    "TotalTuitionSnapshot" = COALESCE(c."TotalTuitionSnapshot", p."Price"),
                    "CourseDurationWeeks" = CASE
                        WHEN c."CourseDurationWeeks" > 1 THEN c."CourseDurationWeeks"
                        WHEN p."SessionsPerWeek" > 0 AND p."TotalSessions" > 0
                            THEN GREATEST(1, CEIL(p."TotalSessions"::numeric / p."SessionsPerWeek")::integer)
                        ELSE 1 END
                FROM "StudyCoursePlans" AS p
                JOIN "CertificateLevels" AS l ON l."Id" = p."CertificateLevelId"
                WHERE c."PlanId" = p."Id";
                """);

            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "StudyCohorts" WHERE "Level" IS NULL OR length(btrim("Level")) = 0) THEN
                        RAISE EXCEPTION 'Legacy cohort level backfill failed; PlanId was preserved';
                    END IF;
                END $$;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Level",
                table: "StudyCohorts",
                type: "character varying(12)",
                maxLength: 12,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(12)",
                oldMaxLength: 12,
                oldNullable: true);

            migrationBuilder.DropForeignKey(
                name: "FK_StudyCohorts_StudyCoursePlans_PlanId",
                table: "StudyCohorts");

            migrationBuilder.DropIndex(
                name: "IX_StudyCohorts_PlanId",
                table: "StudyCohorts");

            migrationBuilder.DropColumn(
                name: "PlanId",
                table: "StudyCohorts");

            migrationBuilder.AlterColumn<int>(
                name: "PlanId",
                table: "StudyCourses",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DO $$ BEGIN RAISE EXCEPTION 'Planless classes cannot be converted back to plan-linked classes; use a reviewed forward migration'; END $$;");
        }
    }
}
