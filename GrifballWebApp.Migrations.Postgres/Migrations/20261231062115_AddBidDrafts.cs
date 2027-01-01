using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231062115_AddBidDrafts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "DraftMoney",
            schema: "Event",
            table: "TeamsHistory",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "DraftMoneyToCheck",
            schema: "Event",
            table: "TeamsHistory",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DraftMoney",
            schema: "Event",
            table: "Teams",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "DraftMoneyToCheck",
            schema: "Event",
            table: "Teams",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"Teams\"');");

        migrationBuilder.AddColumn<int>(
            name: "WinningBid",
            schema: "Event",
            table: "TeamPlayersHistory",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "WinningBid",
            schema: "Event",
            table: "TeamPlayers",
            type: "integer",
            nullable: true);

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"TeamPlayers\"');");

        migrationBuilder.AddColumn<int>(
            name: "DraftType",
            schema: "Event",
            table: "SeasonsHistory",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DraftType",
            schema: "Event",
            table: "Seasons",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"Seasons\"');");

        migrationBuilder.AddColumn<int>(
            name: "WinningBid",
            schema: "Event",
            table: "FormerTeamPlayersHistory",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "WinningBid",
            schema: "Event",
            table: "FormerTeamPlayers",
            type: "integer",
            nullable: true);

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"FormerTeamPlayers\"');");

        migrationBuilder.CreateTable(
            name: "BidDraftPlayersHistory",
            schema: "Event",
            columns: table => new
            {
                EndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                HighestBid = table.Column<int>(type: "integer", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                SeasonID = table.Column<int>(type: "integer", nullable: true),
                TeamID = table.Column<int>(type: "integer", nullable: true),
                UserID = table.Column<int>(type: "integer", nullable: true),
                Value = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateTable(
            name: "BidDrafts",
            schema: "Event",
            columns: table => new
            {
                SeasonID = table.Column<int>(type: "integer", nullable: false),
                Budget = table.Column<int>(type: "integer", nullable: false),
                TeamSize = table.Column<int>(type: "integer", nullable: false),
                MinimumBid = table.Column<int>(type: "integer", nullable: false),
                MinimumRaise = table.Column<int>(type: "integer", nullable: false),
                BidSeconds = table.Column<int>(type: "integer", nullable: false),
                BiddingEnded = table.Column<bool>(type: "boolean", nullable: false),
                EndedByStaff = table.Column<bool>(type: "boolean", nullable: false),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()")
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
                BidSeconds = table.Column<int>(type: "integer", nullable: true),
                BiddingEnded = table.Column<bool>(type: "boolean", nullable: true),
                Budget = table.Column<int>(type: "integer", nullable: true),
                EndedByStaff = table.Column<bool>(type: "boolean", nullable: true),
                MinimumBid = table.Column<int>(type: "integer", nullable: true),
                MinimumRaise = table.Column<int>(type: "integer", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                SeasonID = table.Column<int>(type: "integer", nullable: true),
                TeamSize = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateTable(
            name: "BidDraftPlayers",
            schema: "Event",
            columns: table => new
            {
                SeasonID = table.Column<int>(type: "integer", nullable: false),
                UserID = table.Column<int>(type: "integer", nullable: false),
                Value = table.Column<int>(type: "integer", nullable: true),
                HighestBid = table.Column<int>(type: "integer", nullable: true),
                TeamID = table.Column<int>(type: "integer", nullable: true),
                EndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BidDraftPlayers", x => new { x.SeasonID, x.UserID });
                table.CheckConstraint("CK_Event_BidDraftPlayers_BidHasTeam", "(\"HighestBid\" IS NULL AND \"TeamID\" IS NULL AND \"EndsAt\" IS NULL) OR (\"HighestBid\" IS NOT NULL AND \"TeamID\" IS NOT NULL)");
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

        migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Event\".\"BidDraftPlayers\"');");

        migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Event\".\"BidDrafts\"');");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Event\".\"BidDrafts\"');");

        migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Event\".\"BidDraftPlayers\"');");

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

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"Teams\"');");

        migrationBuilder.DropColumn(
            name: "WinningBid",
            schema: "Event",
            table: "TeamPlayersHistory");

        migrationBuilder.DropColumn(
            name: "WinningBid",
            schema: "Event",
            table: "TeamPlayers");

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"TeamPlayers\"');");

        migrationBuilder.DropColumn(
            name: "DraftType",
            schema: "Event",
            table: "SeasonsHistory");

        migrationBuilder.DropColumn(
            name: "DraftType",
            schema: "Event",
            table: "Seasons");

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"Seasons\"');");

        migrationBuilder.DropColumn(
            name: "WinningBid",
            schema: "Event",
            table: "FormerTeamPlayersHistory");

        migrationBuilder.DropColumn(
            name: "WinningBid",
            schema: "Event",
            table: "FormerTeamPlayers");

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"FormerTeamPlayers\"');");
    }
}
