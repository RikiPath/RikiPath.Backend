using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddClassSessionRecordings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RecordedAtUtc",
                table: "StudyCohortSessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RecordingDurationSeconds",
                table: "StudyCohortSessions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecordingKey",
                table: "StudyCohortSessions",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_StudyCohortSession_RecordingMetadata",
                table: "StudyCohortSessions",
                sql: "(\"RecordingKey\" IS NULL AND \"RecordingDurationSeconds\" IS NULL AND \"RecordedAtUtc\" IS NULL) OR (\"RecordingKey\" IS NOT NULL AND \"RecordingDurationSeconds\" > 0 AND \"RecordedAtUtc\" IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "StudyCohortSessions" WHERE "RecordingKey" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Cannot roll back class session recordings: uploaded recordings exist.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_StudyCohortSession_RecordingMetadata",
                table: "StudyCohortSessions");

            migrationBuilder.DropColumn(
                name: "RecordedAtUtc",
                table: "StudyCohortSessions");

            migrationBuilder.DropColumn(
                name: "RecordingDurationSeconds",
                table: "StudyCohortSessions");

            migrationBuilder.DropColumn(
                name: "RecordingKey",
                table: "StudyCohortSessions");
        }
    }
}
