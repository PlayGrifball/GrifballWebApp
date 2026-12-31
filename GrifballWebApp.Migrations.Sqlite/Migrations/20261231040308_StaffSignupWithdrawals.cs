using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261231040308_StaffSignupWithdrawals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "Seasons_History_Update";
            DROP TRIGGER IF EXISTS "Seasons_History_Delete";
            """);

        migrationBuilder.AddColumn<DateTime>(
            name: "DraftEndedAt",
            schema: "Event",
            table: "SeasonsHistory",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "DraftEndedAt",
            schema: "Event",
            table: "Seasons",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "SignupWithdrawals",
            schema: "Event",
            columns: table => new
            {
                SignupWithdrawalID = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                SeasonID = table.Column<int>(type: "INTEGER", nullable: false),
                UserID = table.Column<int>(type: "INTEGER", nullable: false),
                Timestamp = table.Column<DateTime>(type: "TEXT", nullable: false),
                Reason = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true, collation: "NOCASE"),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')"),
                CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignupWithdrawals", x => x.SignupWithdrawalID);
                table.ForeignKey(
                    name: "FK_SignupWithdrawals_Seasons_SeasonID",
                    column: x => x.SeasonID,
                    principalSchema: "Event",
                    principalTable: "Seasons",
                    principalColumn: "SeasonID",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_SignupWithdrawals_Users_UserID",
                    column: x => x.UserID,
                    principalSchema: "Auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SignupWithdrawalsHistory",
            schema: "Event",
            columns: table => new
            {
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                Reason = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true, collation: "NOCASE"),
                SeasonID = table.Column<int>(type: "INTEGER", nullable: true),
                SignupWithdrawalID = table.Column<int>(type: "INTEGER", nullable: true),
                Timestamp = table.Column<DateTime>(type: "TEXT", nullable: true),
                UserID = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateIndex(
            name: "IX_SignupWithdrawals_SeasonID",
            schema: "Event",
            table: "SignupWithdrawals",
            column: "SeasonID");

        migrationBuilder.CreateIndex(
            name: "IX_SignupWithdrawals_UserID_SeasonID",
            schema: "Event",
            table: "SignupWithdrawals",
            columns: new[] { "UserID", "SeasonID" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SignupWithdrawalsHistory_SeasonID_PeriodEnd",
            schema: "Event",
            table: "SignupWithdrawalsHistory",
            columns: new[] { "SeasonID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_SignupWithdrawalsHistory_SignupWithdrawalID_PeriodEnd",
            schema: "Event",
            table: "SignupWithdrawalsHistory",
            columns: new[] { "SignupWithdrawalID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_SignupWithdrawalsHistory_UserID_PeriodEnd",
            schema: "Event",
            table: "SignupWithdrawalsHistory",
            columns: new[] { "UserID", "PeriodEnd" });

        migrationBuilder.Sql("""
            CREATE TRIGGER "Seasons_History_Update" AFTER UPDATE ON "Seasons" FOR EACH ROW BEGIN
                INSERT INTO "SeasonsHistory" ("CaptainsLocked", "CreatedAt", "CreatedByID", "Division", "DraftEndedAt", "DraftStart", "Format", "GameVersionID", "HistoricalSourceID", "HistoricalSourceLinks", "HistoricalSourceUrl", "LeagueID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublicAt", "SeasonEnd", "SeasonID", "SeasonName", "SeasonStart", "SignupsClose", "SignupsOpen", "PeriodEnd") VALUES (OLD."CaptainsLocked", OLD."CreatedAt", OLD."CreatedByID", OLD."Division", OLD."DraftEndedAt", OLD."DraftStart", OLD."Format", OLD."GameVersionID", OLD."HistoricalSourceID", OLD."HistoricalSourceLinks", OLD."HistoricalSourceUrl", OLD."LeagueID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublicAt", OLD."SeasonEnd", OLD."SeasonID", OLD."SeasonName", OLD."SeasonStart", OLD."SignupsClose", OLD."SignupsOpen", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "Seasons" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "Seasons_History_Delete" AFTER DELETE ON "Seasons" FOR EACH ROW BEGIN
                INSERT INTO "SeasonsHistory" ("CaptainsLocked", "CreatedAt", "CreatedByID", "Division", "DraftEndedAt", "DraftStart", "Format", "GameVersionID", "HistoricalSourceID", "HistoricalSourceLinks", "HistoricalSourceUrl", "LeagueID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublicAt", "SeasonEnd", "SeasonID", "SeasonName", "SeasonStart", "SignupsClose", "SignupsOpen", "PeriodEnd") VALUES (OLD."CaptainsLocked", OLD."CreatedAt", OLD."CreatedByID", OLD."Division", OLD."DraftEndedAt", OLD."DraftStart", OLD."Format", OLD."GameVersionID", OLD."HistoricalSourceID", OLD."HistoricalSourceLinks", OLD."HistoricalSourceUrl", OLD."LeagueID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublicAt", OLD."SeasonEnd", OLD."SeasonID", OLD."SeasonName", OLD."SeasonStart", OLD."SignupsClose", OLD."SignupsOpen", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER "SignupWithdrawals_History_Update" AFTER UPDATE ON "SignupWithdrawals" FOR EACH ROW BEGIN
                INSERT INTO "SignupWithdrawalsHistory" ("CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "PeriodStart", "Reason", "SeasonID", "SignupWithdrawalID", "Timestamp", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."Reason", OLD."SeasonID", OLD."SignupWithdrawalID", OLD."Timestamp", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "SignupWithdrawals" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "SignupWithdrawals_History_Delete" AFTER DELETE ON "SignupWithdrawals" FOR EACH ROW BEGIN
                INSERT INTO "SignupWithdrawalsHistory" ("CreatedAt", "CreatedByID", "ModifiedAt", "ModifiedByID", "PeriodStart", "Reason", "SeasonID", "SignupWithdrawalID", "Timestamp", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."Reason", OLD."SeasonID", OLD."SignupWithdrawalID", OLD."Timestamp", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "Seasons_History_Update";
            DROP TRIGGER IF EXISTS "Seasons_History_Delete";
            """);

        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "SignupWithdrawals_History_Update";
            DROP TRIGGER IF EXISTS "SignupWithdrawals_History_Delete";
            """);

        migrationBuilder.DropTable(
            name: "SignupWithdrawals",
            schema: "Event");

        migrationBuilder.DropTable(
            name: "SignupWithdrawalsHistory",
            schema: "Event");

        migrationBuilder.DropColumn(
            name: "DraftEndedAt",
            schema: "Event",
            table: "SeasonsHistory");

        migrationBuilder.DropColumn(
            name: "DraftEndedAt",
            schema: "Event",
            table: "Seasons");

        migrationBuilder.Sql("""
            CREATE TRIGGER "Seasons_History_Update" AFTER UPDATE ON "Seasons" FOR EACH ROW BEGIN
                INSERT INTO "SeasonsHistory" ("CaptainsLocked", "CreatedAt", "CreatedByID", "Division", "DraftStart", "Format", "GameVersionID", "HistoricalSourceID", "HistoricalSourceLinks", "HistoricalSourceUrl", "LeagueID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublicAt", "SeasonEnd", "SeasonID", "SeasonName", "SeasonStart", "SignupsClose", "SignupsOpen", "PeriodEnd") VALUES (OLD."CaptainsLocked", OLD."CreatedAt", OLD."CreatedByID", OLD."Division", OLD."DraftStart", OLD."Format", OLD."GameVersionID", OLD."HistoricalSourceID", OLD."HistoricalSourceLinks", OLD."HistoricalSourceUrl", OLD."LeagueID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublicAt", OLD."SeasonEnd", OLD."SeasonID", OLD."SeasonName", OLD."SeasonStart", OLD."SignupsClose", OLD."SignupsOpen", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "Seasons" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "Seasons_History_Delete" AFTER DELETE ON "Seasons" FOR EACH ROW BEGIN
                INSERT INTO "SeasonsHistory" ("CaptainsLocked", "CreatedAt", "CreatedByID", "Division", "DraftStart", "Format", "GameVersionID", "HistoricalSourceID", "HistoricalSourceLinks", "HistoricalSourceUrl", "LeagueID", "ModifiedAt", "ModifiedByID", "PeriodStart", "PublicAt", "SeasonEnd", "SeasonID", "SeasonName", "SeasonStart", "SignupsClose", "SignupsOpen", "PeriodEnd") VALUES (OLD."CaptainsLocked", OLD."CreatedAt", OLD."CreatedByID", OLD."Division", OLD."DraftStart", OLD."Format", OLD."GameVersionID", OLD."HistoricalSourceID", OLD."HistoricalSourceLinks", OLD."HistoricalSourceUrl", OLD."LeagueID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."PublicAt", OLD."SeasonEnd", OLD."SeasonID", OLD."SeasonName", OLD."SeasonStart", OLD."SignupsClose", OLD."SignupsOpen", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);
    }
}
