using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261230144402_Trades : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Trades",
            schema: "Event",
            columns: table => new
            {
                TradeID = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                SeasonID = table.Column<int>(type: "int", nullable: false),
                TeamID = table.Column<int>(type: "int", nullable: false),
                PlayerUserID = table.Column<int>(type: "int", nullable: false),
                OtherTeamID = table.Column<int>(type: "int", nullable: false),
                OtherPlayerUserID = table.Column<int>(type: "int", nullable: false),
                OfferedByUserID = table.Column<int>(type: "int", nullable: false),
                OfferedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                Status = table.Column<int>(type: "int", nullable: false),
                AnsweredByUserID = table.Column<int>(type: "int", nullable: true),
                AnsweredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                DecidedByUserID = table.Column<int>(type: "int", nullable: true),
                DecidedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                StaffNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                DiscordChannelID = table.Column<decimal>(type: "decimal(20,0)", nullable: true),
                DiscordMessageID = table.Column<decimal>(type: "decimal(20,0)", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "datetime2", nullable: false)
                    .Annotation("SqlServer:TemporalIsPeriodEndColumn", true),
                PeriodStart = table.Column<DateTime>(type: "datetime2", nullable: false)
                    .Annotation("SqlServer:TemporalIsPeriodStartColumn", true),
                CreatedByID = table.Column<int>(type: "int", nullable: true),
                ModifiedByID = table.Column<int>(type: "int", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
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
            })
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "TradesHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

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
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Trades",
            schema: "Event")
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "TradesHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");
    }
}
