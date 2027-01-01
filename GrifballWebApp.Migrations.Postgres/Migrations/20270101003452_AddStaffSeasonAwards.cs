using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20270101003452_AddStaffSeasonAwards : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_SeasonAwards_SeasonID_Name_WinnerName",
            schema: "Event",
            table: "SeasonAwards");

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingClosedAt",
            schema: "Event",
            table: "SeasonsHistory",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingClosesAt",
            schema: "Event",
            table: "SeasonsHistory",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingOpenedAt",
            schema: "Event",
            table: "SeasonsHistory",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingReopenedAt",
            schema: "Event",
            table: "SeasonsHistory",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingClosedAt",
            schema: "Event",
            table: "Seasons",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingClosesAt",
            schema: "Event",
            table: "Seasons",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingOpenedAt",
            schema: "Event",
            table: "Seasons",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingReopenedAt",
            schema: "Event",
            table: "Seasons",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"Seasons\"');");

        migrationBuilder.AddColumn<bool>(
            name: "FromVote",
            schema: "Event",
            table: "SeasonAwardsHistory",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "GivenByStaff",
            schema: "Event",
            table: "SeasonAwardsHistory",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsDraft",
            schema: "Event",
            table: "SeasonAwardsHistory",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "FromVote",
            schema: "Event",
            table: "SeasonAwards",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "GivenByStaff",
            schema: "Event",
            table: "SeasonAwards",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "IsDraft",
            schema: "Event",
            table: "SeasonAwards",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"SeasonAwards\"');");

        migrationBuilder.CreateTable(
            name: "SeasonAwardBallots",
            schema: "Event",
            columns: table => new
            {
                SeasonAwardBallotID = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                SeasonID = table.Column<int>(type: "integer", nullable: false),
                Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "case_insensitive"),
                Candidates = table.Column<int>(type: "integer", nullable: false),
                Position = table.Column<int>(type: "integer", nullable: false),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()"),
                CreatedByID = table.Column<int>(type: "integer", nullable: true),
                ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SeasonAwardBallots", x => x.SeasonAwardBallotID);
                table.ForeignKey(
                    name: "FK_SeasonAwardBallots_Seasons_SeasonID",
                    column: x => x.SeasonID,
                    principalSchema: "Event",
                    principalTable: "Seasons",
                    principalColumn: "SeasonID",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SeasonAwardBallotsHistory",
            schema: "Event",
            columns: table => new
            {
                Candidates = table.Column<int>(type: "integer", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CreatedByID = table.Column<int>(type: "integer", nullable: true),
                ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true, collation: "case_insensitive"),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Position = table.Column<int>(type: "integer", nullable: true),
                SeasonAwardBallotID = table.Column<int>(type: "integer", nullable: true),
                SeasonID = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateTable(
            name: "SeasonAwardVotesHistory",
            schema: "Event",
            columns: table => new
            {
                CandidateTeamID = table.Column<int>(type: "integer", nullable: true),
                CandidateUserID = table.Column<int>(type: "integer", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CreatedByID = table.Column<int>(type: "integer", nullable: true),
                ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                SeasonAwardBallotID = table.Column<int>(type: "integer", nullable: true),
                SeasonAwardVoteID = table.Column<int>(type: "integer", nullable: true),
                VoterUserID = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateTable(
            name: "SeasonAwardVotes",
            schema: "Event",
            columns: table => new
            {
                SeasonAwardVoteID = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                SeasonAwardBallotID = table.Column<int>(type: "integer", nullable: false),
                VoterUserID = table.Column<int>(type: "integer", nullable: false),
                CandidateUserID = table.Column<int>(type: "integer", nullable: true),
                CandidateTeamID = table.Column<int>(type: "integer", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()"),
                CreatedByID = table.Column<int>(type: "integer", nullable: true),
                ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SeasonAwardVotes", x => x.SeasonAwardVoteID);
                table.CheckConstraint("CK_Event_SeasonAwardVotes_PlayerOrTeam", "(\"CandidateUserID\" IS NOT NULL AND \"CandidateTeamID\" IS NULL) OR (\"CandidateUserID\" IS NULL AND \"CandidateTeamID\" IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_SeasonAwardVotes_SeasonAwardBallots_SeasonAwardBallotID",
                    column: x => x.SeasonAwardBallotID,
                    principalSchema: "Event",
                    principalTable: "SeasonAwardBallots",
                    principalColumn: "SeasonAwardBallotID",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_SeasonAwardVotes_Teams_CandidateTeamID",
                    column: x => x.CandidateTeamID,
                    principalSchema: "Event",
                    principalTable: "Teams",
                    principalColumn: "TeamID");
                table.ForeignKey(
                    name: "FK_SeasonAwardVotes_Users_CandidateUserID",
                    column: x => x.CandidateUserID,
                    principalSchema: "Auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SeasonAwardVotes_Users_VoterUserID",
                    column: x => x.VoterUserID,
                    principalSchema: "Auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwards_SeasonID_Name_WinnerName_IsDraft",
            schema: "Event",
            table: "SeasonAwards",
            columns: new[] { "SeasonID", "Name", "WinnerName", "IsDraft" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwardBallots_SeasonID_Name",
            schema: "Event",
            table: "SeasonAwardBallots",
            columns: new[] { "SeasonID", "Name" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwardBallotsHistory_SeasonAwardBallotID_PeriodEnd",
            schema: "Event",
            table: "SeasonAwardBallotsHistory",
            columns: new[] { "SeasonAwardBallotID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwardBallotsHistory_SeasonID_PeriodEnd",
            schema: "Event",
            table: "SeasonAwardBallotsHistory",
            columns: new[] { "SeasonID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwardVotes_CandidateTeamID",
            schema: "Event",
            table: "SeasonAwardVotes",
            column: "CandidateTeamID");

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwardVotes_CandidateUserID",
            schema: "Event",
            table: "SeasonAwardVotes",
            column: "CandidateUserID");

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwardVotes_SeasonAwardBallotID_VoterUserID",
            schema: "Event",
            table: "SeasonAwardVotes",
            columns: new[] { "SeasonAwardBallotID", "VoterUserID" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwardVotes_VoterUserID",
            schema: "Event",
            table: "SeasonAwardVotes",
            column: "VoterUserID");

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwardVotesHistory_CandidateTeamID_PeriodEnd",
            schema: "Event",
            table: "SeasonAwardVotesHistory",
            columns: new[] { "CandidateTeamID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwardVotesHistory_CandidateUserID_PeriodEnd",
            schema: "Event",
            table: "SeasonAwardVotesHistory",
            columns: new[] { "CandidateUserID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwardVotesHistory_SeasonAwardBallotID_PeriodEnd",
            schema: "Event",
            table: "SeasonAwardVotesHistory",
            columns: new[] { "SeasonAwardBallotID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwardVotesHistory_SeasonAwardVoteID_PeriodEnd",
            schema: "Event",
            table: "SeasonAwardVotesHistory",
            columns: new[] { "SeasonAwardVoteID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwardVotesHistory_VoterUserID_PeriodEnd",
            schema: "Event",
            table: "SeasonAwardVotesHistory",
            columns: new[] { "VoterUserID", "PeriodEnd" });

        migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Event\".\"SeasonAwardBallots\"');");

        migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Event\".\"SeasonAwardVotes\"');");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Event\".\"SeasonAwardVotes\"');");

        migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Event\".\"SeasonAwardBallots\"');");

        migrationBuilder.DropTable(
            name: "SeasonAwardBallotsHistory",
            schema: "Event");

        migrationBuilder.DropTable(
            name: "SeasonAwardVotes",
            schema: "Event");

        migrationBuilder.DropTable(
            name: "SeasonAwardVotesHistory",
            schema: "Event");

        migrationBuilder.DropTable(
            name: "SeasonAwardBallots",
            schema: "Event");

        migrationBuilder.DropIndex(
            name: "IX_SeasonAwards_SeasonID_Name_WinnerName_IsDraft",
            schema: "Event",
            table: "SeasonAwards");

        migrationBuilder.DropColumn(
            name: "AwardVotingClosedAt",
            schema: "Event",
            table: "SeasonsHistory");

        migrationBuilder.DropColumn(
            name: "AwardVotingClosesAt",
            schema: "Event",
            table: "SeasonsHistory");

        migrationBuilder.DropColumn(
            name: "AwardVotingOpenedAt",
            schema: "Event",
            table: "SeasonsHistory");

        migrationBuilder.DropColumn(
            name: "AwardVotingReopenedAt",
            schema: "Event",
            table: "SeasonsHistory");

        migrationBuilder.DropColumn(
            name: "AwardVotingClosedAt",
            schema: "Event",
            table: "Seasons");

        migrationBuilder.DropColumn(
            name: "AwardVotingClosesAt",
            schema: "Event",
            table: "Seasons");

        migrationBuilder.DropColumn(
            name: "AwardVotingOpenedAt",
            schema: "Event",
            table: "Seasons");

        migrationBuilder.DropColumn(
            name: "AwardVotingReopenedAt",
            schema: "Event",
            table: "Seasons");

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"Seasons\"');");

        migrationBuilder.DropColumn(
            name: "FromVote",
            schema: "Event",
            table: "SeasonAwardsHistory");

        migrationBuilder.DropColumn(
            name: "GivenByStaff",
            schema: "Event",
            table: "SeasonAwardsHistory");

        migrationBuilder.DropColumn(
            name: "IsDraft",
            schema: "Event",
            table: "SeasonAwardsHistory");

        migrationBuilder.DropColumn(
            name: "FromVote",
            schema: "Event",
            table: "SeasonAwards");

        migrationBuilder.DropColumn(
            name: "GivenByStaff",
            schema: "Event",
            table: "SeasonAwards");

        migrationBuilder.DropColumn(
            name: "IsDraft",
            schema: "Event",
            table: "SeasonAwards");

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"SeasonAwards\"');");

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwards_SeasonID_Name_WinnerName",
            schema: "Event",
            table: "SeasonAwards",
            columns: new[] { "SeasonID", "Name", "WinnerName" },
            unique: true);
    }
}
