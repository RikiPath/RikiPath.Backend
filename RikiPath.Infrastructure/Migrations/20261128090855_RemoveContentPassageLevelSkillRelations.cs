using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RemoveContentPassageLevelSkillRelations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ContentPassages_CertificateLevels_CertificateLevelId",
                table: "ContentPassages");

            migrationBuilder.DropForeignKey(
                name: "FK_ContentPassages_LanguageSkills_LanguageSkillId",
                table: "ContentPassages");

            migrationBuilder.DropIndex(
                name: "IX_ContentPassages_CertificateLevelId_LanguageSkillId_PublishS~",
                table: "ContentPassages");

            migrationBuilder.DropIndex(
                name: "IX_ContentPassages_LanguageSkillId",
                table: "ContentPassages");

            migrationBuilder.DropColumn(
                name: "CertificateLevelId",
                table: "ContentPassages");

            migrationBuilder.DropColumn(
                name: "LanguageSkillId",
                table: "ContentPassages");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CertificateLevelId",
                table: "ContentPassages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "LanguageSkillId",
                table: "ContentPassages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_ContentPassages_CertificateLevelId_LanguageSkillId_PublishS~",
                table: "ContentPassages",
                columns: new[] { "CertificateLevelId", "LanguageSkillId", "PublishStatus" });

            migrationBuilder.CreateIndex(
                name: "IX_ContentPassages_LanguageSkillId",
                table: "ContentPassages",
                column: "LanguageSkillId");

            migrationBuilder.AddForeignKey(
                name: "FK_ContentPassages_CertificateLevels_CertificateLevelId",
                table: "ContentPassages",
                column: "CertificateLevelId",
                principalTable: "CertificateLevels",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ContentPassages_LanguageSkills_LanguageSkillId",
                table: "ContentPassages",
                column: "LanguageSkillId",
                principalTable: "LanguageSkills",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
