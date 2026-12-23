using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261223075946_ModeInfos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ModeInfos",
            schema: "Infinite",
            columns: table => new
            {
                ModeAssetID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ModeVersionID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                Author = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                LatestVersionID = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CheckedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                RetryAfter = table.Column<DateTime>(type: "datetime2", nullable: true),
                Error = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ModeInfos", x => new { x.ModeAssetID, x.ModeVersionID });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ModeInfos",
            schema: "Infinite");
    }
}
