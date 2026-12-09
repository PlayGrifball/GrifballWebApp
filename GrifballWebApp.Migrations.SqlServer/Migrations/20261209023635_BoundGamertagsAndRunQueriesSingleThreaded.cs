using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261209023635_BoundGamertagsAndRunQueriesSingleThreaded : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Gamertag",
            schema: "Xbox",
            table: "XboxUsers",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(max)");

        migrationBuilder.AlterColumn<string>(
            name: "Gamertag",
            schema: "Recorded",
            table: "GameParticipants",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(max)");

        // SQL Server sees every core of its node whatever its CPU limit: a parallel plan on a one-CPU container is
        // throttled and reserves memory per thread (the season stats: 189 MB and 3.4 s, against 63 MB and 0.3 s)
        migrationBuilder.Sql("ALTER DATABASE SCOPED CONFIGURATION SET MAXDOP = 1;", suppressTransaction: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER DATABASE SCOPED CONFIGURATION SET MAXDOP = 0;", suppressTransaction: true);

        migrationBuilder.AlterColumn<string>(
            name: "Gamertag",
            schema: "Xbox",
            table: "XboxUsers",
            type: "nvarchar(max)",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(100)",
            oldMaxLength: 100);

        migrationBuilder.AlterColumn<string>(
            name: "Gamertag",
            schema: "Recorded",
            table: "GameParticipants",
            type: "nvarchar(max)",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(100)",
            oldMaxLength: 100);
    }
}
