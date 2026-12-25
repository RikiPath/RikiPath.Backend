using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPreparationMaterialPacks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PreparationMaterialPackId",
                table: "StudyCohorts",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PreparationMaterialPacks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Title = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    Level = table.Column<string>(type: "text", nullable: false),
                    SkillFocus = table.Column<string>(type: "text", nullable: false),
                    FileKey = table.Column<Guid>(type: "uuid", nullable: false),
                    ObjectPath = table.Column<string>(type: "text", nullable: false),
                    FileName = table.Column<string>(type: "text", nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    IsDefaultForTrack = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PreparationMaterialPacks", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StudyCohorts_PreparationMaterialPackId",
                table: "StudyCohorts",
                column: "PreparationMaterialPackId");

            migrationBuilder.AddForeignKey(
                name: "FK_StudyCohorts_PreparationMaterialPacks_PreparationMaterialPa~",
                table: "StudyCohorts",
                column: "PreparationMaterialPackId",
                principalTable: "PreparationMaterialPacks",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StudyCohorts_PreparationMaterialPacks_PreparationMaterialPa~",
                table: "StudyCohorts");

            migrationBuilder.DropTable(
                name: "PreparationMaterialPacks");

            migrationBuilder.DropIndex(
                name: "IX_StudyCohorts_PreparationMaterialPackId",
                table: "StudyCohorts");

            migrationBuilder.DropColumn(
                name: "PreparationMaterialPackId",
                table: "StudyCohorts");
        }
    }
}
