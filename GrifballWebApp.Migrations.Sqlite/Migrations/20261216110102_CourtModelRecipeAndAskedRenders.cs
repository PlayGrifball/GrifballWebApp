using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261216110102_CourtModelRecipeAndAskedRenders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Asked",
            schema: "Xbox",
            table: "UserSpartanRenders",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "Recipe",
            schema: "Infinite",
            table: "MapCourtModels",
            type: "TEXT",
            maxLength: 100,
            nullable: false,
            defaultValue: "",
            collation: "NOCASE");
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
