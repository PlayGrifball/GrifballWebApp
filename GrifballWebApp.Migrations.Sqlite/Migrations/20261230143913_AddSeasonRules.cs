using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261230143913_AddSeasonRules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SeasonRules",
            schema: "Event",
            columns: table => new
            {
                SeasonID = table.Column<int>(type: "INTEGER", nullable: false),
                Content = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                PublishedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                Version = table.Column<Guid>(type: "TEXT", nullable: false),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false, computedColumnSql: "'9999-12-31 23:59:59.9999999'", stored: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SeasonRules", x => x.SeasonID);
                table.ForeignKey(
                    name: "FK_SeasonRules_Seasons_SeasonID",
                    column: x => x.SeasonID,
                    principalSchema: "Event",
                    principalTable: "Seasons",
                    principalColumn: "SeasonID",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SeasonRulesHistory",
            schema: "Event",
            columns: table => new
            {
                Content = table.Column<string>(type: "TEXT", nullable: true, collation: "NOCASE"),
                PeriodEnd = table.Column<DateTime>(type: "TEXT", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "TEXT", nullable: false),
                PublishedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                SeasonID = table.Column<int>(type: "INTEGER", nullable: true),
                Version = table.Column<Guid>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateIndex(
            name: "IX_SeasonRulesHistory_SeasonID_PeriodEnd",
            schema: "Event",
            table: "SeasonRulesHistory",
            columns: new[] { "SeasonID", "PeriodEnd" });

        migrationBuilder.Sql("""
            CREATE TRIGGER "SeasonRules_History_Update" AFTER UPDATE ON "SeasonRules" FOR EACH ROW BEGIN
                INSERT INTO "SeasonRulesHistory" ("Content", "PeriodStart", "PublishedAt", "SeasonID", "Version", "PeriodEnd") VALUES (OLD."Content", OLD."PeriodStart", OLD."PublishedAt", OLD."SeasonID", OLD."Version", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
                UPDATE "SeasonRules" SET "PeriodStart" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.') WHERE rowid = NEW.rowid;
            END;
            CREATE TRIGGER "SeasonRules_History_Delete" AFTER DELETE ON "SeasonRules" FOR EACH ROW BEGIN
                INSERT INTO "SeasonRulesHistory" ("Content", "PeriodStart", "PublishedAt", "SeasonID", "Version", "PeriodEnd") VALUES (OLD."Content", OLD."PeriodStart", OLD."PublishedAt", OLD."SeasonID", OLD."Version", rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.'));
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "SeasonRules_History_Update";
            DROP TRIGGER IF EXISTS "SeasonRules_History_Delete";
            """);

        migrationBuilder.DropTable(
            name: "SeasonRules",
            schema: "Event");

        migrationBuilder.DropTable(
            name: "SeasonRulesHistory",
            schema: "Event");
    }
}
