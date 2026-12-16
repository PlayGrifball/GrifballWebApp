using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261216004218_MatchReplayCourt : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Court",
            schema: "Infinite",
            table: "MatchReplays",
            type: "nvarchar(max)",
            maxLength: 16000,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_MatchReplays_MapAssetID_MapVersionID",
            schema: "Infinite",
            table: "MatchReplays",
            columns: new[] { "MapAssetID", "MapVersionID" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_MatchReplays_MapAssetID_MapVersionID",
            schema: "Infinite",
            table: "MatchReplays");

        migrationBuilder.DropColumn(
            name: "Court",
            schema: "Infinite",
            table: "MatchReplays");
    }
}
