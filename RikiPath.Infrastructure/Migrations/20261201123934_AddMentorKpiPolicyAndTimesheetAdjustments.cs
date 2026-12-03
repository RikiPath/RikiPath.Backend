using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMentorKpiPolicyAndTimesheetAdjustments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MentorKpiPolicies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    EffectiveFromMonth = table.Column<DateOnly>(type: "date", nullable: false),
                    MinimumPresencePercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    TeachingCompletionTargetPercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    HomeworkMinimumCount = table.Column<int>(type: "integer", nullable: false),
                    HomeworkPerSessionCount = table.Column<int>(type: "integer", nullable: false),
                    GradingCompletionTargetPercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    ResponseSlaHours = table.Column<int>(type: "integer", nullable: false),
                    OnTimeResponseTargetPercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    AverageRatingTarget = table.Column<decimal>(type: "numeric(3,2)", precision: 3, scale: 2, nullable: false),
                    PositiveReviewTargetPercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedByAdminId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeletedByAdminId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MentorKpiPolicies", x => x.Id);
                    table.CheckConstraint("CK_MentorKpiPolicy_Homework", "\"HomeworkMinimumCount\" >= 0 AND \"HomeworkPerSessionCount\" > 0");
                    table.CheckConstraint("CK_MentorKpiPolicy_Month", "EXTRACT(DAY FROM \"EffectiveFromMonth\") = 1");
                    table.CheckConstraint("CK_MentorKpiPolicy_Percents", "\"MinimumPresencePercent\" > 0 AND \"MinimumPresencePercent\" <= 100 AND \"TeachingCompletionTargetPercent\" > 0 AND \"TeachingCompletionTargetPercent\" <= 100 AND \"GradingCompletionTargetPercent\" > 0 AND \"GradingCompletionTargetPercent\" <= 100 AND \"OnTimeResponseTargetPercent\" > 0 AND \"OnTimeResponseTargetPercent\" <= 100 AND \"PositiveReviewTargetPercent\" > 0 AND \"PositiveReviewTargetPercent\" <= 100");
                    table.CheckConstraint("CK_MentorKpiPolicy_Rating", "\"AverageRatingTarget\" >= 1 AND \"AverageRatingTarget\" <= 5");
                    table.CheckConstraint("CK_MentorKpiPolicy_Sla", "\"ResponseSlaHours\" > 0");
                    table.ForeignKey(
                        name: "FK_MentorKpiPolicies_Users_CreatedByAdminId",
                        column: x => x.CreatedByAdminId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MentorTimesheetAdjustments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CohortSessionId = table.Column<int>(type: "integer", nullable: false),
                    MentorId = table.Column<int>(type: "integer", nullable: false),
                    PreviousStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    NewStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PreviousConfirmedMinutes = table.Column<int>(type: "integer", nullable: false),
                    NewConfirmedMinutes = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Evidence = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AdminId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MentorTimesheetAdjustments", x => x.Id);
                    table.CheckConstraint("CK_MentorTimesheetAdjustment_Minutes", "\"NewConfirmedMinutes\" >= 0 AND \"PreviousConfirmedMinutes\" >= 0");
                    table.CheckConstraint("CK_MentorTimesheetAdjustment_Status", "\"NewStatus\" IN ('Taught', 'Absent')");
                    table.ForeignKey(
                        name: "FK_MentorTimesheetAdjustments_StudyCohortSessions_CohortSessio~",
                        column: x => x.CohortSessionId,
                        principalTable: "StudyCohortSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "MentorKpiPolicies",
                columns: new[] { "Id", "AverageRatingTarget", "CreatedAtUtc", "CreatedByAdminId", "DeletedAtUtc", "DeletedByAdminId", "EffectiveFromMonth", "GradingCompletionTargetPercent", "HomeworkMinimumCount", "HomeworkPerSessionCount", "IsDeleted", "MinimumPresencePercent", "Note", "OnTimeResponseTargetPercent", "PositiveReviewTargetPercent", "ResponseSlaHours", "TeachingCompletionTargetPercent", "Version" },
                values: new object[] { 1, 4m, new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, null, null, new DateOnly(2026, 1, 1), 90m, 1, 2, false, 80m, "Phiên bản khởi tạo", 90m, 80m, 24, 90m, 1 });

            migrationBuilder.CreateIndex(
                name: "IX_MentorKpiPolicies_CreatedByAdminId",
                table: "MentorKpiPolicies",
                column: "CreatedByAdminId");

            migrationBuilder.CreateIndex(
                name: "IX_MentorKpiPolicies_EffectiveFromMonth",
                table: "MentorKpiPolicies",
                column: "EffectiveFromMonth",
                unique: true,
                filter: "\"IsDeleted\" = FALSE");

            migrationBuilder.CreateIndex(
                name: "IX_MentorKpiPolicies_Version",
                table: "MentorKpiPolicies",
                column: "Version",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MentorTimesheetAdjustments_CohortSessionId_CreatedAtUtc",
                table: "MentorTimesheetAdjustments",
                columns: new[] { "CohortSessionId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MentorTimesheetAdjustments_MentorId",
                table: "MentorTimesheetAdjustments",
                column: "MentorId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MentorKpiPolicies");

            migrationBuilder.DropTable(
                name: "MentorTimesheetAdjustments");
        }
    }
}
