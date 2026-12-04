using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPracticePassagesAndQuestionPoints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ContentPassageId",
                table: "PracticeQuestions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Points",
                table: "PracticeQuestions",
                type: "double precision",
                nullable: false,
                defaultValue: 1.0);

            migrationBuilder.AlterColumn<double>(
                name: "PassingScorePercent",
                table: "PracticeExercises",
                type: "double precision",
                nullable: false,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldDefaultValue: 70.0);

            migrationBuilder.AddColumn<int>(
                name: "PracticeExerciseId",
                table: "ContentPassages",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PracticeQuestions_ContentPassageId",
                table: "PracticeQuestions",
                column: "ContentPassageId");

            migrationBuilder.CreateIndex(
                name: "IX_ContentPassages_PracticeExerciseId",
                table: "ContentPassages",
                column: "PracticeExerciseId");

            migrationBuilder.AddForeignKey(
                name: "FK_ContentPassages_PracticeExercises_PracticeExerciseId",
                table: "ContentPassages",
                column: "PracticeExerciseId",
                principalTable: "PracticeExercises",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PracticeQuestions_ContentPassages_ContentPassageId",
                table: "PracticeQuestions",
                column: "ContentPassageId",
                principalTable: "ContentPassages",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ContentPassages_PracticeExercises_PracticeExerciseId",
                table: "ContentPassages");

            migrationBuilder.DropForeignKey(
                name: "FK_PracticeQuestions_ContentPassages_ContentPassageId",
                table: "PracticeQuestions");

            migrationBuilder.DropIndex(
                name: "IX_PracticeQuestions_ContentPassageId",
                table: "PracticeQuestions");

            migrationBuilder.DropIndex(
                name: "IX_ContentPassages_PracticeExerciseId",
                table: "ContentPassages");

            migrationBuilder.DropColumn(
                name: "ContentPassageId",
                table: "PracticeQuestions");

            migrationBuilder.DropColumn(
                name: "Points",
                table: "PracticeQuestions");

            migrationBuilder.DropColumn(
                name: "PracticeExerciseId",
                table: "ContentPassages");

            migrationBuilder.AlterColumn<double>(
                name: "PassingScorePercent",
                table: "PracticeExercises",
                type: "double precision",
                nullable: false,
                defaultValue: 70.0,
                oldClrType: typeof(double),
                oldType: "double precision");
        }
    }
}
