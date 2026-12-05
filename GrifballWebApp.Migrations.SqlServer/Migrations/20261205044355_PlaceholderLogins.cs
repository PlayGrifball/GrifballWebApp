using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class PlaceholderLogins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Placeholders have the logins of their main accounts too (owner, 2026-12-05), so their person can sign in and take them
            // over. An account somebody signs in with already stays theirs
            migrationBuilder.Sql("""
                INSERT INTO [Auth].[UserLogins] ([LoginProvider], [ProviderKey], [ProviderDisplayName], [UserId], [CreatedAt], [ModifiedAt])
                SELECT 'Xbox', CAST(u.[XboxUserID] AS nvarchar(450)), 'Xbox', u.[Id], SYSUTCDATETIME(), SYSUTCDATETIME()
                FROM [Auth].[Users] u
                WHERE u.[XboxUserID] IS NOT NULL AND u.[IsDummyUser] = 1
                  AND NOT EXISTS (SELECT 1 FROM [Auth].[UserLogins] l WHERE l.[LoginProvider] = 'Xbox' AND l.[ProviderKey] = CAST(u.[XboxUserID] AS nvarchar(450)));
                INSERT INTO [Auth].[UserLogins] ([LoginProvider], [ProviderKey], [ProviderDisplayName], [UserId], [CreatedAt], [ModifiedAt])
                SELECT 'Discord', CAST(u.[DiscordUserID] AS nvarchar(450)), 'Discord', u.[Id], SYSUTCDATETIME(), SYSUTCDATETIME()
                FROM [Auth].[Users] u
                WHERE u.[DiscordUserID] IS NOT NULL AND u.[IsDummyUser] = 1
                  AND NOT EXISTS (SELECT 1 FROM [Auth].[UserLogins] l WHERE l.[LoginProvider] = 'Discord' AND l.[ProviderKey] = CAST(u.[DiscordUserID] AS nvarchar(450)));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The logins stay: they are sign-ins like any other, and nothing says which of them this added
        }
    }
}
