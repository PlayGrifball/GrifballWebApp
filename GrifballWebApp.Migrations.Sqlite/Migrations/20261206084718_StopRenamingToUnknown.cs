using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class StopRenamingToUnknown : Migration
{
    /// <summary>The weekly gamertag refresh once took Halo's "Unknown" (what it says for an account it cannot resolve) for a
    /// rename. Each account now called that gets back the gamertag it last had: the history row seen last (any source, never one
    /// named Unknown, ties by id), deleted when the rename created it (a detected rename); with none to restore it is left as it is.
    /// Every account called Unknown is marked as no longer resolving, and the detected renames to Unknown are removed from
    /// the history. Does nothing without such accounts, and nothing the second time.</summary>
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
            CREATE TEMP TABLE IF NOT EXISTS "_UnknownGamertags" ("XboxUserID" INTEGER PRIMARY KEY, "HistoryID" INTEGER NULL, "Gamertag" TEXT NULL);
            DELETE FROM "_UnknownGamertags";

            INSERT INTO "_UnknownGamertags" ("XboxUserID", "HistoryID")
            SELECT u."XboxUserID", (
                SELECT x."XboxGamertagHistoryID"
                FROM "PastGamertags" x
                WHERE x."XboxUserID" = u."XboxUserID" AND x."NormalizedGamertag" <> 'UNKNOWN'
                ORDER BY CASE WHEN x."LastSeen" IS NULL THEN 1 ELSE 0 END, x."LastSeen" DESC, x."XboxGamertagHistoryID" DESC
                LIMIT 1
            )
            FROM "XboxUsers" u
            WHERE UPPER(TRIM(u."Gamertag")) = 'UNKNOWN';

            UPDATE "_UnknownGamertags"
            SET "Gamertag" = (SELECT h."Gamertag" FROM "PastGamertags" h WHERE h."XboxGamertagHistoryID" = "_UnknownGamertags"."HistoryID")
            WHERE "HistoryID" IS NOT NULL;

            UPDATE "XboxUsers"
            SET "Gamertag" = (SELECT t."Gamertag" FROM "_UnknownGamertags" t WHERE t."XboxUserID" = "XboxUsers"."XboxUserID")
            WHERE "XboxUserID" IN (SELECT "XboxUserID" FROM "_UnknownGamertags" WHERE "HistoryID" IS NOT NULL);

            DELETE FROM "PastGamertags"
            WHERE "Source" = 1 AND "XboxGamertagHistoryID" IN (SELECT "HistoryID" FROM "_UnknownGamertags" WHERE "HistoryID" IS NOT NULL);

            DELETE FROM "PastGamertags" WHERE "Source" = 1 AND "NormalizedGamertag" = 'UNKNOWN';

            INSERT INTO "XboxUserGamertagChecks" ("XboxUserID", "CheckedAt", "NoLongerResolves")
            SELECT t."XboxUserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'), 1 FROM "_UnknownGamertags" t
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
