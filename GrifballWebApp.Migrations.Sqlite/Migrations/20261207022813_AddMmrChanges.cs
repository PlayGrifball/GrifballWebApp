using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261207022813_AddMmrChanges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MmrChanges",
            schema: "Auth",
            columns: table => new
            {
                MmrChangeID = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                UserID = table.Column<int>(type: "INTEGER", nullable: false),
                Reason = table.Column<int>(type: "INTEGER", nullable: false),
                MmrBefore = table.Column<int>(type: "INTEGER", nullable: false),
                MmrAfter = table.Column<int>(type: "INTEGER", nullable: false),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')"),
                CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MmrChanges", x => x.MmrChangeID);
                table.CheckConstraint("CK_Auth_MmrChanges_Moves", "MmrBefore >= 0 AND MmrAfter >= 0 AND MmrBefore <> MmrAfter AND Reason IN (1, 2)");
                table.ForeignKey(
                    name: "FK_MmrChanges_Users_UserID",
                    column: x => x.UserID,
                    principalSchema: "Auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MmrChangesHistory",
            schema: "Auth",
            columns: table => new
            {
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                CreatedByID = table.Column<int>(type: "INTEGER", nullable: true),
                MmrAfter = table.Column<int>(type: "INTEGER", nullable: true),
                MmrBefore = table.Column<int>(type: "INTEGER", nullable: true),
                MmrChangeID = table.Column<int>(type: "INTEGER", nullable: true),
                ModifiedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                ModifiedByID = table.Column<int>(type: "INTEGER", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                Reason = table.Column<int>(type: "INTEGER", nullable: true),
                UserID = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateIndex(
            name: "IX_MmrChanges_UserID",
            schema: "Auth",
            table: "MmrChanges",
            column: "UserID");

        migrationBuilder.CreateIndex(
            name: "IX_MmrChangesHistory_MmrChangeID_PeriodEnd",
            schema: "Auth",
            table: "MmrChangesHistory",
            columns: new[] { "MmrChangeID", "PeriodEnd" });

        migrationBuilder.CreateIndex(
            name: "IX_MmrChangesHistory_UserID_PeriodEnd",
            schema: "Auth",
            table: "MmrChangesHistory",
            columns: new[] { "UserID", "PeriodEnd" });

        migrationBuilder.Sql("""
            CREATE TRIGGER "MmrChanges_History_Update" AFTER UPDATE ON "MmrChanges" FOR EACH ROW BEGIN
                INSERT INTO "MmrChangesHistory" ("CreatedAt", "CreatedByID", "MmrAfter", "MmrBefore", "MmrChangeID", "ModifiedAt", "ModifiedByID", "PeriodStart", "Reason", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."MmrAfter", OLD."MmrBefore", OLD."MmrChangeID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."Reason", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "MmrChanges" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "MmrChanges_History_Delete" AFTER DELETE ON "MmrChanges" FOR EACH ROW BEGIN
                INSERT INTO "MmrChangesHistory" ("CreatedAt", "CreatedByID", "MmrAfter", "MmrBefore", "MmrChangeID", "ModifiedAt", "ModifiedByID", "PeriodStart", "Reason", "UserID", "PeriodEnd") VALUES (OLD."CreatedAt", OLD."CreatedByID", OLD."MmrAfter", OLD."MmrBefore", OLD."MmrChangeID", OLD."ModifiedAt", OLD."ModifiedByID", OLD."PeriodStart", OLD."Reason", OLD."UserID", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "MmrChanges_History_Update";
            DROP TRIGGER IF EXISTS "MmrChanges_History_Delete";
            """);

        migrationBuilder.DropTable(
            name: "MmrChanges",
            schema: "Auth");

        migrationBuilder.DropTable(
            name: "MmrChangesHistory",
            schema: "Auth");
    }
}
