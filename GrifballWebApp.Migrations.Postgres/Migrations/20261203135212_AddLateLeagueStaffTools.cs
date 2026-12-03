using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddLateLeagueStaffTools : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Matchmaking_MatchedMatches_WinnerSideOnlyWhenVoteDecided",
                schema: "Matchmaking",
                table: "MatchedMatches");

            migrationBuilder.CreateTable(
                name: "MmrAdjustments",
                schema: "Auth",
                columns: table => new
                {
                    MmrAdjustmentID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserID = table.Column<int>(type: "integer", nullable: false),
                    Change = table.Column<int>(type: "integer", nullable: false),
                    MmrBefore = table.Column<int>(type: "integer", nullable: false),
                    MmrAfter = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false, collation: "case_insensitive"),
                    ByUserID = table.Column<int>(type: "integer", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()"),
                    CreatedByID = table.Column<int>(type: "integer", nullable: true),
                    ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MmrAdjustments", x => x.MmrAdjustmentID);
                    table.CheckConstraint("CK_Auth_MmrAdjustments_Moves", "\"MmrBefore\" >= 0 AND \"MmrAfter\" >= 0 AND \"Change\" <> 0 AND \"Change\" >= -500 AND \"Change\" <= 500");
                    table.ForeignKey(
                        name: "FK_MmrAdjustments_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "Auth",
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MmrAdjustmentsHistory",
                schema: "Auth",
                columns: table => new
                {
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ByUserID = table.Column<int>(type: "integer", nullable: true),
                    Change = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedByID = table.Column<int>(type: "integer", nullable: true),
                    MmrAdjustmentID = table.Column<int>(type: "integer", nullable: true),
                    MmrAfter = table.Column<int>(type: "integer", nullable: true),
                    MmrBefore = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true, collation: "case_insensitive"),
                    UserID = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                });

            migrationBuilder.CreateTable(
                name: "PlayerStrikes",
                schema: "Matchmaking",
                columns: table => new
                {
                    PlayerStrikeID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserID = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false, collation: "case_insensitive"),
                    GivenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    GivenByUserID = table.Column<int>(type: "integer", nullable: false),
                    BanKind = table.Column<int>(type: "integer", nullable: false),
                    BanEndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LiftedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LiftedByUserID = table.Column<int>(type: "integer", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()"),
                    CreatedByID = table.Column<int>(type: "integer", nullable: true),
                    ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerStrikes", x => x.PlayerStrikeID);
                    table.CheckConstraint("CK_Matchmaking_PlayerStrikes_BanHasItsEnd", "(\"BanKind\" = 1 AND \"BanEndsAt\" IS NOT NULL) OR (\"BanKind\" IN (0, 2) AND \"BanEndsAt\" IS NULL)");
                    table.CheckConstraint("CK_Matchmaking_PlayerStrikes_LiftedByWhom", "(\"LiftedAt\" IS NULL AND \"LiftedByUserID\" IS NULL) OR (\"LiftedAt\" IS NOT NULL AND \"LiftedByUserID\" IS NOT NULL AND \"BanKind\" <> 0)");
                    table.ForeignKey(
                        name: "FK_PlayerStrikes_Users_UserID",
                        column: x => x.UserID,
                        principalSchema: "Auth",
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlayerStrikesHistory",
                schema: "Matchmaking",
                columns: table => new
                {
                    BanEndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BanKind = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedByID = table.Column<int>(type: "integer", nullable: true),
                    GivenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    GivenByUserID = table.Column<int>(type: "integer", nullable: true),
                    LiftedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LiftedByUserID = table.Column<int>(type: "integer", nullable: true),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PlayerStrikeID = table.Column<int>(type: "integer", nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true, collation: "case_insensitive"),
                    UserID = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Matchmaking_MatchedMatches_WinnerSideOnlyWhenVoteDecided",
                schema: "Matchmaking",
                table: "MatchedMatches",
                sql: "(\"Status\" IN (3, 5) AND \"WinnerSide\" IS NOT NULL) OR (\"Status\" NOT IN (3, 5) AND \"WinnerSide\" IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_MmrAdjustments_UserID",
                schema: "Auth",
                table: "MmrAdjustments",
                column: "UserID");

            migrationBuilder.CreateIndex(
                name: "IX_MmrAdjustmentsHistory_MmrAdjustmentID_PeriodEnd",
                schema: "Auth",
                table: "MmrAdjustmentsHistory",
                columns: new[] { "MmrAdjustmentID", "PeriodEnd" });

            migrationBuilder.CreateIndex(
                name: "IX_MmrAdjustmentsHistory_UserID_PeriodEnd",
                schema: "Auth",
                table: "MmrAdjustmentsHistory",
                columns: new[] { "UserID", "PeriodEnd" });

            migrationBuilder.CreateIndex(
                name: "IX_PlayerStrikes_UserID",
                schema: "Matchmaking",
                table: "PlayerStrikes",
                column: "UserID");

            migrationBuilder.CreateIndex(
                name: "IX_PlayerStrikesHistory_PlayerStrikeID_PeriodEnd",
                schema: "Matchmaking",
                table: "PlayerStrikesHistory",
                columns: new[] { "PlayerStrikeID", "PeriodEnd" });

            migrationBuilder.CreateIndex(
                name: "IX_PlayerStrikesHistory_UserID_PeriodEnd",
                schema: "Matchmaking",
                table: "PlayerStrikesHistory",
                columns: new[] { "UserID", "PeriodEnd" });

            migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Auth\".\"MmrAdjustments\"');");

            migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Matchmaking\".\"PlayerStrikes\"');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Matchmaking\".\"PlayerStrikes\"');");

            migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Auth\".\"MmrAdjustments\"');");

            migrationBuilder.DropTable(
                name: "MmrAdjustments",
                schema: "Auth");

            migrationBuilder.DropTable(
                name: "MmrAdjustmentsHistory",
                schema: "Auth");

            migrationBuilder.DropTable(
                name: "PlayerStrikes",
                schema: "Matchmaking");

            migrationBuilder.DropTable(
                name: "PlayerStrikesHistory",
                schema: "Matchmaking");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Matchmaking_MatchedMatches_WinnerSideOnlyWhenVoteDecided",
                schema: "Matchmaking",
                table: "MatchedMatches");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Matchmaking_MatchedMatches_WinnerSideOnlyWhenVoteDecided",
                schema: "Matchmaking",
                table: "MatchedMatches",
                sql: "(\"Status\" = 3 AND \"WinnerSide\" IS NOT NULL) OR (\"Status\" <> 3 AND \"WinnerSide\" IS NULL)");
        }
    }
}
