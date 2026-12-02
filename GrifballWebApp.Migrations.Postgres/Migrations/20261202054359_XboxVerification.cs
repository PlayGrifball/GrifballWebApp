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
