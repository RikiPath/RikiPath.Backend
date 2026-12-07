using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMockTestSectionScores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE "MockTestSections"
                    ADD COLUMN IF NOT EXISTS "MaxScore" double precision NOT NULL DEFAULT 60.0;
                ALTER TABLE "MockTestSections"
                    ALTER COLUMN "MaxScore" SET DEFAULT 60.0;
                UPDATE "MockTestSections"
                    SET "MaxScore" = 60.0
                    WHERE "MaxScore" <= 0.0;
                ALTER TABLE "MockTestSections"
                    ADD COLUMN IF NOT EXISTS "PassingScore" double precision NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE "MockTestSections" DROP COLUMN IF EXISTS "MaxScore";
                ALTER TABLE "MockTestSections" DROP COLUMN IF EXISTS "PassingScore";
                """);
        }
    }
}
