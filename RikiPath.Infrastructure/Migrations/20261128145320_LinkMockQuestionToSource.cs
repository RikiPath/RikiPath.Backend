using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LinkMockQuestionToSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "PracticeTestSectionId",
                table: "MockQuestions",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "SourceQuestionId",
                table: "MockQuestions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MockQuestions_SourceQuestionId",
                table: "MockQuestions",
                column: "SourceQuestionId");

            migrationBuilder.AddForeignKey(
                name: "FK_MockQuestions_MockQuestions_SourceQuestionId",
                table: "MockQuestions",
                column: "SourceQuestionId",
                principalTable: "MockQuestions",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MockQuestions_MockQuestions_SourceQuestionId",
                table: "MockQuestions");

            migrationBuilder.DropIndex(
                name: "IX_MockQuestions_SourceQuestionId",
                table: "MockQuestions");

            migrationBuilder.DropColumn(
                name: "SourceQuestionId",
                table: "MockQuestions");

            migrationBuilder.AlterColumn<int>(
                name: "PracticeTestSectionId",
                table: "MockQuestions",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
