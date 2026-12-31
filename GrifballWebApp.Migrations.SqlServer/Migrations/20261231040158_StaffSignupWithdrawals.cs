using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261231040158_StaffSignupWithdrawals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Summary",
            schema: "Auth",
            table: "StaffActions",
            type: "nvarchar(700)",
            maxLength: 700,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(300)",
            oldMaxLength: 300);

        migrationBuilder.AddColumn<DateTime>(
            name: "DraftEndedAt",
            schema: "Event",
            table: "Seasons",
            type: "datetime2",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "SignupWithdrawals",
            schema: "Event",
            columns: table => new
            {
                SignupWithdrawalID = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                SeasonID = table.Column<int>(type: "int", nullable: false),
                UserID = table.Column<int>(type: "int", nullable: false),
                Timestamp = table.Column<DateTime>(type: "datetime2", nullable: false),
                Reason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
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
            })
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "SignupWithdrawalsHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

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
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SignupWithdrawals",
            schema: "Event")
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "SignupWithdrawalsHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "Event")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

        migrationBuilder.DropColumn(
            name: "DraftEndedAt",
            schema: "Event",
            table: "Seasons");

        migrationBuilder.AlterColumn<string>(
            name: "Summary",
            schema: "Auth",
            table: "StaffActions",
            type: "nvarchar(300)",
            maxLength: 300,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(700)",
            oldMaxLength: 700);
    }
}
