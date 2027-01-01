using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20270101003404_AddStaffSeasonAwards : Migration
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
            table: "Seasons",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingClosesAt",
            schema: "Event",
            table: "Seasons",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingOpenedAt",
            schema: "Event",
            table: "Seasons",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingReopenedAt",
            schema: "Event",
            table: "Seasons",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "FromVote",
            schema: "Event",
            table: "SeasonAwards",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "GivenByStaff",
            schema: "Event",
            table: "SeasonAwards",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "IsDraft",
            schema: "Event",
            table: "SeasonAwards",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "SeasonAwardBallots",
            schema: "Event",
            columns: table => new
            {
                SeasonAwardBallotID = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                SeasonID = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Candidates = table.Column<int>(type: "int", nullable: false),
                Position = table.Column<int>(type: "int", nullable: false),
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
                table.PrimaryKey("PK_SeasonAwardBallots", x => x.SeasonAwardBallotID);
                table.ForeignKey(
                    name: "FK_SeasonAwardBallots_Seasons_SeasonID",
                    column: x => x.SeasonID,
                    principalSchema: "Event",
                    principalTable: "Seasons",
                    principalColumn: "SeasonID",
                    onDelete: ReferentialAction.Cascade);
            })
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "SeasonAwardBallotsHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

        migrationBuilder.CreateTable(
            name: "SeasonAwardVotes",
            schema: "Event",
            columns: table => new
            {
                SeasonAwardVoteID = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                SeasonAwardBallotID = table.Column<int>(type: "int", nullable: false),
                VoterUserID = table.Column<int>(type: "int", nullable: false),
                CandidateUserID = table.Column<int>(type: "int", nullable: true),
                CandidateTeamID = table.Column<int>(type: "int", nullable: true),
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
                table.PrimaryKey("PK_SeasonAwardVotes", x => x.SeasonAwardVoteID);
                table.CheckConstraint("CK_Event_SeasonAwardVotes_PlayerOrTeam", "(CandidateUserID IS NOT NULL AND CandidateTeamID IS NULL) OR (CandidateUserID IS NULL AND CandidateTeamID IS NOT NULL)");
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
            })
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "SeasonAwardVotesHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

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
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SeasonAwardVotes",
            schema: "Event")
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "SeasonAwardVotesHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

        migrationBuilder.DropTable(
            name: "SeasonAwardBallots",
            schema: "Event")
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "SeasonAwardBallotsHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

        migrationBuilder.DropIndex(
            name: "IX_SeasonAwards_SeasonID_Name_WinnerName_IsDraft",
            schema: "Event",
            table: "SeasonAwards");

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

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwards_SeasonID_Name_WinnerName",
            schema: "Event",
            table: "SeasonAwards",
            columns: new[] { "SeasonID", "Name", "WinnerName" },
            unique: true);
    }
}
