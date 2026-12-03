using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations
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
                UPDATE "Auth"."UserLogins" l SET "UserId" = u."Id", "ModifiedAt" = now()
                FROM "Auth"."Users" u
                WHERE u."IsDummyUser" = false AND l."UserId" <> u."Id"
                  AND ((l."LoginProvider" = 'Xbox' AND l."ProviderKey" = CAST(u."XboxUserID" AS text))
                    OR (l."LoginProvider" = 'Discord' AND l."ProviderKey" = CAST(u."DiscordUserID" AS text)));
                """);
            // A user's main Xbox and Discord accounts are always ones they can sign in with (MainAccountLogins keeps it so from here
            // on): the logins of the real accounts that have one already. A typed gamertag counts (owner, 2026-12-02).
            migrationBuilder.Sql("""
                INSERT INTO "Auth"."UserLogins" ("LoginProvider", "ProviderKey", "ProviderDisplayName", "UserId", "CreatedAt", "ModifiedAt")
                SELECT 'Xbox', CAST(u."XboxUserID" AS text), 'Xbox', u."Id", now(), now()
                FROM "Auth"."Users" u
                WHERE u."XboxUserID" IS NOT NULL AND u."IsDummyUser" = false
                  AND NOT EXISTS (SELECT 1 FROM "Auth"."UserLogins" l WHERE l."LoginProvider" = 'Xbox' AND l."ProviderKey" = CAST(u."XboxUserID" AS text));
                INSERT INTO "Auth"."UserLogins" ("LoginProvider", "ProviderKey", "ProviderDisplayName", "UserId", "CreatedAt", "ModifiedAt")
                SELECT 'Discord', CAST(u."DiscordUserID" AS text), 'Discord', u."Id", now(), now()
                FROM "Auth"."Users" u
                WHERE u."DiscordUserID" IS NOT NULL AND u."IsDummyUser" = false
                  AND NOT EXISTS (SELECT 1 FROM "Auth"."UserLogins" l WHERE l."LoginProvider" = 'Discord' AND l."ProviderKey" = CAST(u."DiscordUserID" AS text));
                """);        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The logins stay: they are sign-ins like any other, and nothing says which of them this added
        }
    }
}
