using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddLateLeagueEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "MatchedPlayers_History_Update";
                DROP TRIGGER IF EXISTS "MatchedPlayers_History_Delete";
                """);

            migrationBuilder.AddColumn<int>(
                name: "MmrChange",
                schema: "Matchmaking",
                table: "MatchedPlayersHistory",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MmrChange",
                schema: "Matchmaking",
                table: "MatchedPlayers",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LateLeagueEvents",
                schema: "Matchmaking",
                columns: table => new
                {
                    LateLeagueEventID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false, collation: "NOCASE"),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true, collation: "NOCASE"),
                    StartsAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndsAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Metric = table.Column<int>(type: "INTEGER", nullable: false),
                    MinGames = table.Column<int>(type: "INTEGER", nullable: false),
                    MedalID = table.Column<long>(type: "INTEGER", nullable: true),
                    AnnouncedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                    PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')"),
                    CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LateLeagueEvents", x => x.LateLeagueEventID);
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_EndsAfterStart", "StartsAt < EndsAt");
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_MedalOnlyForMedalMetric", "(Metric = 8 AND MedalID IS NOT NULL) OR (Metric <> 8 AND MedalID IS NULL)");
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_MetricKnown", "Metric BETWEEN 1 AND 8");
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_MinGamesInRange", "MinGames BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_WinPercentNeedsMinGames", "Metric <> 2 OR MinGames >= 1");
                });

            migrationBuilder.CreateTable(
                name: "LateLeagueEventsHistory",
                schema: "Matchmaking",
                columns: table => new
                {
                    AnnouncedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true, collation: "NOCASE"),
                    EndsAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LateLeagueEventID = table.Column<int>(type: "INTEGER", nullable: true),
                    MedalID = table.Column<long>(type: "INTEGER", nullable: true),
                    Metric = table.Column<int>(type: "INTEGER", nullable: true),
                    MinGames = table.Column<int>(type: "INTEGER", nullable: true),
                    ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true, collation: "NOCASE"),
                    PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                    StartsAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                });

            migrationBuilder.CreateIndex(
                name: "IX_LateLeagueEvents_StartsAt",
                schema: "Matchmaking",
                table: "LateLeagueEvents",
                column: "StartsAt");

            migrationBuilder.CreateIndex(
                name: "IX_LateLeagueEventsHistory_LateLeagueEventID_PeriodEnd",
                schema: "Matchmaking",
                table: "LateLeagueEventsHistory",
                columns: new[] { "LateLeagueEventID", "PeriodEnd" });

            migrationBuilder.Sql("""
                CREATE TRIGGER "LateLeagueEvents_History_Update" AFTER UPDATE ON "LateLeagueEvents" FOR EACH ROW BEGIN
                    INSERT INTO "LateLeagueEventsHistory" ("AnnouncedAt", "CreatedAt", "CreatedByID", "Description", "EndsAt", "LateLeagueEventID", "MedalID", "Metric", "MinGames", "ModifiedAt", "ModifiedByID", "Name", "PeriodStart", "StartsAt", "PeriodEnd") VALUES (OLD."AnnouncedAt", OLD."CreatedAt", OLD."CreatedByID", OLD."Description", OLD."EndsAt", OLD."LateLeagueEventID", OLD."MedalID", OLD."Metric", OLD."MinGames", OLD."ModifiedAt", OLD."ModifiedByID", OLD."Name", OLD."PeriodStart", OLD."StartsAt", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "LateLeagueEvents" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "LateLeagueEvents_History_Delete" AFTER DELETE ON "LateLeagueEvents" FOR EACH ROW BEGIN
                    INSERT INTO "LateLeagueEventsHistory" ("AnnouncedAt", "CreatedAt", "CreatedByID", "Description", "EndsAt", "LateLeagueEventID", "MedalID", "Metric", "MinGames", "ModifiedAt", "ModifiedByID", "Name", "PeriodStart", "StartsAt", "PeriodEnd") VALUES (OLD."AnnouncedAt", OLD."CreatedAt", OLD."CreatedByID", OLD."Description", OLD."EndsAt", OLD."LateLeagueEventID", OLD."MedalID", OLD."Metric", OLD."MinGames", OLD."ModifiedAt", OLD."ModifiedByID", OLD."Name", OLD."PeriodStart", OLD."StartsAt", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER "MatchedPlayers_History_Update" AFTER UPDATE ON "MatchedPlayers" FOR EACH ROW BEGIN
                    INSERT INTO "MatchedPlayersHistory" ("CreatedAt", "CreatedByID", "Id", "Kicked", "MatchedTeamID", "MmrChange", "ModifiedAt", "ModifiedByID", "PeriodStart", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."Id", OLD."Kicked", OLD."MatchedTeamID", OLD."MmrChange", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "MatchedPlayers" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "MatchedPlayers_History_Delete" AFTER DELETE ON "MatchedPlayers" FOR EACH ROW BEGIN
                    INSERT INTO "MatchedPlayersHistory" ("CreatedAt", "CreatedByID", "Id", "Kicked", "MatchedTeamID", "MmrChange", "ModifiedAt", "ModifiedByID", "PeriodStart", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."Id", OLD."Kicked", OLD."MatchedTeamID", OLD."MmrChange", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "LateLeagueEvents_History_Update";
                DROP TRIGGER IF EXISTS "LateLeagueEvents_History_Delete";
                """);

            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "MatchedPlayers_History_Update";
                DROP TRIGGER IF EXISTS "MatchedPlayers_History_Delete";
                """);

            migrationBuilder.DropTable(
                name: "LateLeagueEvents",
                schema: "Matchmaking");

            migrationBuilder.DropTable(
                name: "LateLeagueEventsHistory",
                schema: "Matchmaking");

            migrationBuilder.DropColumn(
                name: "MmrChange",
                schema: "Matchmaking",
                table: "MatchedPlayersHistory");

            migrationBuilder.DropColumn(
                name: "MmrChange",
                schema: "Matchmaking",
                table: "MatchedPlayers");

            migrationBuilder.Sql("""
                CREATE TRIGGER "MatchedPlayers_History_Update" AFTER UPDATE ON "MatchedPlayers" FOR EACH ROW BEGIN
                    INSERT INTO "MatchedPlayersHistory" ("CreatedAt", "CreatedByID", "Id", "Kicked", "MatchedTeamID", "ModifiedAt", "ModifiedByID", "PeriodStart", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."Id", OLD."Kicked", OLD."MatchedTeamID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "MatchedPlayers" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "MatchedPlayers_History_Delete" AFTER DELETE ON "MatchedPlayers" FOR EACH ROW BEGIN
                    INSERT INTO "MatchedPlayersHistory" ("CreatedAt", "CreatedByID", "Id", "Kicked", "MatchedTeamID", "ModifiedAt", "ModifiedByID", "PeriodStart", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."Id", OLD."Kicked", OLD."MatchedTeamID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);
        }
    }
}
