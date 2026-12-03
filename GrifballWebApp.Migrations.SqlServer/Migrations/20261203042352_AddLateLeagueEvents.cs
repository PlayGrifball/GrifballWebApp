using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class AddLateLeagueEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MmrChange",
                schema: "Matchmaking",
                table: "MatchedPlayers",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LateLeagueEvents",
                schema: "Matchmaking",
                columns: table => new
                {
                    LateLeagueEventID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    StartsAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndsAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Metric = table.Column<int>(type: "int", nullable: false),
                    MinGames = table.Column<int>(type: "int", nullable: false),
                    MedalID = table.Column<long>(type: "bigint", nullable: true),
                    AnnouncedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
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
                    table.PrimaryKey("PK_LateLeagueEvents", x => x.LateLeagueEventID);
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_EndsAfterStart", "StartsAt < EndsAt");
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_MedalOnlyForMedalMetric", "(Metric = 8 AND MedalID IS NOT NULL) OR (Metric <> 8 AND MedalID IS NULL)");
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_MetricKnown", "Metric BETWEEN 1 AND 8");
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_MinGamesInRange", "MinGames BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_WinPercentNeedsMinGames", "Metric <> 2 OR MinGames >= 1");
                })
                .Annotation("SqlServer:IsTemporal", true)
                .Annotation("SqlServer:TemporalHistoryTableName", "LateLeagueEventsHistory")
                .Annotation("SqlServer:TemporalHistoryTableSchema", "Matchmaking")
                .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
                .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

            migrationBuilder.CreateIndex(
                name: "IX_LateLeagueEvents_StartsAt",
                schema: "Matchmaking",
                table: "LateLeagueEvents",
                column: "StartsAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LateLeagueEvents",
                schema: "Matchmaking")
                .Annotation("SqlServer:IsTemporal", true)
                .Annotation("SqlServer:TemporalHistoryTableName", "LateLeagueEventsHistory")
                .Annotation("SqlServer:TemporalHistoryTableSchema", "Matchmaking")
                .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
                .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

            migrationBuilder.DropColumn(
                name: "MmrChange",
                schema: "Matchmaking",
                table: "MatchedPlayers");
        }
    }
}
