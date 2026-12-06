using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class AddXboxUserGamertagChecks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "XboxUserGamertagChecks",
            schema: "Xbox",
            columns: table => new
            {
                XboxUserID = table.Column<long>(type: "bigint", nullable: false),
                CheckedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_XboxUserGamertagChecks", x => x.XboxUserID);
                table.ForeignKey(
                    name: "FK_XboxUserGamertagChecks_XboxUsers_XboxUserID",
                    column: x => x.XboxUserID,
                    principalSchema: "Xbox",
                    principalTable: "XboxUsers",
                    principalColumn: "XboxUserID",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "XboxUserGamertagChecks",
            schema: "Xbox");
    }
}
