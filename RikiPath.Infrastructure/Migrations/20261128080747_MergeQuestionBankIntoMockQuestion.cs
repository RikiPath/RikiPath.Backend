using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MergeQuestionBankIntoMockQuestion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MockQuestions_QuestionBankItems_QuestionBankItemId",
                table: "MockQuestions");

            migrationBuilder.DropIndex(
                name: "IX_MockQuestions_QuestionBankItemId",
                table: "MockQuestions");

            // 1. Giữ cột QuestionBankItemId tạm thời để map dữ liệu, tạo các cột mới
            migrationBuilder.AddColumn<int>(
                name: "ParentQuestionId",
                table: "MockQuestions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AiProvenanceJson",
                table: "MockQuestions",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AuthorUserId",
                table: "MockQuestions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CertificateLevelId",
                table: "MockQuestions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ContentFingerprint",
                table: "MockQuestions",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Difficulty",
                table: "MockQuestions",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GroupSortOrder",
                table: "MockQuestions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsArchivedVersion",
                table: "MockQuestions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "LanguageSkillId",
                table: "MockQuestions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "OptionsJson",
                table: "MockQuestions",
                type: "jsonb",
                nullable: true);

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

            migrationBuilder.AddColumn<Guid>(
                name: "QuestionIdentity",
                table: "MockQuestions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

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

            migrationBuilder.AddColumn<string>(
                name: "RightsStatus",
                table: "MockQuestions",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceReference",
                table: "MockQuestions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceType",
                table: "MockQuestions",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Manual");

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAt",
                table: "MockQuestions",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TagsJson",
                table: "MockQuestions",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Topic",
                table: "MockQuestions",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MockTestSectionId",
                table: "ContentPassages",
                type: "integer",
                nullable: true);

            // 2. DI TRÚ DỮ LIỆU TỪ QuestionBankItems SANG MockQuestions
            migrationBuilder.Sql(@"
                -- 2a. Cập nhật metadata cho các MockQuestions đã từng link tới QuestionBankItems
                UPDATE ""MockQuestions"" mq
                SET 
                    ""CertificateLevelId"" = qbi.""CertificateLevelId"",
                    ""LanguageSkillId"" = qbi.""LanguageSkillId"",
                    ""ParentQuestionId"" = qbi.""ParentQuestionId"",
                    ""AiProvenanceJson"" = qbi.""AiProvenanceJson"",
                    ""AuthorUserId"" = qbi.""AuthorUserId"",
                    ""ContentFingerprint"" = qbi.""ContentFingerprint"",
                    ""Difficulty"" = qbi.""Difficulty"",
                    ""GroupSortOrder"" = qbi.""GroupSortOrder"",
                    ""IsArchivedVersion"" = qbi.""IsArchivedVersion"",
                    ""OptionsJson"" = qbi.""OptionsJson"",
                    ""PublishStatus"" = qbi.""PublishStatus"",
                    ""PublishedAt"" = qbi.""PublishedAt"",
                    ""QuestionIdentity"" = qbi.""QuestionIdentity"",
                    ""ReviewHistoryJson"" = qbi.""ReviewHistoryJson"",
                    ""ReviewNote"" = qbi.""ReviewNote"",
                    ""ReviewedAt"" = qbi.""ReviewedAt"",
                    ""ReviewedByName"" = qbi.""ReviewedByName"",
                    ""RightsStatus"" = qbi.""RightsStatus"",
                    ""SourceReference"" = qbi.""SourceReference"",
                    ""SourceType"" = qbi.""SourceType"",
                    ""SubmittedAt"" = qbi.""SubmittedAt"",
                    ""TagsJson"" = qbi.""TagsJson"",
                    ""Topic"" = qbi.""Topic""
                FROM ""QuestionBankItems"" qbi
                WHERE mq.""QuestionBankItemId"" = qbi.""Id"";

                -- 2b. Chèn các câu hỏi độc lập từ QuestionBankItems (chưa có trong MockQuestions)
                -- Lưu ý: Chỉ chạy nếu bảng MockTestSections có ít nhất 1 record để gán PracticeTestSectionId bắt buộc
                INSERT INTO ""MockQuestions"" (
                    ""PracticeTestSectionId"", ""CertificateLevelId"", ""LanguageSkillId"", ""PassageId"",
                    ""AiProvenanceJson"", ""AnswerKeyJson"", ""AudioTranscript"", ""AudioUrl"",
                    ""AuthorUserId"", ""ContentFingerprint"", ""CreatedBy"", ""CreatedDate"",
                    ""Difficulty"", ""Explanation"", ""GroupSortOrder"", ""ImageUrl"",
                    ""InteractionDataJson"", ""IsArchivedVersion"", ""IsDeleted"", ""ModifiedBy"",
                    ""ModifiedDate"", ""OptionsJson"", ""ParentQuestionId"", ""PlaybackPolicyJson"",
                    ""PublishStatus"", ""PublishedAt"", ""QuestionGroupTitle"", ""QuestionIdentity"",
                    ""QuestionText"", ""QuestionType"", ""QuestionVersion"", ""ReviewHistoryJson"",
                    ""ReviewNote"", ""ReviewedAt"", ""ReviewedByName"", ""RightsStatus"",
                    ""SkillMetadataJson"", ""SortOrder"", ""SourceReference"", ""SourceType"",
                    ""SubmittedAt"", ""TagsJson"", ""TemplateKind"", ""Topic""
                )
                SELECT
                    (SELECT ""Id"" FROM ""MockTestSections"" ORDER BY ""Id"" LIMIT 1),
                    qbi.""CertificateLevelId"", qbi.""LanguageSkillId"", qbi.""PassageId"",
                    qbi.""AiProvenanceJson"", qbi.""AnswerKeyJson"", qbi.""AudioTranscript"", qbi.""AudioUrl"",
                    qbi.""AuthorUserId"", qbi.""ContentFingerprint"", qbi.""CreatedBy"", qbi.""CreatedDate"",
                    qbi.""Difficulty"", qbi.""Explanation"", qbi.""GroupSortOrder"", qbi.""ImageUrl"",
                    qbi.""InteractionDataJson"", qbi.""IsArchivedVersion"", qbi.""IsDeleted"", qbi.""ModifiedBy"",
                    qbi.""ModifiedDate"", qbi.""OptionsJson"", qbi.""ParentQuestionId"", qbi.""PlaybackPolicyJson"",
                    qbi.""PublishStatus"", qbi.""PublishedAt"", qbi.""QuestionGroupTitle"", qbi.""QuestionIdentity"",
                    qbi.""QuestionText"", qbi.""QuestionType"", qbi.""Version"", qbi.""ReviewHistoryJson"",
                    qbi.""ReviewNote"", qbi.""ReviewedAt"", qbi.""ReviewedByName"", qbi.""RightsStatus"",
                    qbi.""SkillMetadataJson"", qbi.""GroupSortOrder"", qbi.""SourceReference"", qbi.""SourceType"",
                    qbi.""SubmittedAt"", qbi.""TagsJson"", qbi.""TemplateKind"", qbi.""Topic""
                FROM ""QuestionBankItems"" qbi
                WHERE qbi.""IsDeleted"" = false
                  AND NOT EXISTS (
                      SELECT 1 FROM ""MockQuestions"" mq WHERE mq.""QuestionBankItemId"" = qbi.""Id""
                  )
                  AND EXISTS (SELECT 1 FROM ""MockTestSections"");

                -- 2c. Với các MockQuestions cũ không link QuestionBankItem nào, lấy CertificateLevelId qua MockTestSection -> MockTest
                UPDATE ""MockQuestions"" mq
                SET ""CertificateLevelId"" = mt.""CertificationLevelId""
                FROM ""MockTestSections"" mts
                JOIN ""MockTests"" mt ON mts.""MockTestId"" = mt.""Id""
                WHERE mq.""PracticeTestSectionId"" = mts.""Id""
                  AND mq.""CertificateLevelId"" NOT IN (SELECT ""Id"" FROM ""CertificateLevels"");

                -- Lấy LanguageSkillId qua MockTestSection
                UPDATE ""MockQuestions"" mq
                SET ""LanguageSkillId"" = mts.""SkillId""
                FROM ""MockTestSections"" mts
                WHERE mq.""PracticeTestSectionId"" = mts.""Id""
                  AND mq.""LanguageSkillId"" NOT IN (SELECT ""Id"" FROM ""LanguageSkills"");

                -- Fallback cuối cùng nếu vẫn còn bản ghi mồ côi
                UPDATE ""MockQuestions""
                SET ""CertificateLevelId"" = (SELECT ""Id"" FROM ""CertificateLevels"" ORDER BY ""Id"" LIMIT 1)
                WHERE ""CertificateLevelId"" NOT IN (SELECT ""Id"" FROM ""CertificateLevels"");

                UPDATE ""MockQuestions""
                SET ""LanguageSkillId"" = (SELECT ""Id"" FROM ""LanguageSkills"" ORDER BY ""Id"" LIMIT 1)
                WHERE ""LanguageSkillId"" NOT IN (SELECT ""Id"" FROM ""LanguageSkills"");
            ");

            // 3. Xóa cột và bảng cũ sau khi đã chuyển xong dữ liệu
            migrationBuilder.DropColumn(
                name: "QuestionBankItemId",
                table: "MockQuestions");

            migrationBuilder.DropTable(
                name: "QuestionBankItems");

            // 4. Tạo Index và Foreign Key
            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_AuthorUserId",
                table: "MockQuestions",
                column: "AuthorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_CertificateLevelId_LanguageSkillId_PublishSta~",
                table: "MockQuestions",
                columns: new[] { "CertificateLevelId", "LanguageSkillId", "PublishStatus", "IsArchivedVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_ContentFingerprint",
                table: "MockQuestions",
                column: "ContentFingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_LanguageSkillId",
                table: "MockQuestions",
                column: "LanguageSkillId");

            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_QuestionIdentity",
                table: "MockQuestions",
                column: "QuestionIdentity");

            migrationBuilder.CreateIndex(
                name: "IX_ContentPassages_MockTestSectionId",
                table: "ContentPassages",
                column: "MockTestSectionId");

            migrationBuilder.AddForeignKey(
                name: "FK_ContentPassages_MockTestSections_MockTestSectionId",
                table: "ContentPassages",
                column: "MockTestSectionId",
                principalTable: "MockTestSections",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ContentPassages_MockTestSections_MockTestSectionId",
                table: "ContentPassages");

            migrationBuilder.DropForeignKey(
                name: "FK_MockQuestions_CertificateLevels_CertificateLevelId",
                table: "MockQuestions");

            migrationBuilder.DropForeignKey(
                name: "FK_MockQuestions_LanguageSkills_LanguageSkillId",
                table: "MockQuestions");

            migrationBuilder.DropIndex(
                name: "IX_MockQuestions_AuthorUserId",
                table: "MockQuestions");

            migrationBuilder.DropIndex(
                name: "IX_MockQuestions_CertificateLevelId_LanguageSkillId_PublishSta~",
                table: "MockQuestions");

            migrationBuilder.DropIndex(
                name: "IX_MockQuestions_ContentFingerprint",
                table: "MockQuestions");

            migrationBuilder.DropIndex(
                name: "IX_MockQuestions_LanguageSkillId",
                table: "MockQuestions");

            migrationBuilder.DropIndex(
                name: "IX_MockQuestions_QuestionIdentity",
                table: "MockQuestions");

            migrationBuilder.DropIndex(
                name: "IX_ContentPassages_MockTestSectionId",
                table: "ContentPassages");

            migrationBuilder.DropColumn(
                name: "AiProvenanceJson",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "AuthorUserId",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "CertificateLevelId",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "ContentFingerprint",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "Difficulty",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "GroupSortOrder",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "IsArchivedVersion",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "LanguageSkillId",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "OptionsJson",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "PublishStatus",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "PublishedAt",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "QuestionIdentity",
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
                name: "RightsStatus",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "SourceReference",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "SourceType",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "TagsJson",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "Topic",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "MockTestSectionId",
                table: "ContentPassages");

            migrationBuilder.RenameColumn(
                name: "ParentQuestionId",
                table: "MockQuestions",
                newName: "QuestionBankItemId");

            migrationBuilder.CreateTable(
                name: "QuestionBankItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CertificateLevelId = table.Column<int>(type: "integer", nullable: false),
                    LanguageSkillId = table.Column<int>(type: "integer", nullable: false),
                    PassageId = table.Column<int>(type: "integer", nullable: true),
                    AiProvenanceJson = table.Column<string>(type: "jsonb", nullable: true),
                    AnswerKeyJson = table.Column<string>(type: "jsonb", nullable: true),
                    AudioDurationSeconds = table.Column<int>(type: "integer", nullable: true),
                    AudioTranscript = table.Column<string>(type: "text", nullable: true),
                    AudioUrl = table.Column<string>(type: "text", nullable: true),
                    AuthorUserId = table.Column<int>(type: "integer", nullable: true),
                    ContentFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Difficulty = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Explanation = table.Column<string>(type: "text", nullable: true),
                    GroupSortOrder = table.Column<int>(type: "integer", nullable: false),
                    ImageUrl = table.Column<string>(type: "text", nullable: true),
                    InteractionDataJson = table.Column<string>(type: "jsonb", nullable: true),
                    IsArchivedVersion = table.Column<bool>(type: "boolean", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    OptionsJson = table.Column<string>(type: "jsonb", nullable: true),
                    ParentQuestionId = table.Column<int>(type: "integer", nullable: true),
                    PlaybackPolicyJson = table.Column<string>(type: "jsonb", nullable: true),
                    PublishStatus = table.Column<int>(type: "integer", nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    QuestionGroupTitle = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    QuestionIdentity = table.Column<Guid>(type: "uuid", nullable: false),
                    QuestionText = table.Column<string>(type: "text", nullable: false),
                    QuestionType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false, defaultValue: "SingleChoice"),
                    ReviewHistoryJson = table.Column<string>(type: "jsonb", nullable: true),
                    ReviewNote = table.Column<string>(type: "text", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ReviewedByName = table.Column<string>(type: "text", nullable: true),
                    RightsStatus = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    SkillMetadataJson = table.Column<string>(type: "jsonb", nullable: true),
                    SourceReference = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    SourceType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false, defaultValue: "Manual"),
                    SubmittedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    TagsJson = table.Column<string>(type: "jsonb", nullable: true),
                    TemplateKind = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false, defaultValue: "VocabMeaning"),
                    Topic = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuestionBankItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_QuestionBankItems_CertificateLevels_CertificateLevelId",
                        column: x => x.CertificateLevelId,
                        principalTable: "CertificateLevels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_QuestionBankItems_ContentPassages_PassageId",
                        column: x => x.PassageId,
                        principalTable: "ContentPassages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_QuestionBankItems_LanguageSkills_LanguageSkillId",
                        column: x => x.LanguageSkillId,
                        principalTable: "LanguageSkills",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_QuestionBankItemId",
                table: "MockQuestions",
                column: "QuestionBankItemId");

            migrationBuilder.CreateIndex(
                name: "IX_QuestionBankItems_AuthorUserId",
                table: "QuestionBankItems",
                column: "AuthorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_QuestionBankItems_CertificateLevelId_LanguageSkillId_Publis~",
                table: "QuestionBankItems",
                columns: new[] { "CertificateLevelId", "LanguageSkillId", "PublishStatus", "IsArchivedVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_QuestionBankItems_ContentFingerprint",
                table: "QuestionBankItems",
                column: "ContentFingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_QuestionBankItems_LanguageSkillId",
                table: "QuestionBankItems",
                column: "LanguageSkillId");

            migrationBuilder.CreateIndex(
                name: "IX_QuestionBankItems_PassageId",
                table: "QuestionBankItems",
                column: "PassageId");

            migrationBuilder.CreateIndex(
                name: "IX_QuestionBankItems_QuestionIdentity",
                table: "QuestionBankItems",
                column: "QuestionIdentity");

            migrationBuilder.AddForeignKey(
                name: "FK_MockQuestions_QuestionBankItems_QuestionBankItemId",
                table: "MockQuestions",
                column: "QuestionBankItemId",
                principalTable: "QuestionBankItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
