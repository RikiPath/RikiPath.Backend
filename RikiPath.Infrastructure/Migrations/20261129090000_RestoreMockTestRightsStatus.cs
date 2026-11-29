using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261129090000_RestoreMockTestRightsStatus")]
public partial class RestoreMockTestRightsStatus : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Older databases may have lost this column in an already-applied migration.
        migrationBuilder.Sql("""
            ALTER TABLE "MockTests"
            ADD COLUMN IF NOT EXISTS "RightsStatus" character varying(100);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The column existed before this repair on databases with the correct schema.
    }
}
