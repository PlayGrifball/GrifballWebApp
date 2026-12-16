using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261216100524_CourtModelRecipe : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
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
            name: "Recipe",
            schema: "Infinite",
            table: "MapCourtModels");
    }
}
