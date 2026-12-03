using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddLateLeagueStaffTools : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "MatchedMatches_History_Update";
                DROP TRIGGER IF EXISTS "MatchedMatches_History_Delete";
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Matchmaking_MatchedMatches_WinnerSideOnlyWhenVoteDecided",
                schema: "Matchmaking",
                table: "MatchedMatches");

            migrationBuilder.CreateTable(
                name: "MmrAdjustments",
                schema: "Auth",
                columns: table => new
                {
                    MmrAdjustmentID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserID = table.Column<int>(type: "INTEGER", nullable: false),
                    Change = table.Column<int>(type: "INTEGER", nullable: false),
                    MmrBefore = table.Column<int>(type: "INTEGER", nullable: false),
                    MmrAfter = table.Column<int>(type: "INTEGER", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false, collation: "NOCASE"),
                    ByUserID = table.Column<int>(type: "INTEGER", nullable: false),
                    At = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                    PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')"),
                    CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmrAdjustments", x => x.MmrAdjustmentID);
                    table.CheckConstraint("CK_Auth_MmrAdjustments_Moves", "MmrBefore >= 0 AND MmrAfter >= 0 AND Change <> 0 AND Change >= -500 AND Change <= 500");
                    table.ForeignKey(
                        name: "FK_MmrAdjustments_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "Auth",
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MmrAdjustmentsHistory",
                schema: "Auth",
                columns: table => new
                {
                    At = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ByUserID = table.Column<int>(type: "INTEGER", nullable: true),
                    Change = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    MmrAdjustmentID = table.Column<int>(type: "INTEGER", nullable: true),
                    MmrAfter = table.Column<int>(type: "INTEGER", nullable: true),
                    MmrBefore = table.Column<int>(type: "INTEGER", nullable: true),
                    ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true, collation: "NOCASE"),
                    UserID = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                });

            migrationBuilder.CreateTable(
                name: "PlayerStrikes",
                schema: "Matchmaking",
                columns: table => new
                {
                    PlayerStrikeID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserID = table.Column<int>(type: "INTEGER", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false, collation: "NOCASE"),
                    GivenAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GivenByUserID = table.Column<int>(type: "INTEGER", nullable: false),
                    BanKind = table.Column<int>(type: "INTEGER", nullable: false),
                    BanEndsAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LiftedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LiftedByUserID = table.Column<int>(type: "INTEGER", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                    PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')"),
                    CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerStrikes", x => x.PlayerStrikeID);
                    table.CheckConstraint("CK_Matchmaking_PlayerStrikes_BanHasItsEnd", "(BanKind = 1 AND BanEndsAt IS NOT NULL) OR (BanKind IN (0, 2) AND BanEndsAt IS NULL)");
                    table.CheckConstraint("CK_Matchmaking_PlayerStrikes_LiftedByWhom", "(LiftedAt IS NULL AND LiftedByUserID IS NULL) OR (LiftedAt IS NOT NULL AND LiftedByUserID IS NOT NULL AND BanKind <> 0)");
                    table.ForeignKey(
                        name: "FK_PlayerStrikes_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "Auth",
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlayerStrikesHistory",
                schema: "Matchmaking",
                columns: table => new
                {
                    BanEndsAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    BanKind = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    GivenAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    GivenByUserID = table.Column<int>(type: "INTEGER", nullable: true),
                    LiftedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LiftedByUserID = table.Column<int>(type: "INTEGER", nullable: true),
                    ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PlayerStrikeID = table.Column<int>(type: "INTEGER", nullable: true),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true, collation: "NOCASE"),
                    UserID = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Matchmaking_MatchedMatches_WinnerSideOnlyWhenVoteDecided",
                schema: "Matchmaking",
                table: "MatchedMatches",
                sql: "(Status IN (3, 5) AND WinnerSide IS NOT NULL) OR (Status NOT IN (3, 5) AND WinnerSide IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_MmrAdjustments_UserID",
                schema: "Auth",
                table: "MmrAdjustments",
                column: "UserID");

            migrationBuilder.CreateIndex(
                name: "IX_MmrAdjustmentsHistory_MmrAdjustmentID_PeriodEnd",
                schema: "Auth",
                table: "MmrAdjustmentsHistory",
                columns: new[] { "MmrAdjustmentID", "PeriodEnd" });

            migrationBuilder.CreateIndex(
                name: "IX_MmrAdjustmentsHistory_UserID_PeriodEnd",
                schema: "Auth",
                table: "MmrAdjustmentsHistory",
                columns: new[] { "UserID", "PeriodEnd" });

            migrationBuilder.CreateIndex(
                name: "IX_PlayerStrikes_UserID",
                schema: "Matchmaking",
                table: "PlayerStrikes",
                column: "UserID");

            migrationBuilder.CreateIndex(
                name: "IX_PlayerStrikesHistory_PlayerStrikeID_PeriodEnd",
                schema: "Matchmaking",
                table: "PlayerStrikesHistory",
                columns: new[] { "PlayerStrikeID", "PeriodEnd" });

            migrationBuilder.CreateIndex(
                name: "IX_PlayerStrikesHistory_UserID_PeriodEnd",
                schema: "Matchmaking",
                table: "PlayerStrikesHistory",
                columns: new[] { "UserID", "PeriodEnd" });

            migrationBuilder.Sql("""
                CREATE TRIGGER "MatchedMatches_History_Update" AFTER UPDATE ON "MatchedMatches" FOR EACH ROW BEGIN
                    INSERT INTO "MatchedMatchesHistory" ("AwayTeamId", "CreatedAt", "CreatedByID", "HomeTeamId", "Id", "MatchID", "MatchmakingSeasonID", "ModifiedAt", "ModifiedByID", "PeriodStart", "RecordedGameID", "StartedAt", "Status", "ThreadID", "VoteMessageID", "WinnerSide", "PeriodEnd") VALUES (OLD."AwayTeamId", OLD."CreatedAt", OLD."CreatedByID", OLD."HomeTeamId", OLD."Id", OLD."MatchID", OLD."MatchmakingSeasonID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."RecordedGameID", OLD."StartedAt", OLD."Status", OLD."ThreadID", OLD."VoteMessageID", OLD."WinnerSide", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "MatchedMatches" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "MatchedMatches_History_Delete" AFTER DELETE ON "MatchedMatches" FOR EACH ROW BEGIN
                    INSERT INTO "MatchedMatchesHistory" ("AwayTeamId", "CreatedAt", "CreatedByID", "HomeTeamId", "Id", "MatchID", "MatchmakingSeasonID", "ModifiedAt", "ModifiedByID", "PeriodStart", "RecordedGameID", "StartedAt", "Status", "ThreadID", "VoteMessageID", "WinnerSide", "PeriodEnd") VALUES (OLD."AwayTeamId", OLD."CreatedAt", OLD."CreatedByID", OLD."HomeTeamId", OLD."Id", OLD."MatchID", OLD."MatchmakingSeasonID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."RecordedGameID", OLD."StartedAt", OLD."Status", OLD."ThreadID", OLD."VoteMessageID", OLD."WinnerSide", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER "MmrAdjustments_History_Update" AFTER UPDATE ON "MmrAdjustments" FOR EACH ROW BEGIN
                    INSERT INTO "MmrAdjustmentsHistory" ("At", "ByUserID", "Change", "CreatedAt", "CreatedByID", "MmrAdjustmentID", "MmrAfter", "MmrBefore", "ModifiedAt", "ModifiedByID", "PeriodStart", "Reason", "UserID", "PeriodEnd") VALUES (OLD."At", OLD."ByUserID", OLD."Change", OLD."CreatedAt", OLD."CreatedByID", OLD."MmrAdjustmentID", OLD."MmrAfter", OLD."MmrBefore", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."Reason", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "MmrAdjustments" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "MmrAdjustments_History_Delete" AFTER DELETE ON "MmrAdjustments" FOR EACH ROW BEGIN
                    INSERT INTO "MmrAdjustmentsHistory" ("At", "ByUserID", "Change", "CreatedAt", "CreatedByID", "MmrAdjustmentID", "MmrAfter", "MmrBefore", "ModifiedAt", "ModifiedByID", "PeriodStart", "Reason", "UserID", "PeriodEnd") VALUES (OLD."At", OLD."ByUserID", OLD."Change", OLD."CreatedAt", OLD."CreatedByID", OLD."MmrAdjustmentID", OLD."MmrAfter", OLD."MmrBefore", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."Reason", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER "PlayerStrikes_History_Update" AFTER UPDATE ON "PlayerStrikes" FOR EACH ROW BEGIN
                    INSERT INTO "PlayerStrikesHistory" ("BanEndsAt", "BanKind", "CreatedAt", "CreatedByID", "GivenAt", "GivenByUserID", "LiftedAt", "LiftedByUserID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PlayerStrikeID", "Reason", "UserID", "PeriodEnd") VALUES (OLD."BanEndsAt", OLD."BanKind", OLD."CreatedAt", OLD."CreatedByID", OLD."GivenAt", OLD."GivenByUserID", OLD."LiftedAt", OLD."LiftedByUserID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PlayerStrikeID", OLD."Reason", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "PlayerStrikes" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "PlayerStrikes_History_Delete" AFTER DELETE ON "PlayerStrikes" FOR EACH ROW BEGIN
                    INSERT INTO "PlayerStrikesHistory" ("BanEndsAt", "BanKind", "CreatedAt", "CreatedByID", "GivenAt", "GivenByUserID", "LiftedAt", "LiftedByUserID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PlayerStrikeID", "Reason", "UserID", "PeriodEnd") VALUES (OLD."BanEndsAt", OLD."BanKind", OLD."CreatedAt", OLD."CreatedByID", OLD."GivenAt", OLD."GivenByUserID", OLD."LiftedAt", OLD."LiftedByUserID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PlayerStrikeID", OLD."Reason", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "MatchedMatches_History_Update";
                DROP TRIGGER IF EXISTS "MatchedMatches_History_Delete";
                """);

            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "MmrAdjustments_History_Update";
                DROP TRIGGER IF EXISTS "MmrAdjustments_History_Delete";
                """);

            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "PlayerStrikes_History_Update";
                DROP TRIGGER IF EXISTS "PlayerStrikes_History_Delete";
                """);

            migrationBuilder.DropTable(
                name: "MmrAdjustments",
                schema: "Auth");

            migrationBuilder.DropTable(
                name: "MmrAdjustmentsHistory",
                schema: "Auth");

            migrationBuilder.DropTable(
                name: "PlayerStrikes",
                schema: "Matchmaking");

            migrationBuilder.DropTable(
                name: "PlayerStrikesHistory",
                schema: "Matchmaking");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Matchmaking_MatchedMatches_WinnerSideOnlyWhenVoteDecided",
                schema: "Matchmaking",
                table: "MatchedMatches");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Matchmaking_MatchedMatches_WinnerSideOnlyWhenVoteDecided",
                schema: "Matchmaking",
                table: "MatchedMatches",
                sql: "(Status = 3 AND WinnerSide IS NOT NULL) OR (Status <> 3 AND WinnerSide IS NULL)");

            migrationBuilder.Sql("""
                CREATE TRIGGER "MatchedMatches_History_Update" AFTER UPDATE ON "MatchedMatches" FOR EACH ROW BEGIN
                    INSERT INTO "MatchedMatchesHistory" ("AwayTeamId", "CreatedAt", "CreatedByID", "HomeTeamId", "Id", "MatchID", "MatchmakingSeasonID", "ModifiedAt", "ModifiedByID", "PeriodStart", "RecordedGameID", "StartedAt", "Status", "ThreadID", "VoteMessageID", "WinnerSide", "PeriodEnd") VALUES (OLD."AwayTeamId", OLD."CreatedAt", OLD."CreatedByID", OLD."HomeTeamId", OLD."Id", OLD."MatchID", OLD."MatchmakingSeasonID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."RecordedGameID", OLD."StartedAt", OLD."Status", OLD."ThreadID", OLD."VoteMessageID", OLD."WinnerSide", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "MatchedMatches" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "MatchedMatches_History_Delete" AFTER DELETE ON "MatchedMatches" FOR EACH ROW BEGIN
                    INSERT INTO "MatchedMatchesHistory" ("AwayTeamId", "CreatedAt", "CreatedByID", "HomeTeamId", "Id", "MatchID", "MatchmakingSeasonID", "ModifiedAt", "ModifiedByID", "PeriodStart", "RecordedGameID", "StartedAt", "Status", "ThreadID", "VoteMessageID", "WinnerSide", "PeriodEnd") VALUES (OLD."AwayTeamId", OLD."CreatedAt", OLD."CreatedByID", OLD."HomeTeamId", OLD."Id", OLD."MatchID", OLD."MatchmakingSeasonID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."RecordedGameID", OLD."StartedAt", OLD."Status", OLD."ThreadID", OLD."VoteMessageID", OLD."WinnerSide", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);
        }
    }
}
