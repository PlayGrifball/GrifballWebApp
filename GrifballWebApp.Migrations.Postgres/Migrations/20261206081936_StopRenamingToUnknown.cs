using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class StopRenamingToUnknown : Migration
{
    /// <summary>The weekly gamertag refresh once took Halo's "Unknown" (what it says for an account it cannot resolve) for a
    /// rename. Each account now called that, with a detected rename in its history, gets the gamertag of the latest such
    /// row back, and that row goes. Does nothing without such accounts, and nothing the second time.</summary>
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TEMP TABLE IF NOT EXISTS "_UnknownGamertags" ("XboxUserID" bigint PRIMARY KEY, "HistoryID" integer NOT NULL, "Gamertag" text NOT NULL);
            DELETE FROM "_UnknownGamertags";

            INSERT INTO "_UnknownGamertags" ("XboxUserID", "HistoryID", "Gamertag")
            SELECT u."XboxUserID", h."XboxGamertagHistoryID", h."Gamertag"
            FROM "Xbox"."XboxUsers" u
            JOIN "Xbox"."PastGamertags" h ON h."XboxUserID" = u."XboxUserID"
            WHERE UPPER(BTRIM(u."Gamertag")) = 'UNKNOWN'
              AND h."Source" = 1
              AND h."XboxGamertagHistoryID" = (
                  SELECT MAX(x."XboxGamertagHistoryID") FROM "Xbox"."PastGamertags" x WHERE x."XboxUserID" = u."XboxUserID" AND x."Source" = 1
              );

            UPDATE "Xbox"."XboxUsers" u
            SET "Gamertag" = (SELECT t."Gamertag" FROM "_UnknownGamertags" t WHERE t."XboxUserID" = u."XboxUserID")
            WHERE u."XboxUserID" IN (SELECT "XboxUserID" FROM "_UnknownGamertags");

            DELETE FROM "Xbox"."PastGamertags" WHERE "XboxGamertagHistoryID" IN (SELECT "HistoryID" FROM "_UnknownGamertags");

            DROP TABLE "_UnknownGamertags";
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The gamertags put back are not renamed to "Unknown" again on downgrade.
    }
}
