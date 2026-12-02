using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRetakeSupportPolicyThresholds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "RemediationAttendanceThresholdPercent",
                table: "MentorGroupPolicies",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 90m);

            migrationBuilder.AddColumn<bool>(
                name: "RetakeSupportEnabled",
                table: "MentorGroupPolicies",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.UpdateData(
                table: "MentorGroupPolicies",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "RemediationAttendanceThresholdPercent", "RetakeSupportEnabled" },
                values: new object[] { 90m, true });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MentorGroupPolicy_RemediationAttendance",
                table: "MentorGroupPolicies",
                sql: "\"RemediationAttendanceThresholdPercent\" > 0 AND \"RemediationAttendanceThresholdPercent\" <= 100");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MentorGroupPolicy_RemediationAttendance",
                table: "MentorGroupPolicies");

            migrationBuilder.DropColumn(
                name: "RemediationAttendanceThresholdPercent",
                table: "MentorGroupPolicies");

            migrationBuilder.DropColumn(
                name: "RetakeSupportEnabled",
                table: "MentorGroupPolicies");
        }
    }
}
