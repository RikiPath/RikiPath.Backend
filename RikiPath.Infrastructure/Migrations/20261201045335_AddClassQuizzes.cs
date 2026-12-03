using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddClassQuizzes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClassQuizzes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CohortId = table.Column<int>(type: "integer", nullable: false),
                    MentorId = table.Column<int>(type: "integer", nullable: false),
                    CertificateLevelId = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TimeLimitMinutes = table.Column<int>(type: "integer", nullable: false),
                    DueAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SkillCodes = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    QuestionCount = table.Column<int>(type: "integer", nullable: false),
                    QuestionSnapshotJson = table.Column<string>(type: "text", nullable: false),
                    StructureKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassQuizzes", x => x.Id);
                    table.CheckConstraint("CK_ClassQuiz_QuestionCount", "\"QuestionCount\" BETWEEN 1 AND 200");
                    table.CheckConstraint("CK_ClassQuiz_Status", "\"Status\" IN ('Published','Cancelled')");
                    table.CheckConstraint("CK_ClassQuiz_TimeLimit", "\"TimeLimitMinutes\" BETWEEN 1 AND 240");
                    table.ForeignKey(
                        name: "FK_ClassQuizzes_CertificateLevels_CertificateLevelId",
                        column: x => x.CertificateLevelId,
                        principalTable: "CertificateLevels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassQuizzes_StudyCohorts_CohortId",
                        column: x => x.CohortId,
                        principalTable: "StudyCohorts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassQuizzes_Users_MentorId",
                        column: x => x.MentorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClassQuizAssignments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    QuizId = table.Column<int>(type: "integer", nullable: false),
                    LearnerId = table.Column<int>(type: "integer", nullable: false),
                    EnrollmentId = table.Column<int>(type: "integer", nullable: false),
                    AttemptId = table.Column<int>(type: "integer", nullable: true),
                    AssignedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassQuizAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClassQuizAssignments_ClassQuizzes_QuizId",
                        column: x => x.QuizId,
                        principalTable: "ClassQuizzes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClassQuizAssignments_MockTestAttempts_AttemptId",
                        column: x => x.AttemptId,
                        principalTable: "MockTestAttempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassQuizAssignments_StudyCourses_EnrollmentId",
                        column: x => x.EnrollmentId,
                        principalTable: "StudyCourses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClassQuizAssignments_Users_LearnerId",
                        column: x => x.LearnerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClassQuizAssignments_AttemptId",
                table: "ClassQuizAssignments",
                column: "AttemptId",
                unique: true,
                filter: "\"AttemptId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ClassQuizAssignments_EnrollmentId",
                table: "ClassQuizAssignments",
                column: "EnrollmentId");

            migrationBuilder.CreateIndex(
                name: "IX_ClassQuizAssignments_LearnerId_EnrollmentId",
                table: "ClassQuizAssignments",
                columns: new[] { "LearnerId", "EnrollmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassQuizAssignments_QuizId_LearnerId",
                table: "ClassQuizAssignments",
                columns: new[] { "QuizId", "LearnerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClassQuizzes_CertificateLevelId",
                table: "ClassQuizzes",
                column: "CertificateLevelId");

            migrationBuilder.CreateIndex(
                name: "IX_ClassQuizzes_CohortId_IsDeleted_DueAtUtc",
                table: "ClassQuizzes",
                columns: new[] { "CohortId", "IsDeleted", "DueAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassQuizzes_MentorId",
                table: "ClassQuizzes",
                column: "MentorId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClassQuizAssignments");

            migrationBuilder.DropTable(
                name: "ClassQuizzes");
        }
    }
}
