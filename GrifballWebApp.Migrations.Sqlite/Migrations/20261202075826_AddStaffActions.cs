using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffActions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StaffActions",
                schema: "Auth",
                columns: table => new
                {
                    StaffActionID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ActorUserID = table.Column<int>(type: "INTEGER", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Action = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false, collation: "NOCASE"),
                    Summary = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false, collation: "NOCASE"),
                    Link = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true, collation: "NOCASE"),
                    PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                    PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffActions", x => x.StaffActionID);
                    table.ForeignKey(
                        name: "FK_StaffActions_Users_ActorUserID",
                        column: x => x.ActorUserID,
                        principalSchema: "Auth",
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StaffActionsHistory",
                schema: "Auth",
                columns: table => new
                {
                    Action = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true, collation: "NOCASE"),
                    ActorUserID = table.Column<int>(type: "INTEGER", nullable: true),
                    Link = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true, collation: "NOCASE"),
                    OccurredAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                    StaffActionID = table.Column<int>(type: "INTEGER", nullable: true),
                    Summary = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true, collation: "NOCASE")
                },
                constraints: table =>
                {
                });

            migrationBuilder.CreateIndex(
                name: "IX_StaffActions_ActorUserID",
                schema: "Auth",
                table: "StaffActions",
                column: "ActorUserID");

            migrationBuilder.CreateIndex(
                name: "IX_StaffActions_OccurredAt",
                schema: "Auth",
                table: "StaffActions",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_StaffActionsHistory_ActorUserID_PeriodEnd",
                schema: "Auth",
                table: "StaffActionsHistory",
                columns: new[] { "ActorUserID", "PeriodEnd" });

            migrationBuilder.CreateIndex(
                name: "IX_StaffActionsHistory_StaffActionID_PeriodEnd",
                schema: "Auth",
                table: "StaffActionsHistory",
                columns: new[] { "StaffActionID", "PeriodEnd" });

            migrationBuilder.Sql("""
                CREATE TRIGGER "StaffActions_History_Update" AFTER UPDATE ON "StaffActions" FOR EACH ROW BEGIN
                    INSERT INTO "StaffActionsHistory" ("Action", "ActorUserID", "Link", "OccurredAt", "PeriodStart", "StaffActionID", "Summary", "PeriodEnd") VALUES (OLD."Action", OLD."ActorUserID", OLD."Link", OLD."OccurredAt", OLD."PeriodStart", OLD."StaffActionID", OLD."Summary", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                    UPDATE "StaffActions" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
                END;
                CREATE TRIGGER "StaffActions_History_Delete" AFTER DELETE ON "StaffActions" FOR EACH ROW BEGIN
                    INSERT INTO "StaffActionsHistory" ("Action", "ActorUserID", "Link", "OccurredAt", "PeriodStart", "StaffActionID", "Summary", "PeriodEnd") VALUES (OLD."Action", OLD."ActorUserID", OLD."Link", OLD."OccurredAt", OLD."PeriodStart", OLD."StaffActionID", OLD."Summary", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "StaffActions_History_Update";
                DROP TRIGGER IF EXISTS "StaffActions_History_Delete";
                """);

            migrationBuilder.DropTable(
                name: "StaffActions",
                schema: "Auth");

            migrationBuilder.DropTable(
                name: "StaffActionsHistory",
                schema: "Auth");
        }
    }
}
