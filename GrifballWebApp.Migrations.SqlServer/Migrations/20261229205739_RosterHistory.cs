using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261229205739_RosterHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "JoinedAt",
            schema: "Event",
            table: "TeamPlayers",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "JoinedBy",
            schema: "Event",
            table: "TeamPlayers",
            type: "int",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "FormerTeamPlayers",
            schema: "Event",
            columns: table => new
            {
                FormerTeamPlayerID = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                TeamID = table.Column<int>(type: "int", nullable: false),
                UserID = table.Column<int>(type: "int", nullable: false),
                JoinedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                JoinedBy = table.Column<int>(type: "int", nullable: true),
                DraftRound = table.Column<int>(type: "int", nullable: true),
                DraftPick = table.Column<int>(type: "int", nullable: true),
                LeftAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                LeftBecause = table.Column<int>(type: "int", nullable: false),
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
            })
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "FormerTeamPlayersHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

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
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FormerTeamPlayers",
            schema: "Event")
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "FormerTeamPlayersHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

        migrationBuilder.DropColumn(
            name: "JoinedAt",
            schema: "Event",
            table: "TeamPlayers");

        migrationBuilder.DropColumn(
            name: "JoinedBy",
            schema: "Event",
            table: "TeamPlayers");
    }
}
