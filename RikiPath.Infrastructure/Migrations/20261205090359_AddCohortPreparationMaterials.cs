using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace RikiPath.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCohortPreparationMaterials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "MaxScore",
                table: "MockTestSections",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<double>(
                name: "PassingScore",
                table: "MockTestSections",
                type: "double precision",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StudyCohortPreparationMaterials",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CohortId = table.Column<int>(type: "integer", nullable: false),
                    FileKey = table.Column<Guid>(type: "uuid", nullable: false),
                    StorageReference = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    ObjectPath = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    UploadedByUserId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudyCohortPreparationMaterials", x => x.Id);
                    table.CheckConstraint("CK_StudyCohortPreparationMaterial_Size", "\"SizeBytes\" > 0 AND \"SizeBytes\" <= 104857600");
                    table.CheckConstraint("CK_StudyCohortPreparationMaterial_SortOrder", "\"SortOrder\" >= 0");
                    table.ForeignKey(
                        name: "FK_StudyCohortPreparationMaterials_StudyCohorts_CohortId",
                        column: x => x.CohortId,
                        principalTable: "StudyCohorts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StudyCohortPreparationMaterials_CohortId_SortOrder_Id",
                table: "StudyCohortPreparationMaterials",
                columns: new[] { "CohortId", "SortOrder", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_StudyCohortPreparationMaterials_FileKey",
                table: "StudyCohortPreparationMaterials",
                column: "FileKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StudyCohortPreparationMaterials");

            migrationBuilder.DropColumn(
                name: "MaxScore",
                table: "MockTestSections");

            migrationBuilder.DropColumn(
                name: "PassingScore",
                table: "MockTestSections");
        }
    }
}
