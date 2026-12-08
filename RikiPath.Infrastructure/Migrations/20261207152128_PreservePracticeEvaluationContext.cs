using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PreservePracticeEvaluationContext : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReferenceText",
                table: "PracticeSubmissions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Topic",
                table: "PracticeSubmissions",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "PracticeSubmissions"
                               WHERE "ReferenceText" IS NOT NULL OR "Topic" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Cannot roll back practice context: saved topics or reference texts exist.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropColumn(
                name: "ReferenceText",
                table: "PracticeSubmissions");

            migrationBuilder.DropColumn(
                name: "Topic",
                table: "PracticeSubmissions");
        }
    }
}
