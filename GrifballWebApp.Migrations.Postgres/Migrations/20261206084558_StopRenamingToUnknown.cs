using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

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
                XboxUserID = table.Column<long>(type: "bigint", nullable: false),
                CheckedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                NoLongerResolves = table.Column<bool>(type: "boolean", nullable: false)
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
            CREATE TEMP TABLE IF NOT EXISTS "_UnknownGamertags" ("XboxUserID" bigint PRIMARY KEY, "HistoryID" integer NULL, "Gamertag" text NULL);
            DELETE FROM "_UnknownGamertags";

            INSERT INTO "_UnknownGamertags" ("XboxUserID", "HistoryID", "Gamertag")
            SELECT u."XboxUserID", h."XboxGamertagHistoryID", h."Gamertag"
            FROM "Xbox"."XboxUsers" u
            LEFT JOIN LATERAL (
                SELECT x."XboxGamertagHistoryID", x."Gamertag"
                FROM "Xbox"."PastGamertags" x
                WHERE x."XboxUserID" = u."XboxUserID" AND x."NormalizedGamertag" <> 'UNKNOWN'
                ORDER BY x."LastSeen" DESC NULLS LAST, x."XboxGamertagHistoryID" DESC
                LIMIT 1
            ) h ON true
            WHERE UPPER(BTRIM(u."Gamertag")) = 'UNKNOWN';

            UPDATE "Xbox"."XboxUsers" u
            SET "Gamertag" = (SELECT t."Gamertag" FROM "_UnknownGamertags" t WHERE t."XboxUserID" = u."XboxUserID")
            WHERE u."XboxUserID" IN (SELECT "XboxUserID" FROM "_UnknownGamertags" WHERE "HistoryID" IS NOT NULL);

            DELETE FROM "Xbox"."PastGamertags"
            WHERE "Source" = 1 AND "XboxGamertagHistoryID" IN (SELECT "HistoryID" FROM "_UnknownGamertags" WHERE "HistoryID" IS NOT NULL);

            DELETE FROM "Xbox"."PastGamertags" WHERE "Source" = 1 AND "NormalizedGamertag" = 'UNKNOWN';

            INSERT INTO "Xbox"."XboxUserGamertagChecks" ("XboxUserID", "CheckedAt", "NoLongerResolves")
            SELECT t."XboxUserID", NOW(), true FROM "_UnknownGamertags" t
            WHERE NOT EXISTS (SELECT 1 FROM "Xbox"."XboxUserGamertagChecks" c WHERE c."XboxUserID" = t."XboxUserID");

            UPDATE "Xbox"."XboxUserGamertagChecks" SET "NoLongerResolves" = true WHERE "XboxUserID" IN (SELECT "XboxUserID" FROM "_UnknownGamertags");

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
