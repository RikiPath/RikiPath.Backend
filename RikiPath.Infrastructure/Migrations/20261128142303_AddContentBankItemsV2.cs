using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace RikiPath.Infrastructure.Migrations;

public partial class AddContentBankItemsV2 : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(name: "SortOrder", table: "ContentPassages", type: "integer", nullable: false, defaultValue: 0);
        migrationBuilder.CreateTable(
            name: "ContentBankItems",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                OwnerUserId = table.Column<int>(type: "integer", nullable: false),
                EntityType = table.Column<int>(type: "integer", nullable: false),
                NaturalKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                TargetEntityId = table.Column<int>(type: "integer", nullable: true),
                PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false),
                LatestBatchId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                ModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ContentBankItems", x => x.Id);
                table.ForeignKey("FK_ContentBankItems_Users_OwnerUserId", x => x.OwnerUserId,
                    "Users", "Id", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex("IX_ContentBankItems_EntityType_TargetEntityId", "ContentBankItems",
            new[] { "EntityType", "TargetEntityId" });
        migrationBuilder.CreateIndex("IX_ContentBankItems_OwnerUserId_EntityType_NaturalKey", "ContentBankItems",
            new[] { "OwnerUserId", "EntityType", "NaturalKey" }, unique: true,
            filter: "\"IsDeleted\" = false");

        // Preserve ownership of drafts created before the content bank existed.
        migrationBuilder.Sql("""
            INSERT INTO "ContentBankItems"
                ("OwnerUserId", "EntityType", "NaturalKey", "TargetEntityId", "PayloadJson", "Status", "IsDeleted")
            SELECT t."AuthorUserId", CASE WHEN t."ExamKind" IN (1, 2) THEN 7 ELSE 4 END,
                   'exam:' || t."Id", t."Id", '{}'::jsonb,
                   CASE t."PublishStatus" WHEN 1 THEN 1 WHEN 2 THEN 2 WHEN 3 THEN 3 WHEN 5 THEN 4 ELSE 0 END,
                   false
            FROM "MockTests" t JOIN "Users" u ON u."Id" = t."AuthorUserId"
            WHERE t."AuthorUserId" IS NOT NULL AND NOT t."IsDeleted";

            INSERT INTO "ContentBankItems"
                ("OwnerUserId", "EntityType", "NaturalKey", "TargetEntityId", "PayloadJson", "Status", "IsDeleted")
            SELECT q."AuthorUserId", 6, 'question:' || q."Id", q."Id", '{}'::jsonb,
                   CASE q."PublishStatus" WHEN 1 THEN 1 WHEN 2 THEN 2 WHEN 3 THEN 3 WHEN 5 THEN 4 ELSE 0 END,
                   false
            FROM "MockQuestions" q JOIN "Users" u ON u."Id" = q."AuthorUserId"
            WHERE q."AuthorUserId" IS NOT NULL AND NOT q."IsDeleted";

            INSERT INTO "ContentBankItems"
                ("OwnerUserId", "EntityType", "NaturalKey", "TargetEntityId", "PayloadJson", "Status", "IsDeleted")
            SELECT p."AuthorUserId", 8, 'passage:' || p."Id", p."Id", '{}'::jsonb,
                   CASE p."PublishStatus" WHEN 1 THEN 1 WHEN 2 THEN 2 WHEN 3 THEN 3 WHEN 5 THEN 4 ELSE 0 END,
                   false
            FROM "ContentPassages" p JOIN "Users" u ON u."Id" = p."AuthorUserId"
            WHERE p."AuthorUserId" IS NOT NULL AND NOT p."IsDeleted";

            WITH legacy AS (
                SELECT r.*, CASE WHEN r."EntityType" = 5 THEN
                    LEFT(r."RowKey", 470) || ' / level:' || COALESCE(
                        r."CertificateLevelId"::text,
                        r."PayloadJson"::jsonb ->> 'CertificateLevelId',
                        r."PayloadJson"::jsonb ->> 'certificateLevelId', '?')
                    ELSE r."RowKey" END AS natural_key
                FROM "ContentApprovalRequests" r
                JOIN "Users" u ON u."Id" = r."SubmittedByUserId"
                WHERE NOT r."IsDeleted" AND r."EntityType" IN (0, 1, 2, 3, 5)
            ), latest AS (
                SELECT legacy.*, ROW_NUMBER() OVER (
                    PARTITION BY "SubmittedByUserId", "EntityType", natural_key
                    ORDER BY "Id" DESC) AS seq
                FROM legacy
            )
            INSERT INTO "ContentBankItems"
                ("OwnerUserId", "EntityType", "NaturalKey", "TargetEntityId", "PayloadJson",
                 "Status", "LatestBatchId", "IsDeleted")
            SELECT "SubmittedByUserId", "EntityType", natural_key, "TargetEntityId",
                   "PayloadJson"::jsonb, "Status", "BatchId", false
            FROM latest WHERE seq = 1;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "ContentBankItems");
        migrationBuilder.DropColumn(name: "SortOrder", table: "ContentPassages");
    }
}
