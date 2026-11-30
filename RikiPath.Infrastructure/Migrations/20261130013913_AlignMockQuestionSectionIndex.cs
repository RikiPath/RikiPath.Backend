using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AlignMockQuestionSectionIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MockQuestions_PracticeTestSectionId",
                table: "MockQuestions");

            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_PracticeTestSectionId_IsArchivedVersion",
                table: "MockQuestions",
                columns: new[] { "PracticeTestSectionId", "IsArchivedVersion" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MockQuestions_PracticeTestSectionId_IsArchivedVersion",
                table: "MockQuestions");

            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_PracticeTestSectionId",
                table: "MockQuestions",
                column: "PracticeTestSectionId");
        }
    }
}
