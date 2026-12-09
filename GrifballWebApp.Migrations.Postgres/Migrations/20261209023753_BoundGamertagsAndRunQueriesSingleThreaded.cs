using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261209023753_BoundGamertagsAndRunQueriesSingleThreaded : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Gamertag",
            schema: "Xbox",
            table: "XboxUsersHistory",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true,
            collation: "case_insensitive",
            oldClrType: typeof(string),
            oldType: "text",
            oldNullable: true,
            oldCollation: "case_insensitive");

        migrationBuilder.AlterColumn<string>(
            name: "Gamertag",
            schema: "Xbox",
            table: "XboxUsers",
            type: "character varying(100)",
            maxLength: 100,
            nullable: false,
            collation: "case_insensitive",
            oldClrType: typeof(string),
            oldType: "text",
            oldCollation: "case_insensitive");

        migrationBuilder.AlterColumn<string>(
            name: "Gamertag",
            schema: "Recorded",
            table: "GameParticipantsHistory",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true,
            collation: "case_insensitive",
            oldClrType: typeof(string),
            oldType: "text",
            oldNullable: true,
            oldCollation: "case_insensitive");

        migrationBuilder.AlterColumn<string>(
            name: "Gamertag",
            schema: "Recorded",
            table: "GameParticipants",
            type: "character varying(100)",
            maxLength: 100,
            nullable: false,
            collation: "case_insensitive",
            oldClrType: typeof(string),
            oldType: "text",
            oldCollation: "case_insensitive");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Gamertag",
            schema: "Xbox",
            table: "XboxUsersHistory",
            type: "text",
            nullable: true,
            collation: "case_insensitive",
            oldClrType: typeof(string),
            oldType: "character varying(100)",
            oldMaxLength: 100,
            oldNullable: true,
            oldCollation: "case_insensitive");

        migrationBuilder.AlterColumn<string>(
            name: "Gamertag",
            schema: "Xbox",
            table: "XboxUsers",
            type: "text",
            nullable: false,
            collation: "case_insensitive",
            oldClrType: typeof(string),
            oldType: "character varying(100)",
            oldMaxLength: 100,
            oldCollation: "case_insensitive");

        migrationBuilder.AlterColumn<string>(
            name: "Gamertag",
            schema: "Recorded",
            table: "GameParticipantsHistory",
            type: "text",
            nullable: true,
            collation: "case_insensitive",
            oldClrType: typeof(string),
            oldType: "character varying(100)",
            oldMaxLength: 100,
            oldNullable: true,
            oldCollation: "case_insensitive");

        migrationBuilder.AlterColumn<string>(
            name: "Gamertag",
            schema: "Recorded",
            table: "GameParticipants",
            type: "text",
            nullable: false,
            collation: "case_insensitive",
            oldClrType: typeof(string),
            oldType: "character varying(100)",
            oldMaxLength: 100,
            oldCollation: "case_insensitive");
    }
}
