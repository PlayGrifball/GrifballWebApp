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
            // A user's main Xbox and Discord accounts are always ones they can sign in with (MainAccountLogins keeps it so from here
            // on): the logins of the real accounts that have one already. A typed gamertag counts (owner, 2026-12-02).
            migrationBuilder.Sql("""
                INSERT INTO [Auth].[UserLogins] ([LoginProvider], [ProviderKey], [ProviderDisplayName], [UserId], [CreatedAt], [ModifiedAt])
                SELECT 'Xbox', CAST(u.[XboxUserID] AS nvarchar(450)), 'Xbox', u.[Id], SYSUTCDATETIME(), SYSUTCDATETIME()
                FROM [Auth].[Users] u
                WHERE u.[XboxUserID] IS NOT NULL AND u.[IsDummyUser] = 0
                  AND NOT EXISTS (SELECT 1 FROM [Auth].[UserLogins] l WHERE l.[LoginProvider] = 'Xbox' AND l.[ProviderKey] = CAST(u.[XboxUserID] AS nvarchar(450)));
                INSERT INTO [Auth].[UserLogins] ([LoginProvider], [ProviderKey], [ProviderDisplayName], [UserId], [CreatedAt], [ModifiedAt])
                SELECT 'Discord', CAST(u.[DiscordUserID] AS nvarchar(450)), 'Discord', u.[Id], SYSUTCDATETIME(), SYSUTCDATETIME()
                FROM [Auth].[Users] u
                WHERE u.[DiscordUserID] IS NOT NULL AND u.[IsDummyUser] = 0
                  AND NOT EXISTS (SELECT 1 FROM [Auth].[UserLogins] l WHERE l.[LoginProvider] = 'Discord' AND l.[ProviderKey] = CAST(u.[DiscordUserID] AS nvarchar(450)));
                """);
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
