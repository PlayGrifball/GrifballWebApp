using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261230171320_Trades : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Trades",
            schema: "Event",
            columns: table => new
            {
                TradeID = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                SeasonID = table.Column<int>(type: "integer", nullable: false),
                TeamID = table.Column<int>(type: "integer", nullable: false),
                PlayerUserID = table.Column<int>(type: "integer", nullable: false),
                OtherTeamID = table.Column<int>(type: "integer", nullable: false),
                OtherPlayerUserID = table.Column<int>(type: "integer", nullable: false),
                OfferedByUserID = table.Column<int>(type: "integer", nullable: false),
                OfferedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false),
                AnsweredByUserID = table.Column<int>(type: "integer", nullable: true),
                AnsweredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DecidedByUserID = table.Column<int>(type: "integer", nullable: true),
                DecidedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                StaffNotes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true, collation: "case_insensitive"),
                DiscordChannelID = table.Column<decimal>(type: "numeric(20,0)", nullable: true),
                DiscordMessageID = table.Column<decimal>(type: "numeric(20,0)", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()"),
                CreatedByID = table.Column<int>(type: "integer", nullable: true),
                ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Trades", x => x.TradeID);
                table.CheckConstraint("CK_Event_Trades_AnsweredHasAnswerer", "(\"Status\" IN (0, 3, 6) AND \"AnsweredByUserID\" IS NULL AND \"AnsweredAt\" IS NULL) OR (\"Status\" <> 0 AND \"AnsweredByUserID\" IS NOT NULL AND \"AnsweredAt\" IS NOT NULL)");
                table.CheckConstraint("CK_Event_Trades_EndedHasDecider", "(\"Status\" IN (0, 1, 2) AND \"DecidedByUserID\" IS NULL AND \"DecidedAt\" IS NULL) OR (\"Status\" IN (3, 4, 5) AND \"DecidedByUserID\" IS NOT NULL AND \"DecidedAt\" IS NOT NULL) OR (\"Status\" = 6 AND \"DecidedByUserID\" IS NULL AND \"DecidedAt\" IS NOT NULL)");
                table.CheckConstraint("CK_Event_Trades_TwoTeams", "\"TeamID\" <> \"OtherTeamID\"");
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
                AnsweredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                AnsweredByUserID = table.Column<int>(type: "integer", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CreatedByID = table.Column<int>(type: "integer", nullable: true),
                DecidedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DecidedByUserID = table.Column<int>(type: "integer", nullable: true),
                DiscordChannelID = table.Column<decimal>(type: "numeric(20,0)", nullable: true),
                DiscordMessageID = table.Column<decimal>(type: "numeric(20,0)", nullable: true),
                ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                OfferedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                OfferedByUserID = table.Column<int>(type: "integer", nullable: true),
                OtherPlayerUserID = table.Column<int>(type: "integer", nullable: true),
                OtherTeamID = table.Column<int>(type: "integer", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PlayerUserID = table.Column<int>(type: "integer", nullable: true),
                SeasonID = table.Column<int>(type: "integer", nullable: true),
                StaffNotes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true, collation: "case_insensitive"),
                Status = table.Column<int>(type: "integer", nullable: true),
                TeamID = table.Column<int>(type: "integer", nullable: true),
                TradeID = table.Column<int>(type: "integer", nullable: true)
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

        migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Event\".\"Trades\"');");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Event\".\"Trades\"');");

        migrationBuilder.DropTable(
            name: "Trades",
            schema: "Event");

        migrationBuilder.DropTable(
            name: "TradesHistory",
            schema: "Event");
    }
}
