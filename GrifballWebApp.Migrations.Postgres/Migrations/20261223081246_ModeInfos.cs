using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261223081246_ModeInfos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ModeInfos",
            schema: "Infinite",
            columns: table => new
            {
                ModeAssetID = table.Column<Guid>(type: "uuid", nullable: false),
                ModeVersionID = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true, collation: "case_insensitive"),
                Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true, collation: "case_insensitive"),
                Author = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true, collation: "case_insensitive"),
                LatestVersionID = table.Column<Guid>(type: "uuid", nullable: true),
                CheckedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                RetryAfter = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true, collation: "case_insensitive")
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
