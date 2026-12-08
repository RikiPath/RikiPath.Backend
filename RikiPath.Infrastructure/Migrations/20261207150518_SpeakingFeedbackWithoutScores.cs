using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SpeakingFeedbackWithoutScores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "CertificationLevelId",
                table: "PracticeSubmissions",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<double>(
                name: "OverallScore",
                table: "GradingResults",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "PracticeSubmissions" WHERE "CertificationLevelId" IS NULL)
                       OR EXISTS (SELECT 1 FROM "GradingResults" WHERE "OverallScore" IS NULL) THEN
                        RAISE EXCEPTION 'Cannot roll back speaking feedback: level-free or score-free records exist.';
                    END IF;
                END $$;
                """);

            migrationBuilder.AlterColumn<int>(
                name: "CertificationLevelId",
                table: "PracticeSubmissions",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "OverallScore",
                table: "GradingResults",
                type: "double precision",
                nullable: false,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);
        }
    }
}
