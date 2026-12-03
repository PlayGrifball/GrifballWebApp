using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations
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
                UPDATE "UserLogins" SET "UserId" = u."Id", "ModifiedAt" = strftime('%Y-%m-%d %H:%M:%f', 'now')
                FROM "Users" u
                WHERE u."IsDummyUser" = 0 AND "UserLogins"."UserId" <> u."Id"
                  AND (("UserLogins"."LoginProvider" = 'Xbox' AND "UserLogins"."ProviderKey" = CAST(u."XboxUserID" AS TEXT))
                    OR ("UserLogins"."LoginProvider" = 'Discord' AND "UserLogins"."ProviderKey" = CAST(u."DiscordUserID" AS TEXT)));
                """);
            // A user's main Xbox and Discord accounts are always ones they can sign in with (MainAccountLogins keeps it so from here
            // on): the logins of the real accounts that have one already. A typed gamertag counts (owner, 2026-12-02).
            migrationBuilder.Sql("""
                INSERT INTO "UserLogins" ("LoginProvider", "ProviderKey", "ProviderDisplayName", "UserId", "CreatedAt", "ModifiedAt")
                SELECT 'Xbox', CAST(u."XboxUserID" AS TEXT), 'Xbox', u."Id", strftime('%Y-%m-%d %H:%M:%f', 'now'), strftime('%Y-%m-%d %H:%M:%f', 'now')
                FROM "Users" u
                WHERE u."XboxUserID" IS NOT NULL AND u."IsDummyUser" = 0
                  AND NOT EXISTS (SELECT 1 FROM "UserLogins" l WHERE l."LoginProvider" = 'Xbox' AND l."ProviderKey" = CAST(u."XboxUserID" AS TEXT));
                INSERT INTO "UserLogins" ("LoginProvider", "ProviderKey", "ProviderDisplayName", "UserId", "CreatedAt", "ModifiedAt")
                SELECT 'Discord', CAST(u."DiscordUserID" AS TEXT), 'Discord', u."Id", strftime('%Y-%m-%d %H:%M:%f', 'now'), strftime('%Y-%m-%d %H:%M:%f', 'now')
                FROM "Users" u
                WHERE u."DiscordUserID" IS NOT NULL AND u."IsDummyUser" = 0
                  AND NOT EXISTS (SELECT 1 FROM "UserLogins" l WHERE l."LoginProvider" = 'Discord' AND l."ProviderKey" = CAST(u."DiscordUserID" AS TEXT));
                """);        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The logins stay: they are sign-ins like any other, and nothing says which of them this added
        }
    }
}
