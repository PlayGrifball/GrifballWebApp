using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261230143758_AddSeasonRules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SeasonRules",
            schema: "Event",
            columns: table => new
            {
                SeasonID = table.Column<int>(type: "integer", nullable: false),
                Content = table.Column<string>(type: "text", nullable: false, collation: "case_insensitive"),
                PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                Version = table.Column<Guid>(type: "uuid", nullable: false),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()")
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
                Content = table.Column<string>(type: "text", nullable: true, collation: "case_insensitive"),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                SeasonID = table.Column<int>(type: "integer", nullable: true),
                Version = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
            });

        migrationBuilder.CreateIndex(
            name: "IX_SeasonRulesHistory_SeasonID_PeriodEnd",
            schema: "Event",
            table: "SeasonRulesHistory",
            columns: new[] { "SeasonID", "PeriodEnd" });

        migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Event\".\"SeasonRules\"');");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Event\".\"SeasonRules\"');");

        migrationBuilder.DropTable(
            name: "SeasonRules",
            schema: "Event");

        migrationBuilder.DropTable(
            name: "SeasonRulesHistory",
            schema: "Event");
    }
}
