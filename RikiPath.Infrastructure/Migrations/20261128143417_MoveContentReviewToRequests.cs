using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MoveContentReviewToRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "ContentApprovalRequests" r
                SET "ReviewNote" = COALESCE(r."ReviewNote", t."ReviewNote"),
                    "ReviewedAt" = COALESCE(r."ReviewedAt", t."ReviewedAt"),
                    "ReviewedByName" = COALESCE(r."ReviewedByName", t."ReviewedByName"),
                    "ReviewHistoryJson" = COALESCE(r."ReviewHistoryJson", t."ReviewHistoryJson"::jsonb)
                FROM "MockTests" t
                WHERE r."TargetEntityId" = t."Id" AND r."EntityType" IN (4, 7);

                UPDATE "ContentApprovalRequests" r
                SET "ReviewNote" = COALESCE(r."ReviewNote", q."ReviewNote"),
                    "ReviewedAt" = COALESCE(r."ReviewedAt", q."ReviewedAt"),
                    "ReviewedByName" = COALESCE(r."ReviewedByName", q."ReviewedByName"),
                    "ReviewHistoryJson" = COALESCE(r."ReviewHistoryJson", q."ReviewHistoryJson"::jsonb)
                FROM "MockQuestions" q
                WHERE r."TargetEntityId" = q."Id" AND r."EntityType" = 6;

                UPDATE "ContentApprovalRequests" r
                SET "ReviewNote" = COALESCE(r."ReviewNote", p."ReviewNote"),
                    "ReviewedAt" = COALESCE(r."ReviewedAt", p."ReviewedAt"),
                    "ReviewedByName" = COALESCE(r."ReviewedByName", p."ReviewedByName"),
                    "ReviewHistoryJson" = COALESCE(r."ReviewHistoryJson", p."ReviewHistoryJson"::jsonb)
                FROM "ContentPassages" p
                WHERE r."TargetEntityId" = p."Id" AND r."EntityType" = 8;
                """);
            migrationBuilder.DropIndex(
                name: "IX_MockQuestions_AuthorUserId",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "AuthorUserId",
                table: "MockTests");

            migrationBuilder.DropColumn(
                name: "ReviewHistoryJson",
                table: "MockTests");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                table: "MockTests");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "MockTests");

            migrationBuilder.DropColumn(
                name: "ReviewedByName",
                table: "MockTests");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                table: "MockTests");

            migrationBuilder.DropColumn(
                name: "AuthorUserId",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "ReviewHistoryJson",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "ReviewedByName",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "AuthorUserId",
                table: "ContentPassages");

            migrationBuilder.DropColumn(
                name: "ReviewHistoryJson",
                table: "ContentPassages");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                table: "ContentPassages");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "ContentPassages");

            migrationBuilder.DropColumn(
                name: "ReviewedByName",
                table: "ContentPassages");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                table: "ContentPassages");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AuthorUserId",
                table: "MockTests",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewHistoryJson",
                table: "MockTests",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                table: "MockTests",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAt",
                table: "MockTests",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewedByName",
                table: "MockTests",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAt",
                table: "MockTests",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AuthorUserId",
                table: "MockQuestions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewHistoryJson",
                table: "MockQuestions",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                table: "MockQuestions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAt",
                table: "MockQuestions",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewedByName",
                table: "MockQuestions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAt",
                table: "MockQuestions",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AuthorUserId",
                table: "ContentPassages",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewHistoryJson",
                table: "ContentPassages",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                table: "ContentPassages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAt",
                table: "ContentPassages",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewedByName",
                table: "ContentPassages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAt",
                table: "ContentPassages",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_AuthorUserId",
                table: "MockQuestions",
                column: "AuthorUserId");
        }
    }
}
