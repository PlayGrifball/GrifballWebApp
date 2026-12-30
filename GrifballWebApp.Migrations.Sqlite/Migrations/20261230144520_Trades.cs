using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261230144520_Trades : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Trades",
            schema: "Event",
            columns: table => new
            {
                TradeID = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                SeasonID = table.Column<int>(type: "INTEGER", nullable: false),
                TeamID = table.Column<int>(type: "INTEGER", nullable: false),
                PlayerUserID = table.Column<int>(type: "INTEGER", nullable: false),
                OtherTeamID = table.Column<int>(type: "INTEGER", nullable: false),
                OtherPlayerUserID = table.Column<int>(type: "INTEGER", nullable: false),
                OfferedByUserID = table.Column<int>(type: "INTEGER", nullable: false),
                OfferedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                Status = table.Column<int>(type: "INTEGER", nullable: false),
                AnsweredByUserID = table.Column<int>(type: "INTEGER", nullable: true),
                AnsweredAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                DecidedByUserID = table.Column<int>(type: "INTEGER", nullable: true),
                DecidedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                StaffNotes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true, collation: "NOCASE"),
                DiscordChannelID = table.Column<ulong>(type: "INTEGER", nullable: true),
                DiscordMessageID = table.Column<ulong>(type: "INTEGER", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')"),
                CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Trades", x => x.TradeID);
                table.CheckConstraint("CK_Event_Trades_AnsweredHasAnswerer", "(Status IN (0, 3, 6) AND AnsweredByUserID IS NULL AND AnsweredAt IS NULL) OR (Status <> 0 AND AnsweredByUserID IS NOT NULL AND AnsweredAt IS NOT NULL)");
                table.CheckConstraint("CK_Event_Trades_EndedHasDecider", "(Status IN (0, 1, 2) AND DecidedByUserID IS NULL AND DecidedAt IS NULL) OR (Status IN (3, 4, 5) AND DecidedByUserID IS NOT NULL AND DecidedAt IS NOT NULL) OR (Status = 6 AND DecidedByUserID IS NULL AND DecidedAt IS NOT NULL)");
                table.CheckConstraint("CK_Event_Trades_TwoTeams", "TeamID <> OtherTeamID");
                table.ForeignKey(
                    name: "FK_Trades_Seasons_SeasonID",
                    column: x => x.SeasonID,
                    principalSchema: "Event",
                    principalTable: "Seasons",
                    principalColumn: "SeasonID",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Trades_Teams_OtherTeamID",
                    column: x => x.OtherTeamID,
                    principalSchema: "Event",
                    principalTable: "Teams",
                    principalColumn: "TeamID");
                table.ForeignKey(
                    name: "FK_Trades_Teams_TeamID",
                    column: x => x.TeamID,
                    principalSchema: "Event",
                    principalTable: "Teams",
                    principalColumn: "TeamID");
                table.ForeignKey(
                    name: "FK_Trades_Users_AnsweredByUserID",
                    column: x => x.AnsweredByUserID,
                    principalSchema: "Auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Trades_Users_DecidedByUserID",
                    column: x => x.DecidedByUserID,
                    principalSchema: "Auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Trades_Users_OfferedByUserID",
                    column: x => x.OfferedByUserID,
                    principalSchema: "Auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Trades_Users_OtherPlayerUserID",
                    column: x => x.OtherPlayerUserID,
                    principalSchema: "Auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Trades_Users_PlayerUserID",
                    column: x => x.PlayerUserID,
                    principalSchema: "Auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "TradesHistory",
            schema: "Event",
            columns: table => new
            {
                AnsweredAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                AnsweredByUserID = table.Column<int>(type: "INTEGER", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                DecidedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                DecidedByUserID = table.Column<int>(type: "INTEGER", nullable: true),
                DiscordChannelID = table.Column<ulong>(type: "INTEGER", nullable: true),
                DiscordMessageID = table.Column<ulong>(type: "INTEGER", nullable: true),
                ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                OfferedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                OfferedByUserID = table.Column<int>(type: "INTEGER", nullable: true),
                OtherPlayerUserID = table.Column<int>(type: "INTEGER", nullable: true),
                OtherTeamID = table.Column<int>(type: "INTEGER", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                PlayerUserID = table.Column<int>(type: "INTEGER", nullable: true),
                SeasonID = table.Column<int>(type: "INTEGER", nullable: true),
                StaffNotes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true, collation: "NOCASE"),
                Status = table.Column<int>(type: "INTEGER", nullable: true),
                TeamID = table.Column<int>(type: "INTEGER", nullable: true),
                TradeID = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateIndex(
            name: "IX_Trades_AnsweredByUserID",
            schema: "Event",
            table: "Trades",
            column: "AnsweredByUserID");

        migrationBuilder.CreateIndex(
            name: "IX_Trades_DecidedByUserID",
            schema: "Event",
            table: "Trades",
            column: "DecidedByUserID");

        migrationBuilder.CreateIndex(
            name: "IX_Trades_OfferedByUserID",
            schema: "Event",
            table: "Trades",
            column: "OfferedByUserID");

        migrationBuilder.CreateIndex(
            name: "IX_Trades_OtherPlayerUserID",
            schema: "Event",
            table: "Trades",
            column: "OtherPlayerUserID");

        migrationBuilder.CreateIndex(
            name: "IX_Trades_OtherTeamID",
            schema: "Event",
            table: "Trades",
            column: "OtherTeamID");

        migrationBuilder.CreateIndex(
            name: "IX_Trades_PlayerUserID",
            schema: "Event",
            table: "Trades",
            column: "PlayerUserID");

        migrationBuilder.CreateIndex(
            name: "IX_Trades_SeasonID",
            schema: "Event",
            table: "Trades",
            column: "SeasonID");

        migrationBuilder.CreateIndex(
            name: "IX_Trades_Status",
            schema: "Event",
            table: "Trades",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_Trades_TeamID",
            schema: "Event",
            table: "Trades",
            column: "TeamID");

        migrationBuilder.CreateIndex(
            name: "IX_TradesHistory_AnsweredByUserID_PeriodEnd",
            schema: "Event",
            table: "TradesHistory",
            columns: new[] { "AnsweredByUserID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_TradesHistory_DecidedByUserID_PeriodEnd",
            schema: "Event",
            table: "TradesHistory",
            columns: new[] { "DecidedByUserID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_TradesHistory_OfferedByUserID_PeriodEnd",
            schema: "Event",
            table: "TradesHistory",
            columns: new[] { "OfferedByUserID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_TradesHistory_OtherPlayerUserID_PeriodEnd",
            schema: "Event",
            table: "TradesHistory",
            columns: new[] { "OtherPlayerUserID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_TradesHistory_OtherTeamID_PeriodEnd",
            schema: "Event",
            table: "TradesHistory",
            columns: new[] { "OtherTeamID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_TradesHistory_PlayerUserID_PeriodEnd",
            schema: "Event",
            table: "TradesHistory",
            columns: new[] { "PlayerUserID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_TradesHistory_SeasonID_PeriodEnd",
            schema: "Event",
            table: "TradesHistory",
            columns: new[] { "SeasonID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_TradesHistory_TeamID_PeriodEnd",
            schema: "Event",
            table: "TradesHistory",
            columns: new[] { "TeamID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_TradesHistory_TradeID_PeriodEnd",
            schema: "Event",
            table: "TradesHistory",
            columns: new[] { "TradeID", "PeriodEnd" });

        migrationBuilder.Sql("""
            CREATE TRIGGER "Trades_History_Update" AFTER UPDATE ON "Trades" FOR EACH ROW BEGIN
                INSERT INTO "TradesHistory" ("AnsweredAt", "AnsweredByUserID", "CreatedAt", "CreatedByID", "DecidedAt", "DecidedByUserID", "DiscordChannelID", "DiscordMessageID", "ModifiedAt", "ModifiedByID", "OfferedAt", "OfferedByUserID", "OtherPlayerUserID", "OtherTeamID", "PeriodStart", "PlayerUserID", "SeasonID", "StaffNotes", "Status", "TeamID", "TradeID", "PeriodEnd") VALUES (OLD."AnsweredAt", OLD."AnsweredByUserID", OLD."CreatedAt", OLD."CreatedByID", OLD."DecidedAt", OLD."DecidedByUserID", OLD."DiscordChannelID", OLD."DiscordMessageID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."OfferedAt", OLD."OfferedByUserID", OLD."OtherPlayerUserID", OLD."OtherTeamID", OLD."PeriodStart", OLD."PlayerUserID", OLD."SeasonID", OLD."StaffNotes", OLD."Status", OLD."TeamID", OLD."TradeID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "Trades" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "Trades_History_Delete" AFTER DELETE ON "Trades" FOR EACH ROW BEGIN
                INSERT INTO "TradesHistory" ("AnsweredAt", "AnsweredByUserID", "CreatedAt", "CreatedByID", "DecidedAt", "DecidedByUserID", "DiscordChannelID", "DiscordMessageID", "ModifiedAt", "ModifiedByID", "OfferedAt", "OfferedByUserID", "OtherPlayerUserID", "OtherTeamID", "PeriodStart", "PlayerUserID", "SeasonID", "StaffNotes", "Status", "TeamID", "TradeID", "PeriodEnd") VALUES (OLD."AnsweredAt", OLD."AnsweredByUserID", OLD."CreatedAt", OLD."CreatedByID", OLD."DecidedAt", OLD."DecidedByUserID", OLD."DiscordChannelID", OLD."DiscordMessageID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."OfferedAt", OLD."OfferedByUserID", OLD."OtherPlayerUserID", OLD."OtherTeamID", OLD."PeriodStart", OLD."PlayerUserID", OLD."SeasonID", OLD."StaffNotes", OLD."Status", OLD."TeamID", OLD."TradeID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "Trades_History_Update";
            DROP TRIGGER IF EXISTS "Trades_History_Delete";
            """);

        migrationBuilder.DropTable(
            name: "Trades",
            schema: "Event");

        migrationBuilder.DropTable(
            name: "TradesHistory",
            schema: "Event");
    }
}
