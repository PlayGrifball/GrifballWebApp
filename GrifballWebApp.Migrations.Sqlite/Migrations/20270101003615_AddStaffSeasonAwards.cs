using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20270101003615_AddStaffSeasonAwards : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "SeasonAwards_History_Update";
            DROP TRIGGER IF EXISTS "SeasonAwards_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "Seasons_History_Update";
            DROP TRIGGER IF EXISTS "Seasons_History_Delete";
            """);

        migrationBuilder.DropIndex(
            name: "IX_SeasonAwards_SeasonID_Name_WinnerName",
            schema: "Event",
            table: "SeasonAwards");

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingClosedAt",
            schema: "Event",
            table: "SeasonsHistory",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingClosesAt",
            schema: "Event",
            table: "SeasonsHistory",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingOpenedAt",
            schema: "Event",
            table: "SeasonsHistory",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingReopenedAt",
            schema: "Event",
            table: "SeasonsHistory",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingClosedAt",
            schema: "Event",
            table: "Seasons",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingClosesAt",
            schema: "Event",
            table: "Seasons",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingOpenedAt",
            schema: "Event",
            table: "Seasons",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "AwardVotingReopenedAt",
            schema: "Event",
            table: "Seasons",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "FromVote",
            schema: "Event",
            table: "SeasonAwardsHistory",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "GivenByStaff",
            schema: "Event",
            table: "SeasonAwardsHistory",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsDraft",
            schema: "Event",
            table: "SeasonAwardsHistory",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "FromVote",
            schema: "Event",
            table: "SeasonAwards",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "GivenByStaff",
            schema: "Event",
            table: "SeasonAwards",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "IsDraft",
            schema: "Event",
            table: "SeasonAwards",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "SeasonAwardBallots",
            schema: "Event",
            columns: table => new
            {
                SeasonAwardBallotID = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                SeasonID = table.Column<int>(type: "INTEGER", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false, collation: "NOCASE"),
                Candidates = table.Column<int>(type: "INTEGER", nullable: false),
                Position = table.Column<int>(type: "INTEGER", nullable: false),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')"),
                CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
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
                Candidates = table.Column<int>(type: "INTEGER", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true, collation: "NOCASE"),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                Position = table.Column<int>(type: "INTEGER", nullable: true),
                SeasonAwardBallotID = table.Column<int>(type: "INTEGER", nullable: true),
                SeasonID = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateTable(
            name: "SeasonAwardVotesHistory",
            schema: "Event",
            columns: table => new
            {
                CandidateTeamID = table.Column<int>(type: "INTEGER", nullable: true),
                CandidateUserID = table.Column<int>(type: "INTEGER", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                SeasonAwardBallotID = table.Column<int>(type: "INTEGER", nullable: true),
                SeasonAwardVoteID = table.Column<int>(type: "INTEGER", nullable: true),
                VoterUserID = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateTable(
            name: "SeasonAwardVotes",
            schema: "Event",
            columns: table => new
            {
                SeasonAwardVoteID = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                SeasonAwardBallotID = table.Column<int>(type: "INTEGER", nullable: false),
                VoterUserID = table.Column<int>(type: "INTEGER", nullable: false),
                CandidateUserID = table.Column<int>(type: "INTEGER", nullable: true),
                CandidateTeamID = table.Column<int>(type: "INTEGER", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')"),
                CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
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

        migrationBuilder.Sql("""
            CREATE TRIGGER "SeasonAwardBallots_History_Update" AFTER UPDATE ON "SeasonAwardBallots" FOR EACH ROW BEGIN
                INSERT INTO "SeasonAwardBallotsHistory" ("Candidates", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "Name", "PeriodStart", "Position", "SeasonAwardBallotID", "SeasonID", "PeriodEnd") VALUES (OLD."Candidates", OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."Name", OLD."PeriodStart", OLD."Position", OLD."SeasonAwardBallotID", OLD."SeasonID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "SeasonAwardBallots" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "SeasonAwardBallots_History_Delete" AFTER DELETE ON "SeasonAwardBallots" FOR EACH ROW BEGIN
                INSERT INTO "SeasonAwardBallotsHistory" ("Candidates", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "Name", "PeriodStart", "Position", "SeasonAwardBallotID", "SeasonID", "PeriodEnd") VALUES (OLD."Candidates", OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."Name", OLD."PeriodStart", OLD."Position", OLD."SeasonAwardBallotID", OLD."SeasonID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "SeasonAwardVotes_History_Update" AFTER UPDATE ON "SeasonAwardVotes" FOR EACH ROW BEGIN
                INSERT INTO "SeasonAwardVotesHistory" ("CandidateTeamID", "CandidateUserID", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "PeriodStart", "SeasonAwardBallotID", "SeasonAwardVoteID", "VoterUserID", "PeriodEnd") VALUES (OLD."CandidateTeamID", OLD."CandidateUserID", OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."SeasonAwardBallotID", OLD."SeasonAwardVoteID", OLD."VoterUserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "SeasonAwardVotes" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "SeasonAwardVotes_History_Delete" AFTER DELETE ON "SeasonAwardVotes" FOR EACH ROW BEGIN
                INSERT INTO "SeasonAwardVotesHistory" ("CandidateTeamID", "CandidateUserID", "CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "PeriodStart", "SeasonAwardBallotID", "SeasonAwardVoteID", "VoterUserID", "PeriodEnd") VALUES (OLD."CandidateTeamID", OLD."CandidateUserID", OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."SeasonAwardBallotID", OLD."SeasonAwardVoteID", OLD."VoterUserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "SeasonAwards_History_Update" AFTER UPDATE ON "SeasonAwards" FOR EACH ROW BEGIN
                INSERT INTO "SeasonAwardsHistory" ("CreatedAt", "CreatedByID", "FromVote", "GivenByStaff", "IsDraft", "ModifiedAt", "ModifiedByID", "Name", "PeriodStart", "Position", "SeasonAwardID", "SeasonID", "TeamID", "UserID", "Value", "WinnerName", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."FromVote", OLD."GivenByStaff", OLD."IsDraft", OLD."ModifiedAt", OLD."ModifiedByID", OLD."Name", OLD."PeriodStart", OLD."Position", OLD."SeasonAwardID", OLD."SeasonID", OLD."TeamID", OLD."UserID", OLD."Value", OLD."WinnerName", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "SeasonAwards" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "SeasonAwards_History_Delete" AFTER DELETE ON "SeasonAwards" FOR EACH ROW BEGIN
                INSERT INTO "SeasonAwardsHistory" ("CreatedAt", "CreatedByID", "FromVote", "GivenByStaff", "IsDraft", "ModifiedAt", "ModifiedByID", "Name", "PeriodStart", "Position", "SeasonAwardID", "SeasonID", "TeamID", "UserID", "Value", "WinnerName", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."FromVote", OLD."GivenByStaff", OLD."IsDraft", OLD."ModifiedAt", OLD."ModifiedByID", OLD."Name", OLD."PeriodStart", OLD."Position", OLD."SeasonAwardID", OLD."SeasonID", OLD."TeamID", OLD."UserID", OLD."Value", OLD."WinnerName", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "Seasons_History_Update" AFTER UPDATE ON "Seasons" FOR EACH ROW BEGIN
                INSERT INTO "SeasonsHistory" ("AwardVotingClosedAt", "AwardVotingClosesAt", "AwardVotingOpenedAt", "AwardVotingReopenedAt", "CaptainsLocked", "CreatedAt", "CreatedByID", "Division", "DraftEndedAt", "DraftStart", "DraftType", "Format", "GameVersionID", "HistoricalSourceID", "HistoricalSourceLinks", "HistoricalSourceUrl", "LeagueID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublicAt", "SeasonEnd", "SeasonID", "SeasonName", "SeasonStart", "SignupsClose", "SignupsOpen", "PeriodEnd") VALUES (OLD."AwardVotingClosedAt", OLD."AwardVotingClosesAt", OLD."AwardVotingOpenedAt", OLD."AwardVotingReopenedAt", OLD."CaptainsLocked", OLD."CreatedAt", OLD."CreatedByID", OLD."Division", OLD."DraftEndedAt", OLD."DraftStart", OLD."DraftType", OLD."Format", OLD."GameVersionID", OLD."HistoricalSourceID", OLD."HistoricalSourceLinks", OLD."HistoricalSourceUrl", OLD."LeagueID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublicAt", OLD."SeasonEnd", OLD."SeasonID", OLD."SeasonName", OLD."SeasonStart", OLD."SignupsClose", OLD."SignupsOpen", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "Seasons" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "Seasons_History_Delete" AFTER DELETE ON "Seasons" FOR EACH ROW BEGIN
                INSERT INTO "SeasonsHistory" ("AwardVotingClosedAt", "AwardVotingClosesAt", "AwardVotingOpenedAt", "AwardVotingReopenedAt", "CaptainsLocked", "CreatedAt", "CreatedByID", "Division", "DraftEndedAt", "DraftStart", "DraftType", "Format", "GameVersionID", "HistoricalSourceID", "HistoricalSourceLinks", "HistoricalSourceUrl", "LeagueID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublicAt", "SeasonEnd", "SeasonID", "SeasonName", "SeasonStart", "SignupsClose", "SignupsOpen", "PeriodEnd") VALUES (OLD."AwardVotingClosedAt", OLD."AwardVotingClosesAt", OLD."AwardVotingOpenedAt", OLD."AwardVotingReopenedAt", OLD."CaptainsLocked", OLD."CreatedAt", OLD."CreatedByID", OLD."Division", OLD."DraftEndedAt", OLD."DraftStart", OLD."DraftType", OLD."Format", OLD."GameVersionID", OLD."HistoricalSourceID", OLD."HistoricalSourceLinks", OLD."HistoricalSourceUrl", OLD."LeagueID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublicAt", OLD."SeasonEnd", OLD."SeasonID", OLD."SeasonName", OLD."SeasonStart", OLD."SignupsClose", OLD."SignupsOpen", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "SeasonAwardBallots_History_Update";
            DROP TRIGGER IF EXISTS "SeasonAwardBallots_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "SeasonAwardVotes_History_Update";
            DROP TRIGGER IF EXISTS "SeasonAwardVotes_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "SeasonAwards_History_Update";
            DROP TRIGGER IF EXISTS "SeasonAwards_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "Seasons_History_Update";
            DROP TRIGGER IF EXISTS "Seasons_History_Delete";
            """);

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

        migrationBuilder.CreateIndex(
            name: "IX_SeasonAwards_SeasonID_Name_WinnerName",
            schema: "Event",
            table: "SeasonAwards",
            columns: new[] { "SeasonID", "Name", "WinnerName" },
            unique: true);

        migrationBuilder.Sql("""
            CREATE TRIGGER "SeasonAwards_History_Update" AFTER UPDATE ON "SeasonAwards" FOR EACH ROW BEGIN
                INSERT INTO "SeasonAwardsHistory" ("CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "Name", "PeriodStart", "Position", "SeasonAwardID", "SeasonID", "TeamID", "UserID", "Value", "WinnerName", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."Name", OLD."PeriodStart", OLD."Position", OLD."SeasonAwardID", OLD."SeasonID", OLD."TeamID", OLD."UserID", OLD."Value", OLD."WinnerName", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "SeasonAwards" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "SeasonAwards_History_Delete" AFTER DELETE ON "SeasonAwards" FOR EACH ROW BEGIN
                INSERT INTO "SeasonAwardsHistory" ("CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "Name", "PeriodStart", "Position", "SeasonAwardID", "SeasonID", "TeamID", "UserID", "Value", "WinnerName", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."Name", OLD."PeriodStart", OLD."Position", OLD."SeasonAwardID", OLD."SeasonID", OLD."TeamID", OLD."UserID", OLD."Value", OLD."WinnerName", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "Seasons_History_Update" AFTER UPDATE ON "Seasons" FOR EACH ROW BEGIN
                INSERT INTO "SeasonsHistory" ("CaptainsLocked", "CreatedAt", "CreatedByID", "Division", "DraftEndedAt", "DraftStart", "DraftType", "Format", "GameVersionID", "HistoricalSourceID", "HistoricalSourceLinks", "HistoricalSourceUrl", "LeagueID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublicAt", "SeasonEnd", "SeasonID", "SeasonName", "SeasonStart", "SignupsClose", "SignupsOpen", "PeriodEnd") VALUES (OLD."CaptainsLocked", OLD."CreatedAt", OLD."CreatedByID", OLD."Division", OLD."DraftEndedAt", OLD."DraftStart", OLD."DraftType", OLD."Format", OLD."GameVersionID", OLD."HistoricalSourceID", OLD."HistoricalSourceLinks", OLD."HistoricalSourceUrl", OLD."LeagueID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublicAt", OLD."SeasonEnd", OLD."SeasonID", OLD."SeasonName", OLD."SeasonStart", OLD."SignupsClose", OLD."SignupsOpen", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "Seasons" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "Seasons_History_Delete" AFTER DELETE ON "Seasons" FOR EACH ROW BEGIN
                INSERT INTO "SeasonsHistory" ("CaptainsLocked", "CreatedAt", "CreatedByID", "Division", "DraftEndedAt", "DraftStart", "DraftType", "Format", "GameVersionID", "HistoricalSourceID", "HistoricalSourceLinks", "HistoricalSourceUrl", "LeagueID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublicAt", "SeasonEnd", "SeasonID", "SeasonName", "SeasonStart", "SignupsClose", "SignupsOpen", "PeriodEnd") VALUES (OLD."CaptainsLocked", OLD."CreatedAt", OLD."CreatedByID", OLD."Division", OLD."DraftEndedAt", OLD."DraftStart", OLD."DraftType", OLD."Format", OLD."GameVersionID", OLD."HistoricalSourceID", OLD."HistoricalSourceLinks", OLD."HistoricalSourceUrl", OLD."LeagueID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublicAt", OLD."SeasonEnd", OLD."SeasonID", OLD."SeasonName", OLD."SeasonStart", OLD."SignupsClose", OLD."SignupsOpen", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);
    }
}
