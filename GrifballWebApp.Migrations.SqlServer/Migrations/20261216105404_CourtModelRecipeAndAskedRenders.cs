using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261216105404_CourtModelRecipeAndAskedRenders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Asked",
            schema: "Xbox",
            table: "UserSpartanRenders",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "Recipe",
            schema: "Infinite",
            table: "MapCourtModels",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: false,
            defaultValue: "");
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
