using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261221083325_KeepMapFiles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MapFiles",
            schema: "Infinite",
            columns: table => new
            {
                MapAssetID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MapVersionID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                KeptAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MapFiles", x => new { x.MapAssetID, x.MapVersionID });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MapFiles",
            schema: "Infinite");
    }
}
