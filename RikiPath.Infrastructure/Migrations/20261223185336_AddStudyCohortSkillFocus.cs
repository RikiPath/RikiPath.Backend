using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStudyCohortSkillFocus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SkillFocus",
                table: "StudyCohorts",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "JLPT");

            migrationBuilder.AddCheckConstraint(
                name: "CK_StudyCohort_SkillFocus",
                table: "StudyCohorts",
                sql: "\"SkillFocus\" IN ('JLPT', 'Speaking', 'Writing', 'SpeakingWriting')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_StudyCohort_SkillFocus",
                table: "StudyCohorts");

            migrationBuilder.DropColumn(
                name: "SkillFocus",
                table: "StudyCohorts");
        }
    }
}
