using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OptimizeLifecycleWorkerIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_StudyCourses_Pending_ExpiresAt_Id",
                table: "StudyCourses",
                columns: new[] { "PaymentExpiresAt", "Id" },
                filter: "\"PaymentStatus\" = 'Pending' AND \"PaymentExpiresAt\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StudyCohorts_Published_OpenDeadline",
                table: "StudyCohorts",
                columns: new[] { "EnrollmentClosesAtUtc", "StartsAt", "Id" },
                filter: "\"Status\" = 'Published' AND \"EnrollmentClosedAtUtc\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StudyCourses_Pending_ExpiresAt_Id",
                table: "StudyCourses");

            migrationBuilder.DropIndex(
                name: "IX_StudyCohorts_Published_OpenDeadline",
                table: "StudyCohorts");
        }
    }
}
