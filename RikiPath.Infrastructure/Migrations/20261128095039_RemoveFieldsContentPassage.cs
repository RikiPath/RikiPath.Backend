using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RikiPath.Infrastructure.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261128095039_RemoveFieldsContentPassage")]
public partial class RemoveFieldsContentPassage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "AudioDurationSeconds", table: "ContentPassages");
        migrationBuilder.DropColumn(name: "RightsStatus", table: "ContentPassages");
        migrationBuilder.DropColumn(name: "SourceType", table: "ContentPassages");
        migrationBuilder.DropColumn(name: "Topic", table: "ContentPassages");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(name: "AudioDurationSeconds", table: "ContentPassages", type: "integer", nullable: true);
        migrationBuilder.AddColumn<string>(name: "RightsStatus", table: "ContentPassages", type: "character varying(100)", maxLength: 100, nullable: true);
        migrationBuilder.AddColumn<string>(name: "SourceType", table: "ContentPassages", type: "character varying(40)", maxLength: 40, nullable: false, defaultValue: "Manual");
        migrationBuilder.AddColumn<string>(name: "Topic", table: "ContentPassages", type: "character varying(200)", maxLength: 200, nullable: true);
    }
}
