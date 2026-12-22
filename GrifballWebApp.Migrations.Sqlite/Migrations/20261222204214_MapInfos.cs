using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261222204214_MapInfos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MapInfos",
            schema: "Infinite",
            columns: table => new
            {
                MapAssetID = table.Column<Guid>(type: "TEXT", nullable: false),
                MapVersionID = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true, collation: "NOCASE"),
                Description = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true, collation: "NOCASE"),
                Author = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true, collation: "NOCASE"),
                LatestVersionID = table.Column<Guid>(type: "TEXT", nullable: true),
                CheckedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                RetryAfter = table.Column<DateTime>(type: "TEXT", nullable: true),
                Error = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true, collation: "NOCASE")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MapInfos", x => new { x.MapAssetID, x.MapVersionID });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MapInfos",
            schema: "Infinite");
    }
}
