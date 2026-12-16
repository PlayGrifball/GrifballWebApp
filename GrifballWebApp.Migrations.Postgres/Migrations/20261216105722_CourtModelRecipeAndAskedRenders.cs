using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261216105722_CourtModelRecipeAndAskedRenders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Asked",
            schema: "Xbox",
            table: "UserSpartanRenders",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "Recipe",
            schema: "Infinite",
            table: "MapCourtModels",
            type: "character varying(100)",
            maxLength: 100,
            nullable: false,
            defaultValue: "",
            collation: "case_insensitive");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Asked",
            schema: "Xbox",
            table: "UserSpartanRenders");

        migrationBuilder.DropColumn(
            name: "Recipe",
            schema: "Infinite",
            table: "MapCourtModels");
    }
}
