using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations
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
                table: "Users",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "XboxVerifiedAt",
                schema: "Auth",
                table: "Users",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Auth_Users_XboxVerificationOfATie",
                schema: "Auth",
                table: "Users",
                sql: "(XboxVerification IS NULL AND XboxVerifiedAt IS NULL) OR (XboxVerification IN (1, 2) AND XboxVerifiedAt IS NOT NULL AND XboxUserID IS NOT NULL)");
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
                table: "Users");

            migrationBuilder.DropColumn(
                name: "XboxVerifiedAt",
                schema: "Auth",
                table: "Users");
        }
    }
}
