using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231040224_StaffSignupWithdrawals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Summary",
            schema: "Auth",
            table: "StaffActionsHistory",
            type: "character varying(700)",
            maxLength: 700,
            nullable: true,
            collation: "case_insensitive",
            oldClrType: typeof(string),
            oldType: "character varying(300)",
            oldMaxLength: 300,
            oldNullable: true,
            oldCollation: "case_insensitive");

        migrationBuilder.AlterColumn<string>(
            name: "Summary",
            schema: "Auth",
            table: "StaffActions",
            type: "character varying(700)",
            maxLength: 700,
            nullable: false,
            collation: "case_insensitive",
            oldClrType: typeof(string),
            oldType: "character varying(300)",
            oldMaxLength: 300,
            oldCollation: "case_insensitive");

        migrationBuilder.AddColumn<DateTime>(
            name: "DraftEndedAt",
            schema: "Event",
            table: "SeasonsHistory",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "DraftEndedAt",
            schema: "Event",
            table: "Seasons",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"Seasons\"');");

        migrationBuilder.CreateTable(
            name: "SignupWithdrawals",
            schema: "Event",
            columns: table => new
            {
                SignupWithdrawalID = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                SeasonID = table.Column<int>(type: "integer", nullable: false),
                UserID = table.Column<int>(type: "integer", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true, collation: "case_insensitive"),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()"),
                CreatedByID = table.Column<int>(type: "integer", nullable: true),
                ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CreatedByID = table.Column<int>(type: "integer", nullable: true),
                ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ModifiedByID = table.Column<int>(type: "integer", nullable: true),
                PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true, collation: "case_insensitive"),
                SeasonID = table.Column<int>(type: "integer", nullable: true),
                SignupWithdrawalID = table.Column<int>(type: "integer", nullable: true),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                UserID = table.Column<int>(type: "integer", nullable: true)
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

        migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Event\".\"SignupWithdrawals\"');");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Event\".\"SignupWithdrawals\"');");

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

        migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Event\".\"Seasons\"');");

        migrationBuilder.AlterColumn<string>(
            name: "Summary",
            schema: "Auth",
            table: "StaffActionsHistory",
            type: "character varying(300)",
            maxLength: 300,
            nullable: true,
            collation: "case_insensitive",
            oldClrType: typeof(string),
            oldType: "character varying(700)",
            oldMaxLength: 700,
            oldNullable: true,
            oldCollation: "case_insensitive");

        migrationBuilder.AlterColumn<string>(
            name: "Summary",
            schema: "Auth",
            table: "StaffActions",
            type: "character varying(300)",
            maxLength: 300,
            nullable: false,
            collation: "case_insensitive",
            oldClrType: typeof(string),
            oldType: "character varying(700)",
            oldMaxLength: 700,
            oldCollation: "case_insensitive");
    }
}
