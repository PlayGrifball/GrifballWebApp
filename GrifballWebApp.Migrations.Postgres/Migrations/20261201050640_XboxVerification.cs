using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class XboxVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "XboxVerification",
                schema: "Auth",
                table: "UsersHistory",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "XboxVerifiedAt",
                schema: "Auth",
                table: "UsersHistory",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "XboxVerification",
                schema: "Auth",
                table: "Users",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "XboxVerifiedAt",
                schema: "Auth",
                table: "Users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Auth\".\"Users\"');");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Auth_Users_XboxVerificationOfATie",
                schema: "Auth",
                table: "Users",
                sql: "(\"XboxVerification\" IS NULL AND \"XboxVerifiedAt\" IS NULL) OR (\"XboxVerification\" IN (1, 2) AND \"XboxVerifiedAt\" IS NOT NULL AND \"XboxUserID\" IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Auth_Users_XboxVerificationOfATie",
                schema: "Auth",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "XboxVerification",
                schema: "Auth",
                table: "UsersHistory");

            migrationBuilder.DropColumn(
                name: "XboxVerifiedAt",
                schema: "Auth",
                table: "UsersHistory");

            migrationBuilder.DropColumn(
                name: "XboxVerification",
                schema: "Auth",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "XboxVerifiedAt",
                schema: "Auth",
                table: "Users");

            migrationBuilder.Sql("CALL public.grif_refresh_versioning('\"Auth\".\"Users\"');");
        }
    }
}
