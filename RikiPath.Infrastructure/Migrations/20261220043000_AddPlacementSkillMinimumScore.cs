using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPlacementSkillMinimumScore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "MinimumScorePercent",
                table: "PlacementAssessmentSkillConfigs",
                type: "double precision",
                nullable: false,
                defaultValue: 60d);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PlacementAssessmentSkillConfigs_MinimumScorePercent",
                table: "PlacementAssessmentSkillConfigs",
                sql: "\"MinimumScorePercent\" >= 0 AND \"MinimumScorePercent\" <= 100");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PlacementAssessmentSkillConfigs_MinimumScorePercent",
                table: "PlacementAssessmentSkillConfigs");

            migrationBuilder.DropColumn(
                name: "MinimumScorePercent",
                table: "PlacementAssessmentSkillConfigs");
        }
    }
}
