using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261207022649_AddMmrChanges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MmrChanges",
            schema: "Auth",
            columns: table => new
            {
                MmrChangeID = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                UserID = table.Column<int>(type: "integer", nullable: false),
                Reason = table.Column<int>(type: "integer", nullable: false),
                MmrBefore = table.Column<int>(type: "integer", nullable: false),
                MmrAfter = table.Column<int>(type: "integer", nullable: false),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()"),
                CreatedByID = table.Column<int>(type: "integer", nullable: true),
                ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MmrChanges", x => x.MmrChangeID);
                table.CheckConstraint("CK_Auth_MmrChanges_Moves", "\"MmrBefore\" >= 0 AND \"MmrAfter\" >= 0 AND \"MmrBefore\" <> \"MmrAfter\" AND \"Reason\" IN (1, 2)");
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
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CreatedByID = table.Column<int>(type: "integer", nullable: true),
                MmrAfter = table.Column<int>(type: "integer", nullable: true),
                MmrBefore = table.Column<int>(type: "integer", nullable: true),
                MmrChangeID = table.Column<int>(type: "integer", nullable: true),
                ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Reason = table.Column<int>(type: "integer", nullable: true),
                UserID = table.Column<int>(type: "integer", nullable: true)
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

        migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Auth\".\"MmrChanges\"');");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Auth\".\"MmrChanges\"');");

        migrationBuilder.DropTable(
            name: "MmrChanges",
            schema: "Auth");

        migrationBuilder.DropTable(
            name: "MmrChangesHistory",
            schema: "Auth");
    }
}
