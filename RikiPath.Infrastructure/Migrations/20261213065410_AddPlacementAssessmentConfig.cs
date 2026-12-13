using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPlacementAssessmentConfig : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlacementAssessmentConfigs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CertificateLevelId = table.Column<int>(type: "integer", nullable: true),
                    TimeLimitMinutes = table.Column<int>(type: "integer", nullable: false, defaultValue: 30),
                    MinSkillsForRadarChart = table.Column<int>(type: "integer", nullable: false, defaultValue: 3),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlacementAssessmentConfigs", x => x.Id);
                    table.CheckConstraint("CK_PlacementAssessmentConfigs_MinSkillsForRadarChart", "\"MinSkillsForRadarChart\" >= 3");
                    table.CheckConstraint("CK_PlacementAssessmentConfigs_TimeLimitMinutes", "\"TimeLimitMinutes\" >= 1 AND \"TimeLimitMinutes\" <= 240");
                    table.ForeignKey(
                        name: "FK_PlacementAssessmentConfigs_CertificateLevels_CertificateLev~",
                        column: x => x.CertificateLevelId,
                        principalTable: "CertificateLevels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlacementAssessmentSkillConfigs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PlacementAssessmentConfigId = table.Column<int>(type: "integer", nullable: false),
                    LanguageSkillId = table.Column<int>(type: "integer", nullable: false),
                    IncludeInAssessment = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    QuestionCount = table.Column<int>(type: "integer", nullable: false),
                    PassageCount = table.Column<int>(type: "integer", nullable: true),
                    QuestionsPerPassage = table.Column<int>(type: "integer", nullable: true),
                    IsOptional = table.Column<bool>(type: "boolean", nullable: false),
                    MinimumQuestionsRequired = table.Column<int>(type: "integer", nullable: false, defaultValue: 3),
                    AssessmentOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    ShowOnResultChart = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    ShowAsZeroWhenMissing = table.Column<bool>(type: "boolean", nullable: false),
                    ChartDisplayOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ModifiedDate = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlacementAssessmentSkillConfigs", x => x.Id);
                    table.CheckConstraint("CK_PlacementAssessmentSkillConfigs_AssessmentOrder", "\"AssessmentOrder\" >= 1");
                    table.CheckConstraint("CK_PlacementAssessmentSkillConfigs_ChartDisplayOrder", "\"ChartDisplayOrder\" >= 1");
                    table.CheckConstraint("CK_PlacementAssessmentSkillConfigs_MinimumQuestionsRequired", "\"MinimumQuestionsRequired\" >= 0");
                    table.CheckConstraint("CK_PlacementAssessmentSkillConfigs_PassageCount", "\"PassageCount\" IS NULL OR \"PassageCount\" >= 1");
                    table.CheckConstraint("CK_PlacementAssessmentSkillConfigs_QuestionCount", "\"QuestionCount\" >= 0");
                    table.CheckConstraint("CK_PlacementAssessmentSkillConfigs_QuestionsPerPassage", "\"QuestionsPerPassage\" IS NULL OR \"QuestionsPerPassage\" >= 1");
                    table.ForeignKey(
                        name: "FK_PlacementAssessmentSkillConfigs_LanguageSkills_LanguageSkil~",
                        column: x => x.LanguageSkillId,
                        principalTable: "LanguageSkills",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PlacementAssessmentSkillConfigs_PlacementAssessmentConfigs_~",
                        column: x => x.PlacementAssessmentConfigId,
                        principalTable: "PlacementAssessmentConfigs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "PlacementAssessmentConfigs",
                columns: new[] { "Id", "CertificateLevelId", "CreatedBy", "CreatedDate", "IsActive", "IsDeleted", "MinSkillsForRadarChart", "ModifiedBy", "ModifiedDate", "TimeLimitMinutes" },
                values: new object[] { 1, null, null, new DateTime(2026, 12, 13, 0, 0, 0, 0, DateTimeKind.Utc), true, false, 3, null, null, 30 });

            migrationBuilder.InsertData(
                table: "PlacementAssessmentSkillConfigs",
                columns: new[] { "Id", "AssessmentOrder", "ChartDisplayOrder", "CreatedBy", "CreatedDate", "IncludeInAssessment", "IsDeleted", "IsOptional", "LanguageSkillId", "MinimumQuestionsRequired", "ModifiedBy", "ModifiedDate", "PassageCount", "PlacementAssessmentConfigId", "QuestionCount", "QuestionsPerPassage", "ShowAsZeroWhenMissing", "ShowOnResultChart" },
                values: new object[,]
                {
                    { 1, 1, 1, null, new DateTime(2026, 12, 13, 0, 0, 0, 0, DateTimeKind.Utc), true, false, false, 1, 3, null, null, null, 1, 10, null, false, true },
                    { 2, 2, 2, null, new DateTime(2026, 12, 13, 0, 0, 0, 0, DateTimeKind.Utc), true, false, true, 2, 3, null, null, null, 1, 6, null, true, true },
                    { 3, 3, 3, null, new DateTime(2026, 12, 13, 0, 0, 0, 0, DateTimeKind.Utc), true, false, false, 3, 3, null, null, null, 1, 10, null, false, true },
                    { 4, 4, 4, null, new DateTime(2026, 12, 13, 0, 0, 0, 0, DateTimeKind.Utc), true, false, false, 5, 3, null, null, 2, 1, 6, 3, false, true },
                    { 5, 5, 5, null, new DateTime(2026, 12, 13, 0, 0, 0, 0, DateTimeKind.Utc), true, false, false, 4, 3, null, null, null, 1, 6, null, false, true }
                });

            migrationBuilder.CreateIndex(
                name: "UX_PlacementAssessmentConfigs_Default_Active",
                table: "PlacementAssessmentConfigs",
                column: "IsDeleted",
                unique: true,
                filter: "\"CertificateLevelId\" IS NULL AND \"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "UX_PlacementAssessmentConfigs_Level_Active",
                table: "PlacementAssessmentConfigs",
                column: "CertificateLevelId",
                unique: true,
                filter: "\"CertificateLevelId\" IS NOT NULL AND \"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_PlacementAssessmentSkillConfigs_LanguageSkillId",
                table: "PlacementAssessmentSkillConfigs",
                column: "LanguageSkillId");

            migrationBuilder.CreateIndex(
                name: "UX_PlacementAssessmentSkillConfigs_Config_Skill_Active",
                table: "PlacementAssessmentSkillConfigs",
                columns: new[] { "PlacementAssessmentConfigId", "LanguageSkillId" },
                unique: true,
                filter: "\"IsDeleted\" = false");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlacementAssessmentSkillConfigs");

            migrationBuilder.DropTable(
                name: "PlacementAssessmentConfigs");
        }
    }
}
