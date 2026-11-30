using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations;

// Prepared source only. Rehearse on an isolated clone before applying.
public partial class PersistClassSessionLifecycle : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("Status", "StudyCohortSessions", type: "character varying(20)", maxLength: 20, nullable: true);
        migrationBuilder.AddColumn<DateTime>("ActualStartedAtUtc", "StudyCohortSessions", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<DateTime>("ActualEndedAtUtc", "StudyCohortSessions", type: "timestamp with time zone", nullable: true);
        // Preserve ambiguous historical sessions as NULL. Attendance proves delivery, never actual timestamps.
        migrationBuilder.Sql("""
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
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Rollback discards newly collected lifecycle data; export it before any approved rollback.
        migrationBuilder.DropColumn("Status", "StudyCohortSessions");
        migrationBuilder.DropColumn("ActualStartedAtUtc", "StudyCohortSessions");
        migrationBuilder.DropColumn("ActualEndedAtUtc", "StudyCohortSessions");
    }
}
