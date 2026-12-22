using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSessionRecordingPolicy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_StudyCohortSession_RecordingMetadata",
                table: "StudyCohortSessions");

            migrationBuilder.AddColumn<bool>(
                name: "HasRecording",
                table: "StudyCohortSessions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MissingRecordingReason",
                table: "StudyCohortSessions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "StudyCohortSessions"
                SET "HasRecording" = TRUE
                WHERE "RecordingKey" IS NOT NULL;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_StudyCohortSession_RecordingMetadata",
                table: "StudyCohortSessions",
                sql: "(\"RecordingKey\" IS NULL AND \"RecordingDurationSeconds\" IS NULL AND \"RecordedAtUtc\" IS NULL AND \"HasRecording\" = FALSE) OR (\"RecordingKey\" IS NOT NULL AND \"RecordingDurationSeconds\" > 0 AND \"RecordedAtUtc\" IS NOT NULL AND \"HasRecording\" = TRUE)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "StudyCohortSessions" WHERE "MissingRecordingReason" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Cannot roll back recording policy: missing-recording audit reasons exist.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_StudyCohortSession_RecordingMetadata",
                table: "StudyCohortSessions");

            migrationBuilder.DropColumn(
                name: "HasRecording",
                table: "StudyCohortSessions");

            migrationBuilder.DropColumn(
                name: "MissingRecordingReason",
                table: "StudyCohortSessions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_StudyCohortSession_RecordingMetadata",
                table: "StudyCohortSessions",
                sql: "(\"RecordingKey\" IS NULL AND \"RecordingDurationSeconds\" IS NULL AND \"RecordedAtUtc\" IS NULL) OR (\"RecordingKey\" IS NOT NULL AND \"RecordingDurationSeconds\" > 0 AND \"RecordedAtUtc\" IS NOT NULL)");
        }
    }
}
