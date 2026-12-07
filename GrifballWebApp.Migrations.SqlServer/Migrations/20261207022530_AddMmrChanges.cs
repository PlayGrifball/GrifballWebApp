using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261207022530_AddMmrChanges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MmrChanges",
            schema: "Auth",
            columns: table => new
            {
                MmrChangeID = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                UserID = table.Column<int>(type: "int", nullable: false),
                Reason = table.Column<int>(type: "int", nullable: false),
                MmrBefore = table.Column<int>(type: "int", nullable: false),
                MmrAfter = table.Column<int>(type: "int", nullable: false),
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
                table.PrimaryKey("PK_MmrChanges", x => x.MmrChangeID);
                table.CheckConstraint("CK_Auth_MmrChanges_Moves", "MmrBefore >= 0 AND MmrAfter >= 0 AND MmrBefore <> MmrAfter AND Reason IN (1, 2)");
                table.ForeignKey(
                    name: "FK_MmrChanges_Users_UserID",
                    column: x => x.UserID,
                    principalSchema: "Auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            })
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "MmrChangesHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Auth")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

        migrationBuilder.CreateIndex(
            name: "IX_MmrChanges_UserID",
            schema: "Auth",
            table: "MmrChanges",
            column: "UserID");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MmrChanges",
            schema: "Auth")
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "MmrChangesHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Auth")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");
    }
}
