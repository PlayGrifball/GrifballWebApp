using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations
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
                    StaffActionID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ActorUserID = table.Column<int>(type: "integer", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, collation: "case_insensitive"),
                    Summary = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false, collation: "case_insensitive"),
                    Link = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true, collation: "case_insensitive"),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, computedColumnSql: "'infinity'::timestamp with time zone", stored: true),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "transaction_timestamp()")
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
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true, collation: "case_insensitive"),
                    ActorUserID = table.Column<int>(type: "integer", nullable: true),
                    Link = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true, collation: "case_insensitive"),
                    OccurredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StaffActionID = table.Column<int>(type: "integer", nullable: true),
                    Summary = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true, collation: "case_insensitive")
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

            migrationBuilder.Sql("CALL public.grif_enable_versioning('\"Auth\".\"StaffActions\"');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CALL public.grif_disable_versioning('\"Auth\".\"StaffActions\"');");

            migrationBuilder.DropTable(
                name: "StaffActions",
                schema: "Auth");

            migrationBuilder.DropTable(
                name: "StaffActionsHistory",
                schema: "Auth");
        }
    }
}
