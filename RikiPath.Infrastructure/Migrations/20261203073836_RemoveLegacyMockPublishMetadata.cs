using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RemoveLegacyMockPublishMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // InitialCreate (20261130043054) omitted these legacy shadow columns on fresh databases while
            // pre-squash databases may still retain them. Use IF EXISTS so Up() is safe on both schemas.
            migrationBuilder.Sql("""
                ALTER TABLE "MockQuestions" DROP CONSTRAINT IF EXISTS "FK_MockQuestions_CertificateLevels_CertificateLevelId";
                ALTER TABLE "MockQuestions" DROP CONSTRAINT IF EXISTS "FK_MockQuestions_LanguageSkills_LanguageSkillId";
                ALTER TABLE "MockQuestions" DROP CONSTRAINT IF EXISTS "FK_MockQuestions_MockQuestions_SourceQuestionId";
                DROP INDEX IF EXISTS "IX_MockQuestions_CertificateLevelId_LanguageSkillId_PublishSta~";
                DROP INDEX IF EXISTS "IX_MockQuestions_LanguageSkillId";
                DROP INDEX IF EXISTS "IX_MockQuestions_SourceQuestionId";
                ALTER TABLE "MockTests" DROP COLUMN IF EXISTS "PublishStatus";
                ALTER TABLE "MockTests" DROP COLUMN IF EXISTS "PublishedAt";
                ALTER TABLE "MockTests" DROP COLUMN IF EXISTS "RightsStatus";
                ALTER TABLE "MockQuestions" DROP COLUMN IF EXISTS "CertificateLevelId";
                ALTER TABLE "MockQuestions" DROP COLUMN IF EXISTS "LanguageSkillId";
                ALTER TABLE "MockQuestions" DROP COLUMN IF EXISTS "PublishStatus";
                ALTER TABLE "MockQuestions" DROP COLUMN IF EXISTS "PublishedAt";
                ALTER TABLE "MockQuestions" DROP COLUMN IF EXISTS "RightsStatus";
                ALTER TABLE "MockQuestions" DROP COLUMN IF EXISTS "SourceQuestionId";
                ALTER TABLE "ContentPassages" DROP COLUMN IF EXISTS "PublishStatus";
                ALTER TABLE "ContentPassages" DROP COLUMN IF EXISTS "PublishedAt";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PublishStatus",
                table: "MockTests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "PublishedAt",
                table: "MockTests",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RightsStatus",
                table: "MockTests",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CertificateLevelId",
                table: "MockQuestions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "LanguageSkillId",
                table: "MockQuestions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PublishStatus",
                table: "MockQuestions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "PublishedAt",
                table: "MockQuestions",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RightsStatus",
                table: "MockQuestions",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SourceQuestionId",
                table: "MockQuestions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PublishStatus",
                table: "ContentPassages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "PublishedAt",
                table: "ContentPassages",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_CertificateLevelId_LanguageSkillId_PublishSta~",
                table: "MockQuestions",
                columns: new[] { "CertificateLevelId", "LanguageSkillId", "PublishStatus", "IsArchivedVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_LanguageSkillId",
                table: "MockQuestions",
                column: "LanguageSkillId");

            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_SourceQuestionId",
                table: "MockQuestions",
                column: "SourceQuestionId");

            migrationBuilder.AddForeignKey(
                name: "FK_MockQuestions_CertificateLevels_CertificateLevelId",
                table: "MockQuestions",
                column: "CertificateLevelId",
                principalTable: "CertificateLevels",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MockQuestions_LanguageSkills_LanguageSkillId",
                table: "MockQuestions",
                column: "LanguageSkillId",
                principalTable: "LanguageSkills",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MockQuestions_MockQuestions_SourceQuestionId",
                table: "MockQuestions",
                column: "SourceQuestionId",
                principalTable: "MockQuestions",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
