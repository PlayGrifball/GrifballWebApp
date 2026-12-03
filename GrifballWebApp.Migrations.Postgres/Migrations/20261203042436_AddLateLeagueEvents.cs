using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations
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
                table: "MatchedPlayersHistory",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MmrChange",
                schema: "Matchmaking",
                table: "MatchedPlayers",
                type: "integer",
                nullable: true);

            migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Matchmaking\".\"MatchedPlayers\"');");

            migrationBuilder.CreateTable(
                name: "LateLeagueEvents",
                schema: "Matchmaking",
                columns: table => new
                {
                    LateLeagueEventID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "case_insensitive"),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true, collation: "case_insensitive"),
                    StartsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Metric = table.Column<int>(type: "integer", nullable: false),
                    MinGames = table.Column<int>(type: "integer", nullable: false),
                    MedalID = table.Column<long>(type: "bigint", nullable: true),
                    AnnouncedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()"),
                    CreatedByID = table.Column<int>(type: "integer", nullable: true),
                    ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LateLeagueEvents", x => x.LateLeagueEventID);
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_EndsAfterStart", "\"StartsAt\" < \"EndsAt\"");
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_MedalOnlyForMedalMetric", "(\"Metric\" = 8 AND \"MedalID\" IS NOT NULL) OR (\"Metric\" <> 8 AND \"MedalID\" IS NULL)");
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_MetricKnown", "\"Metric\" BETWEEN 1 AND 8");
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_MinGamesInRange", "\"MinGames\" BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_Matchmaking_LateLeagueEvents_WinPercentNeedsMinGames", "\"Metric\" <> 2 OR \"MinGames\" >= 1");
                });

            migrationBuilder.CreateTable(
                name: "LateLeagueEventsHistory",
                schema: "Matchmaking",
                columns: table => new
                {
                    AnnouncedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedByID = table.Column<int>(type: "integer", nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true, collation: "case_insensitive"),
                    EndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LateLeagueEventID = table.Column<int>(type: "integer", nullable: true),
                    MedalID = table.Column<long>(type: "bigint", nullable: true),
                    Metric = table.Column<int>(type: "integer", nullable: true),
                    MinGames = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true, collation: "case_insensitive"),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StartsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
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

            migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Matchmaking\".\"LateLeagueEvents\"');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Matchmaking\".\"LateLeagueEvents\"');");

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

            migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Matchmaking\".\"MatchedPlayers\"');");
        }
    }
}
