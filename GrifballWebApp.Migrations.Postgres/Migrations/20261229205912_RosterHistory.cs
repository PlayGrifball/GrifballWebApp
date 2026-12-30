using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261229205912_RosterHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "JoinedAt",
            schema: "Event",
            table: "TeamPlayersHistory",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "JoinedBy",
            schema: "Event",
            table: "TeamPlayersHistory",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "JoinedAt",
            schema: "Event",
            table: "TeamPlayers",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "JoinedBy",
            schema: "Event",
            table: "TeamPlayers",
            type: "integer",
            nullable: true);

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"TeamPlayers\"');");

        migrationBuilder.CreateTable(
            name: "FormerTeamPlayers",
            schema: "Event",
            columns: table => new
            {
                FormerTeamPlayerID = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                TeamID = table.Column<int>(type: "integer", nullable: false),
                UserID = table.Column<int>(type: "integer", nullable: false),
                JoinedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                JoinedBy = table.Column<int>(type: "integer", nullable: true),
                DraftRound = table.Column<int>(type: "integer", nullable: true),
                DraftPick = table.Column<int>(type: "integer", nullable: true),
                LeftAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                LeftBecause = table.Column<int>(type: "integer", nullable: false),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()"),
                CreatedByID = table.Column<int>(type: "integer", nullable: true),
                ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CreatedByID = table.Column<int>(type: "integer", nullable: true),
                DraftPick = table.Column<int>(type: "integer", nullable: true),
                DraftRound = table.Column<int>(type: "integer", nullable: true),
                FormerTeamPlayerID = table.Column<int>(type: "integer", nullable: true),
                JoinedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                JoinedBy = table.Column<int>(type: "integer", nullable: true),
                LeftAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                LeftBecause = table.Column<int>(type: "integer", nullable: true),
                ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                TeamID = table.Column<int>(type: "integer", nullable: true),
                UserID = table.Column<int>(type: "integer", nullable: true)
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

        migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Event\".\"FormerTeamPlayers\"');");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Event\".\"FormerTeamPlayers\"');");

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

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"TeamPlayers\"');");
    }
}
