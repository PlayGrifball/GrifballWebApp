using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261221083449_KeepMapFiles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MapFiles",
            schema: "Infinite",
            columns: table => new
            {
                MapAssetID = table.Column<Guid>(type: "uuid", nullable: false),
                MapVersionID = table.Column<Guid>(type: "uuid", nullable: false),
                Content = table.Column<byte[]>(type: "bytea", nullable: false),
                KeptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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
