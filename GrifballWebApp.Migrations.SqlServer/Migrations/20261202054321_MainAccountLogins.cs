using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class MainAccountLogins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A main account's sign-in that another user had goes to the user whose main it is (the bot linked a Discord account that
            // someone else signed in with): a main account is its own user's sign-in
            migrationBuilder.Sql("""
                UPDATE l SET l.[UserId] = u.[Id], l.[ModifiedAt] = SYSUTCDATETIME()
                FROM [Auth].[UserLogins] l
                JOIN [Auth].[Users] u ON (l.[LoginProvider] = 'Xbox' AND l.[ProviderKey] = CAST(u.[XboxUserID] AS nvarchar(450)))
                    OR (l.[LoginProvider] = 'Discord' AND l.[ProviderKey] = CAST(u.[DiscordUserID] AS nvarchar(450)))
                WHERE u.[IsDummyUser] = 0 AND l.[UserId] <> u.[Id];
                """);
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
                """);        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The logins stay: they are sign-ins like any other, and nothing says which of them this added
        }
    }
}
