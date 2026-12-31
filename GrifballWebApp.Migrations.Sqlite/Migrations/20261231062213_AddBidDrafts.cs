using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261231062213_AddBidDrafts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "FormerTeamPlayers_History_Update";
            DROP TRIGGER IF EXISTS "FormerTeamPlayers_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "Seasons_History_Update";
            DROP TRIGGER IF EXISTS "Seasons_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "TeamPlayers_History_Update";
            DROP TRIGGER IF EXISTS "TeamPlayers_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "Teams_History_Update";
            DROP TRIGGER IF EXISTS "Teams_History_Delete";
            """);

        migrationBuilder.AddColumn<int>(
            name: "DraftMoney",
            schema: "Event",
            table: "TeamsHistory",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "DraftMoneyToCheck",
            schema: "Event",
            table: "TeamsHistory",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DraftMoney",
            schema: "Event",
            table: "Teams",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "DraftMoneyToCheck",
            schema: "Event",
            table: "Teams",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "WinningBid",
            schema: "Event",
            table: "TeamPlayersHistory",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "WinningBid",
            schema: "Event",
            table: "TeamPlayers",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DraftType",
            schema: "Event",
            table: "SeasonsHistory",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DraftType",
            schema: "Event",
            table: "Seasons",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "WinningBid",
            schema: "Event",
            table: "FormerTeamPlayersHistory",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "WinningBid",
            schema: "Event",
            table: "FormerTeamPlayers",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "BidDraftPlayersHistory",
            schema: "Event",
            columns: table => new
            {
                EndsAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                HighestBid = table.Column<int>(type: "INTEGER", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                SeasonID = table.Column<int>(type: "INTEGER", nullable: true),
                TeamID = table.Column<int>(type: "INTEGER", nullable: true),
                UserID = table.Column<int>(type: "INTEGER", nullable: true),
                Value = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateTable(
            name: "BidDrafts",
            schema: "Event",
            columns: table => new
            {
                SeasonID = table.Column<int>(type: "INTEGER", nullable: false),
                Budget = table.Column<int>(type: "INTEGER", nullable: false),
                TeamSize = table.Column<int>(type: "INTEGER", nullable: false),
                MinimumBid = table.Column<int>(type: "INTEGER", nullable: false),
                MinimumRaise = table.Column<int>(type: "INTEGER", nullable: false),
                BidSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                BiddingEnded = table.Column<bool>(type: "INTEGER", nullable: false),
                EndedByStaff = table.Column<bool>(type: "INTEGER", nullable: false),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BidDrafts", x => x.SeasonID);
                table.ForeignKey(
                    name: "FK_BidDrafts_Seasons_SeasonID",
                    column: x => x.SeasonID,
                    principalSchema: "Event",
                    principalTable: "Seasons",
                    principalColumn: "SeasonID",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "BidDraftsHistory",
            schema: "Event",
            columns: table => new
            {
                BidSeconds = table.Column<int>(type: "INTEGER", nullable: true),
                BiddingEnded = table.Column<bool>(type: "INTEGER", nullable: true),
                Budget = table.Column<int>(type: "INTEGER", nullable: true),
                EndedByStaff = table.Column<bool>(type: "INTEGER", nullable: true),
                MinimumBid = table.Column<int>(type: "INTEGER", nullable: true),
                MinimumRaise = table.Column<int>(type: "INTEGER", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                SeasonID = table.Column<int>(type: "INTEGER", nullable: true),
                TeamSize = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateTable(
            name: "BidDraftPlayers",
            schema: "Event",
            columns: table => new
            {
                SeasonID = table.Column<int>(type: "INTEGER", nullable: false),
                UserID = table.Column<int>(type: "INTEGER", nullable: false),
                Value = table.Column<int>(type: "INTEGER", nullable: true),
                HighestBid = table.Column<int>(type: "INTEGER", nullable: true),
                TeamID = table.Column<int>(type: "INTEGER", nullable: true),
                EndsAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BidDraftPlayers", x => new { x.SeasonID, x.UserID });
                table.CheckConstraint("CK_Event_BidDraftPlayers_BidHasTeam", "(HighestBid IS NULL AND TeamID IS NULL AND EndsAt IS NULL) OR (HighestBid IS NOT NULL AND TeamID IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_BidDraftPlayers_BidDrafts_SeasonID",
                    column: x => x.SeasonID,
                    principalSchema: "Event",
                    principalTable: "BidDrafts",
                    principalColumn: "SeasonID",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_BidDraftPlayers_Teams_TeamID",
                    column: x => x.TeamID,
                    principalSchema: "Event",
                    principalTable: "Teams",
                    principalColumn: "TeamID",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BidDraftPlayers_Users_UserID",
                    column: x => x.UserID,
                    principalSchema: "Auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BidDraftPlayers_EndsAt",
            schema: "Event",
            table: "BidDraftPlayers",
            column: "EndsAt");

        migrationBuilder.CreateIndex(
            name: "IX_BidDraftPlayers_TeamID",
            schema: "Event",
            table: "BidDraftPlayers",
            column: "TeamID");

        migrationBuilder.CreateIndex(
            name: "IX_BidDraftPlayers_UserID",
            schema: "Event",
            table: "BidDraftPlayers",
            column: "UserID");

        migrationBuilder.CreateIndex(
            name: "IX_BidDraftPlayersHistory_SeasonID_UserID_PeriodEnd",
            schema: "Event",
            table: "BidDraftPlayersHistory",
            columns: new[] { "SeasonID", "UserID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_BidDraftPlayersHistory_TeamID_PeriodEnd",
            schema: "Event",
            table: "BidDraftPlayersHistory",
            columns: new[] { "TeamID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_BidDraftPlayersHistory_UserID_PeriodEnd",
            schema: "Event",
            table: "BidDraftPlayersHistory",
            columns: new[] { "UserID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_BidDraftsHistory_SeasonID_PeriodEnd",
            schema: "Event",
            table: "BidDraftsHistory",
            columns: new[] { "SeasonID", "PeriodEnd" });

        migrationBuilder.Sql("""
            CREATE TRIGGER "BidDraftPlayers_History_Update" AFTER UPDATE ON "BidDraftPlayers" FOR EACH ROW BEGIN
                INSERT INTO "BidDraftPlayersHistory" ("EndsAt", "HighestBid", "PeriodStart", "SeasonID", "TeamID", "UserID", "Value", "PeriodEnd") VALUES (OLD."EndsAt", OLD."HighestBid", OLD."PeriodStart", OLD."SeasonID", OLD."TeamID", OLD."UserID", OLD."Value", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "BidDraftPlayers" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "BidDraftPlayers_History_Delete" AFTER DELETE ON "BidDraftPlayers" FOR EACH ROW BEGIN
                INSERT INTO "BidDraftPlayersHistory" ("EndsAt", "HighestBid", "PeriodStart", "SeasonID", "TeamID", "UserID", "Value", "PeriodEnd") VALUES (OLD."EndsAt", OLD."HighestBid", OLD."PeriodStart", OLD."SeasonID", OLD."TeamID", OLD."UserID", OLD."Value", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "BidDrafts_History_Update" AFTER UPDATE ON "BidDrafts" FOR EACH ROW BEGIN
                INSERT INTO "BidDraftsHistory" ("BidSeconds", "BiddingEnded", "Budget", "EndedByStaff", "MinimumBid", "MinimumRaise", "PeriodStart", "SeasonID", "TeamSize", "PeriodEnd") VALUES (OLD."BidSeconds", OLD."BiddingEnded", OLD."Budget", OLD."EndedByStaff", OLD."MinimumBid", OLD."MinimumRaise", OLD."PeriodStart", OLD."SeasonID", OLD."TeamSize", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "BidDrafts" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "BidDrafts_History_Delete" AFTER DELETE ON "BidDrafts" FOR EACH ROW BEGIN
                INSERT INTO "BidDraftsHistory" ("BidSeconds", "BiddingEnded", "Budget", "EndedByStaff", "MinimumBid", "MinimumRaise", "PeriodStart", "SeasonID", "TeamSize", "PeriodEnd") VALUES (OLD."BidSeconds", OLD."BiddingEnded", OLD."Budget", OLD."EndedByStaff", OLD."MinimumBid", OLD."MinimumRaise", OLD."PeriodStart", OLD."SeasonID", OLD."TeamSize", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "FormerTeamPlayers_History_Update" AFTER UPDATE ON "FormerTeamPlayers" FOR EACH ROW BEGIN
                INSERT INTO "FormerTeamPlayersHistory" ("CreatedAt", "CreatedByID", "DraftPick", "DraftRound", "FormerTeamPlayerID", "JoinedAt", "JoinedBy", "LeftAt", "LeftBecause", "ModifiedAt", "ModifiedByID", "PeriodStart", "TeamID", "UserID", "WinningBid", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."DraftPick", OLD."DraftRound", OLD."FormerTeamPlayerID", OLD."JoinedAt", OLD."JoinedBy", OLD."LeftAt", OLD."LeftBecause", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."TeamID", OLD."UserID", OLD."WinningBid", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "FormerTeamPlayers" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "FormerTeamPlayers_History_Delete" AFTER DELETE ON "FormerTeamPlayers" FOR EACH ROW BEGIN
                INSERT INTO "FormerTeamPlayersHistory" ("CreatedAt", "CreatedByID", "DraftPick", "DraftRound", "FormerTeamPlayerID", "JoinedAt", "JoinedBy", "LeftAt", "LeftBecause", "ModifiedAt", "ModifiedByID", "PeriodStart", "TeamID", "UserID", "WinningBid", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."DraftPick", OLD."DraftRound", OLD."FormerTeamPlayerID", OLD."JoinedAt", OLD."JoinedBy", OLD."LeftAt", OLD."LeftBecause", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."TeamID", OLD."UserID", OLD."WinningBid", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "Seasons_History_Update" AFTER UPDATE ON "Seasons" FOR EACH ROW BEGIN
                INSERT INTO "SeasonsHistory" ("CaptainsLocked", "CreatedAt", "CreatedByID", "Division", "DraftEndedAt", "DraftStart", "DraftType", "Format", "GameVersionID", "HistoricalSourceID", "HistoricalSourceLinks", "HistoricalSourceUrl", "LeagueID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublicAt", "SeasonEnd", "SeasonID", "SeasonName", "SeasonStart", "SignupsClose", "SignupsOpen", "PeriodEnd") VALUES (OLD."CaptainsLocked", OLD."CreatedAt", OLD."CreatedByID", OLD."Division", OLD."DraftEndedAt", OLD."DraftStart", OLD."DraftType", OLD."Format", OLD."GameVersionID", OLD."HistoricalSourceID", OLD."HistoricalSourceLinks", OLD."HistoricalSourceUrl", OLD."LeagueID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublicAt", OLD."SeasonEnd", OLD."SeasonID", OLD."SeasonName", OLD."SeasonStart", OLD."SignupsClose", OLD."SignupsOpen", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "Seasons" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "Seasons_History_Delete" AFTER DELETE ON "Seasons" FOR EACH ROW BEGIN
                INSERT INTO "SeasonsHistory" ("CaptainsLocked", "CreatedAt", "CreatedByID", "Division", "DraftEndedAt", "DraftStart", "DraftType", "Format", "GameVersionID", "HistoricalSourceID", "HistoricalSourceLinks", "HistoricalSourceUrl", "LeagueID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublicAt", "SeasonEnd", "SeasonID", "SeasonName", "SeasonStart", "SignupsClose", "SignupsOpen", "PeriodEnd") VALUES (OLD."CaptainsLocked", OLD."CreatedAt", OLD."CreatedByID", OLD."Division", OLD."DraftEndedAt", OLD."DraftStart", OLD."DraftType", OLD."Format", OLD."GameVersionID", OLD."HistoricalSourceID", OLD."HistoricalSourceLinks", OLD."HistoricalSourceUrl", OLD."LeagueID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublicAt", OLD."SeasonEnd", OLD."SeasonID", OLD."SeasonName", OLD."SeasonStart", OLD."SignupsClose", OLD."SignupsOpen", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "TeamPlayers_History_Update" AFTER UPDATE ON "TeamPlayers" FOR EACH ROW BEGIN
                INSERT INTO "TeamPlayersHistory" ("CreatedAt", "CreatedByID", "DraftCaptainOrder", "DraftPick", "DraftRound", "JoinedAt", "JoinedBy", "ModifiedAt", "ModifiedByID", "PeriodStart", "TeamID", "TeamPlayerID", "UserID", "WinningBid", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."DraftCaptainOrder", OLD."DraftPick", OLD."DraftRound", OLD."JoinedAt", OLD."JoinedBy", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."TeamID", OLD."TeamPlayerID", OLD."UserID", OLD."WinningBid", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "TeamPlayers" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "TeamPlayers_History_Delete" AFTER DELETE ON "TeamPlayers" FOR EACH ROW BEGIN
                INSERT INTO "TeamPlayersHistory" ("CreatedAt", "CreatedByID", "DraftCaptainOrder", "DraftPick", "DraftRound", "JoinedAt", "JoinedBy", "ModifiedAt", "ModifiedByID", "PeriodStart", "TeamID", "TeamPlayerID", "UserID", "WinningBid", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."DraftCaptainOrder", OLD."DraftPick", OLD."DraftRound", OLD."JoinedAt", OLD."JoinedBy", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."TeamID", OLD."TeamPlayerID", OLD."UserID", OLD."WinningBid", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "Teams_History_Update" AFTER UPDATE ON "Teams" FOR EACH ROW BEGIN
                INSERT INTO "TeamsHistory" ("ArchivedFinish", "ArchivedRank", "CaptainID", "CreatedAt", "CreatedByID", "DraftMoney", "DraftMoneyToCheck", "ModifiedAt", "ModifiedByID", "PeriodStart", "RecordedLosses", "RecordedWins", "SeasonID", "TeamID", "TeamName", "PeriodEnd") VALUES (OLD."ArchivedFinish", OLD."ArchivedRank", OLD."CaptainID", OLD."CreatedAt", OLD."CreatedByID", OLD."DraftMoney", OLD."DraftMoneyToCheck", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."RecordedLosses", OLD."RecordedWins", OLD."SeasonID", OLD."TeamID", OLD."TeamName", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "Teams" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "Teams_History_Delete" AFTER DELETE ON "Teams" FOR EACH ROW BEGIN
                INSERT INTO "TeamsHistory" ("ArchivedFinish", "ArchivedRank", "CaptainID", "CreatedAt", "CreatedByID", "DraftMoney", "DraftMoneyToCheck", "ModifiedAt", "ModifiedByID", "PeriodStart", "RecordedLosses", "RecordedWins", "SeasonID", "TeamID", "TeamName", "PeriodEnd") VALUES (OLD."ArchivedFinish", OLD."ArchivedRank", OLD."CaptainID", OLD."CreatedAt", OLD."CreatedByID", OLD."DraftMoney", OLD."DraftMoneyToCheck", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."RecordedLosses", OLD."RecordedWins", OLD."SeasonID", OLD."TeamID", OLD."TeamName", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "BidDraftPlayers_History_Update";
            DROP TRIGGER IF EXISTS "BidDraftPlayers_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "BidDrafts_History_Update";
            DROP TRIGGER IF EXISTS "BidDrafts_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "FormerTeamPlayers_History_Update";
            DROP TRIGGER IF EXISTS "FormerTeamPlayers_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "Seasons_History_Update";
            DROP TRIGGER IF EXISTS "Seasons_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "TeamPlayers_History_Update";
            DROP TRIGGER IF EXISTS "TeamPlayers_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "Teams_History_Update";
            DROP TRIGGER IF EXISTS "Teams_History_Delete";
            """);

        migrationBuilder.DropTable(
            name: "BidDraftPlayers",
            schema: "Event");

        migrationBuilder.DropTable(
            name: "BidDraftPlayersHistory",
            schema: "Event");

        migrationBuilder.DropTable(
            name: "BidDraftsHistory",
            schema: "Event");

        migrationBuilder.DropTable(
            name: "BidDrafts",
            schema: "Event");

        migrationBuilder.DropColumn(
            name: "DraftMoney",
            schema: "Event",
            table: "TeamsHistory");

        migrationBuilder.DropColumn(
            name: "DraftMoneyToCheck",
            schema: "Event",
            table: "TeamsHistory");

        migrationBuilder.DropColumn(
            name: "DraftMoney",
            schema: "Event",
            table: "Teams");

        migrationBuilder.DropColumn(
            name: "DraftMoneyToCheck",
            schema: "Event",
            table: "Teams");

        migrationBuilder.DropColumn(
            name: "WinningBid",
            schema: "Event",
            table: "TeamPlayersHistory");

        migrationBuilder.DropColumn(
            name: "WinningBid",
            schema: "Event",
            table: "TeamPlayers");

        migrationBuilder.DropColumn(
            name: "DraftType",
            schema: "Event",
            table: "SeasonsHistory");

        migrationBuilder.DropColumn(
            name: "DraftType",
            schema: "Event",
            table: "Seasons");

        migrationBuilder.DropColumn(
            name: "WinningBid",
            schema: "Event",
            table: "FormerTeamPlayersHistory");

        migrationBuilder.DropColumn(
            name: "WinningBid",
            schema: "Event",
            table: "FormerTeamPlayers");

        migrationBuilder.Sql("""
            CREATE TRIGGER "FormerTeamPlayers_History_Update" AFTER UPDATE ON "FormerTeamPlayers" FOR EACH ROW BEGIN
                INSERT INTO "FormerTeamPlayersHistory" ("CreatedAt", "CreatedByID", "DraftPick", "DraftRound", "FormerTeamPlayerID", "JoinedAt", "JoinedBy", "LeftAt", "LeftBecause", "ModifiedAt", "ModifiedByID", "PeriodStart", "TeamID", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."DraftPick", OLD."DraftRound", OLD."FormerTeamPlayerID", OLD."JoinedAt", OLD."JoinedBy", OLD."LeftAt", OLD."LeftBecause", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."TeamID", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "FormerTeamPlayers" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "FormerTeamPlayers_History_Delete" AFTER DELETE ON "FormerTeamPlayers" FOR EACH ROW BEGIN
                INSERT INTO "FormerTeamPlayersHistory" ("CreatedAt", "CreatedByID", "DraftPick", "DraftRound", "FormerTeamPlayerID", "JoinedAt", "JoinedBy", "LeftAt", "LeftBecause", "ModifiedAt", "ModifiedByID", "PeriodStart", "TeamID", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."DraftPick", OLD."DraftRound", OLD."FormerTeamPlayerID", OLD."JoinedAt", OLD."JoinedBy", OLD."LeftAt", OLD."LeftBecause", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."TeamID", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "Seasons_History_Update" AFTER UPDATE ON "Seasons" FOR EACH ROW BEGIN
                INSERT INTO "SeasonsHistory" ("CaptainsLocked", "CreatedAt", "CreatedByID", "Division", "DraftEndedAt", "DraftStart", "Format", "GameVersionID", "HistoricalSourceID", "HistoricalSourceLinks", "HistoricalSourceUrl", "LeagueID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublicAt", "SeasonEnd", "SeasonID", "SeasonName", "SeasonStart", "SignupsClose", "SignupsOpen", "PeriodEnd") VALUES (OLD."CaptainsLocked", OLD."CreatedAt", OLD."CreatedByID", OLD."Division", OLD."DraftEndedAt", OLD."DraftStart", OLD."Format", OLD."GameVersionID", OLD."HistoricalSourceID", OLD."HistoricalSourceLinks", OLD."HistoricalSourceUrl", OLD."LeagueID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublicAt", OLD."SeasonEnd", OLD."SeasonID", OLD."SeasonName", OLD."SeasonStart", OLD."SignupsClose", OLD."SignupsOpen", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "Seasons" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "Seasons_History_Delete" AFTER DELETE ON "Seasons" FOR EACH ROW BEGIN
                INSERT INTO "SeasonsHistory" ("CaptainsLocked", "CreatedAt", "CreatedByID", "Division", "DraftEndedAt", "DraftStart", "Format", "GameVersionID", "HistoricalSourceID", "HistoricalSourceLinks", "HistoricalSourceUrl", "LeagueID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublicAt", "SeasonEnd", "SeasonID", "SeasonName", "SeasonStart", "SignupsClose", "SignupsOpen", "PeriodEnd") VALUES (OLD."CaptainsLocked", OLD."CreatedAt", OLD."CreatedByID", OLD."Division", OLD."DraftEndedAt", OLD."DraftStart", OLD."Format", OLD."GameVersionID", OLD."HistoricalSourceID", OLD."HistoricalSourceLinks", OLD."HistoricalSourceUrl", OLD."LeagueID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublicAt", OLD."SeasonEnd", OLD."SeasonID", OLD."SeasonName", OLD."SeasonStart", OLD."SignupsClose", OLD."SignupsOpen", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "TeamPlayers_History_Update" AFTER UPDATE ON "TeamPlayers" FOR EACH ROW BEGIN
                INSERT INTO "TeamPlayersHistory" ("CreatedAt", "CreatedByID", "DraftCaptainOrder", "DraftPick", "DraftRound", "JoinedAt", "JoinedBy", "ModifiedAt", "ModifiedByID", "PeriodStart", "TeamID", "TeamPlayerID", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."DraftCaptainOrder", OLD."DraftPick", OLD."DraftRound", OLD."JoinedAt", OLD."JoinedBy", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."TeamID", OLD."TeamPlayerID", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "TeamPlayers" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "TeamPlayers_History_Delete" AFTER DELETE ON "TeamPlayers" FOR EACH ROW BEGIN
                INSERT INTO "TeamPlayersHistory" ("CreatedAt", "CreatedByID", "DraftCaptainOrder", "DraftPick", "DraftRound", "JoinedAt", "JoinedBy", "ModifiedAt", "ModifiedByID", "PeriodStart", "TeamID", "TeamPlayerID", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."DraftCaptainOrder", OLD."DraftPick", OLD."DraftRound", OLD."JoinedAt", OLD."JoinedBy", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."TeamID", OLD."TeamPlayerID", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "Teams_History_Update" AFTER UPDATE ON "Teams" FOR EACH ROW BEGIN
                INSERT INTO "TeamsHistory" ("ArchivedFinish", "ArchivedRank", "CaptainID", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "PeriodStart", "RecordedLosses", "RecordedWins", "SeasonID", "TeamID", "TeamName", "PeriodEnd") VALUES (OLD."ArchivedFinish", OLD."ArchivedRank", OLD."CaptainID", OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."RecordedLosses", OLD."RecordedWins", OLD."SeasonID", OLD."TeamID", OLD."TeamName", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "Teams" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "Teams_History_Delete" AFTER DELETE ON "Teams" FOR EACH ROW BEGIN
                INSERT INTO "TeamsHistory" ("ArchivedFinish", "ArchivedRank", "CaptainID", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "PeriodStart", "RecordedLosses", "RecordedWins", "SeasonID", "TeamID", "TeamName", "PeriodEnd") VALUES (OLD."ArchivedFinish", OLD."ArchivedRank", OLD."CaptainID", OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."RecordedLosses", OLD."RecordedWins", OLD."SeasonID", OLD."TeamID", OLD."TeamName", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);
    }
}
