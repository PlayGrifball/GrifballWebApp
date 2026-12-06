using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class StopRenamingToUnknown : Migration
{
    /// <summary>The weekly gamertag refresh once took Halo's "Unknown" (what it says for an account it cannot resolve) for a
    /// rename. Each account now called that, with a detected rename in its history, gets the gamertag of the latest such
    /// row back, and that row goes. Does nothing without such accounts, and nothing the second time.</summary>
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "XboxUserGamertagChecks",
            schema: "Xbox",
            columns: table => new
            {
                XboxUserID = table.Column<long>(type: "INTEGER", nullable: false),
                CheckedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                NoLongerResolves = table.Column<bool>(type: "INTEGER", nullable: false)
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

        migrationBuilder.Sql("""
            CREATE TEMP TABLE IF NOT EXISTS "_UnknownGamertags" ("XboxUserID" INTEGER PRIMARY KEY, "HistoryID" INTEGER NOT NULL, "Gamertag" TEXT NOT NULL);
            DELETE FROM "_UnknownGamertags";

            INSERT INTO "_UnknownGamertags" ("XboxUserID", "HistoryID", "Gamertag")
            SELECT u."XboxUserID", h."XboxGamertagHistoryID", h."Gamertag"
            FROM "XboxUsers" u
            JOIN "PastGamertags" h ON h."XboxUserID" = u."XboxUserID"
            WHERE UPPER(TRIM(u."Gamertag")) = 'UNKNOWN'
              AND h."Source" = 1
              AND h."XboxGamertagHistoryID" = (
                  SELECT MAX(x."XboxGamertagHistoryID") FROM "PastGamertags" x WHERE x."XboxUserID" = u."XboxUserID" AND x."Source" = 1
              );

            UPDATE "XboxUsers"
            SET "Gamertag" = (SELECT t."Gamertag" FROM "_UnknownGamertags" t WHERE t."XboxUserID" = "XboxUsers"."XboxUserID")
            WHERE "XboxUserID" IN (SELECT "XboxUserID" FROM "_UnknownGamertags");

            DELETE FROM "PastGamertags" WHERE "XboxGamertagHistoryID" IN (SELECT "HistoryID" FROM "_UnknownGamertags");

            INSERT INTO "XboxUserGamertagChecks" ("XboxUserID", "CheckedAt", "NoLongerResolves")
            SELECT t."XboxUserID", strftime('%Y-%m-%d %H:%M:%f', 'now'), 1 FROM "_UnknownGamertags" t
            WHERE NOT EXISTS (SELECT 1 FROM "XboxUserGamertagChecks" c WHERE c."XboxUserID" = t."XboxUserID");

            UPDATE "XboxUserGamertagChecks" SET "NoLongerResolves" = 1 WHERE "XboxUserID" IN (SELECT "XboxUserID" FROM "_UnknownGamertags");

            DROP TABLE "_UnknownGamertags";
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "XboxUserGamertagChecks",
            schema: "Xbox");
    }
}
