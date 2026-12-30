using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261229210124_RosterHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "TeamPlayers_History_Update";
            DROP TRIGGER IF EXISTS "TeamPlayers_History_Delete";
            """);

        migrationBuilder.AddColumn<DateTime>(
            name: "JoinedAt",
            schema: "Event",
            table: "TeamPlayersHistory",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "JoinedBy",
            schema: "Event",
            table: "TeamPlayersHistory",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "JoinedAt",
            schema: "Event",
            table: "TeamPlayers",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "JoinedBy",
            schema: "Event",
            table: "TeamPlayers",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "FormerTeamPlayers",
            schema: "Event",
            columns: table => new
            {
                FormerTeamPlayerID = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                TeamID = table.Column<int>(type: "INTEGER", nullable: false),
                UserID = table.Column<int>(type: "INTEGER", nullable: false),
                JoinedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                JoinedBy = table.Column<int>(type: "INTEGER", nullable: true),
                DraftRound = table.Column<int>(type: "INTEGER", nullable: true),
                DraftPick = table.Column<int>(type: "INTEGER", nullable: true),
                LeftAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                LeftBecause = table.Column<int>(type: "INTEGER", nullable: false),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')"),
                CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FormerTeamPlayers", x => x.FormerTeamPlayerID);
                table.ForeignKey(
                    name: "FK_FormerTeamPlayers_Teams_TeamID",
                    column: x => x.TeamID,
                    principalSchema: "Event",
                    principalTable: "Teams",
                    principalColumn: "TeamID",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_FormerTeamPlayers_Users_UserID",
                    column: x => x.UserID,
                    principalSchema: "Auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "FormerTeamPlayersHistory",
            schema: "Event",
            columns: table => new
            {
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                DraftPick = table.Column<int>(type: "INTEGER", nullable: true),
                DraftRound = table.Column<int>(type: "INTEGER", nullable: true),
                FormerTeamPlayerID = table.Column<int>(type: "INTEGER", nullable: true),
                JoinedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                JoinedBy = table.Column<int>(type: "INTEGER", nullable: true),
                LeftAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                LeftBecause = table.Column<int>(type: "INTEGER", nullable: true),
                ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                TeamID = table.Column<int>(type: "INTEGER", nullable: true),
                UserID = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateIndex(
            name: "IX_FormerTeamPlayers_TeamID",
            schema: "Event",
            table: "FormerTeamPlayers",
            column: "TeamID");

        migrationBuilder.CreateIndex(
            name: "IX_FormerTeamPlayers_UserID_TeamID",
            schema: "Event",
            table: "FormerTeamPlayers",
            columns: new[] { "UserID", "TeamID" });

        migrationBuilder.CreateIndex(
            name: "IX_FormerTeamPlayersHistory_FormerTeamPlayerID_PeriodEnd",
            schema: "Event",
            table: "FormerTeamPlayersHistory",
            columns: new[] { "FormerTeamPlayerID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_FormerTeamPlayersHistory_TeamID_PeriodEnd",
            schema: "Event",
            table: "FormerTeamPlayersHistory",
            columns: new[] { "TeamID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_FormerTeamPlayersHistory_UserID_PeriodEnd",
            schema: "Event",
            table: "FormerTeamPlayersHistory",
            columns: new[] { "UserID", "PeriodEnd" });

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
            CREATE TRIGGER "TeamPlayers_History_Update" AFTER UPDATE ON "TeamPlayers" FOR EACH ROW BEGIN
                INSERT INTO "TeamPlayersHistory" ("CreatedAt", "CreatedByID", "DraftCaptainOrder", "DraftPick", "DraftRound", "JoinedAt", "JoinedBy", "ModifiedAt", "ModifiedByID", "PeriodStart", "TeamID", "TeamPlayerID", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."DraftCaptainOrder", OLD."DraftPick", OLD."DraftRound", OLD."JoinedAt", OLD."JoinedBy", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."TeamID", OLD."TeamPlayerID", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "TeamPlayers" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "TeamPlayers_History_Delete" AFTER DELETE ON "TeamPlayers" FOR EACH ROW BEGIN
                INSERT INTO "TeamPlayersHistory" ("CreatedAt", "CreatedByID", "DraftCaptainOrder", "DraftPick", "DraftRound", "JoinedAt", "JoinedBy", "ModifiedAt", "ModifiedByID", "PeriodStart", "TeamID", "TeamPlayerID", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."DraftCaptainOrder", OLD."DraftPick", OLD."DraftRound", OLD."JoinedAt", OLD."JoinedBy", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."TeamID", OLD."TeamPlayerID", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "FormerTeamPlayers_History_Update";
            DROP TRIGGER IF EXISTS "FormerTeamPlayers_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "TeamPlayers_History_Update";
            DROP TRIGGER IF EXISTS "TeamPlayers_History_Delete";
            """);

        migrationBuilder.DropTable(
            name: "FormerTeamPlayers",
            schema: "Event");

        migrationBuilder.DropTable(
            name: "FormerTeamPlayersHistory",
            schema: "Event");

        migrationBuilder.DropColumn(
            name: "JoinedAt",
            schema: "Event",
            table: "TeamPlayersHistory");

        migrationBuilder.DropColumn(
            name: "JoinedBy",
            schema: "Event",
            table: "TeamPlayersHistory");

        migrationBuilder.DropColumn(
            name: "JoinedAt",
            schema: "Event",
            table: "TeamPlayers");

        migrationBuilder.DropColumn(
            name: "JoinedBy",
            schema: "Event",
            table: "TeamPlayers");

        migrationBuilder.Sql("""
            CREATE TRIGGER "TeamPlayers_History_Update" AFTER UPDATE ON "TeamPlayers" FOR EACH ROW BEGIN
                INSERT INTO "TeamPlayersHistory" ("CreatedAt", "CreatedByID", "DraftCaptainOrder", "DraftPick", "DraftRound", "ModifiedAt", "ModifiedByID", "PeriodStart", "TeamID", "TeamPlayerID", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."DraftCaptainOrder", OLD."DraftPick", OLD."DraftRound", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."TeamID", OLD."TeamPlayerID", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "TeamPlayers" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "TeamPlayers_History_Delete" AFTER DELETE ON "TeamPlayers" FOR EACH ROW BEGIN
                INSERT INTO "TeamPlayersHistory" ("CreatedAt", "CreatedByID", "DraftCaptainOrder", "DraftPick", "DraftRound", "ModifiedAt", "ModifiedByID", "PeriodStart", "TeamID", "TeamPlayerID", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."DraftCaptainOrder", OLD."DraftPick", OLD."DraftRound", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."TeamID", OLD."TeamPlayerID", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);
    }
}
