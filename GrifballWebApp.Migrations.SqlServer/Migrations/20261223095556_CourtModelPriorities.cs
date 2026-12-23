using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261223095556_CourtModelPriorities : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MapCourtModelPriorities",
            schema: "Infinite",
            columns: table => new
            {
                MapAssetID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MapVersionID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                AskedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MapCourtModelPriorities", x => new { x.MapAssetID, x.MapVersionID });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MapCourtModelPriorities",
            schema: "Infinite");
    }
}
