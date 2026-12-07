using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <summary>Two new columns of the gamertag refresh's checks: whether Halo returns a server error for the account alone, and since
/// when. Nothing existing changes: every account starts without the error.</summary>
public partial class AddHaloErrorsToGamertagChecks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "HaloErrors",
            schema: "Xbox",
            table: "XboxUserGamertagChecks",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "HaloErrorsSince",
            schema: "Xbox",
            table: "XboxUserGamertagChecks",
            type: "datetime2",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "HaloErrors",
            schema: "Xbox",
            table: "XboxUserGamertagChecks");

        migrationBuilder.DropColumn(
            name: "HaloErrorsSince",
            schema: "Xbox",
            table: "XboxUserGamertagChecks");
    }
}
