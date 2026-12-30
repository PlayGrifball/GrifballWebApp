using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261230183651_AddBidDrafts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "DraftMoney",
            schema: "Event",
            table: "Teams",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "DraftMoneyToCheck",
            schema: "Event",
            table: "Teams",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "WinningBid",
            schema: "Event",
            table: "TeamPlayers",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DraftType",
            schema: "Event",
            table: "Seasons",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "WinningBid",
            schema: "Event",
            table: "FormerTeamPlayers",
            type: "int",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "BidDrafts",
            schema: "Event",
            columns: table => new
            {
                SeasonID = table.Column<int>(type: "int", nullable: false),
                Budget = table.Column<int>(type: "int", nullable: false),
                TeamSize = table.Column<int>(type: "int", nullable: false),
                MinimumBid = table.Column<int>(type: "int", nullable: false),
                MinimumRaise = table.Column<int>(type: "int", nullable: false),
                BidSeconds = table.Column<int>(type: "int", nullable: false),
                BiddingEnded = table.Column<bool>(type: "bit", nullable: false),
                EndedByStaff = table.Column<bool>(type: "bit", nullable: false),
                PeriodEnd = table.Column<DateTime>(type: "datetime2", nullable: false)
                    .Annotation("SqlServer:TemporalIsPeriodEndColumn", true),
                PeriodStart = table.Column<DateTime>(type: "datetime2", nullable: false)
                    .Annotation("SqlServer:TemporalIsPeriodStartColumn", true)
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
            })
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "BidDraftsHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

        migrationBuilder.CreateTable(
            name: "BidDraftPlayers",
            schema: "Event",
            columns: table => new
            {
                SeasonID = table.Column<int>(type: "int", nullable: false),
                UserID = table.Column<int>(type: "int", nullable: false),
                Value = table.Column<int>(type: "int", nullable: true),
                HighestBid = table.Column<int>(type: "int", nullable: true),
                TeamID = table.Column<int>(type: "int", nullable: true),
                EndsAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "datetime2", nullable: false)
                    .Annotation("SqlServer:TemporalIsPeriodEndColumn", true),
                PeriodStart = table.Column<DateTime>(type: "datetime2", nullable: false)
                    .Annotation("SqlServer:TemporalIsPeriodStartColumn", true)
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
            })
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "BidDraftPlayersHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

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
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "BidDraftPlayers",
            schema: "Event")
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "BidDraftPlayersHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

        migrationBuilder.DropTable(
            name: "BidDrafts",
            schema: "Event")
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "BidDraftsHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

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
            table: "TeamPlayers");

        migrationBuilder.DropColumn(
            name: "DraftType",
            schema: "Event",
            table: "Seasons");

        migrationBuilder.DropColumn(
            name: "WinningBid",
            schema: "Event",
            table: "FormerTeamPlayers");
    }
}
