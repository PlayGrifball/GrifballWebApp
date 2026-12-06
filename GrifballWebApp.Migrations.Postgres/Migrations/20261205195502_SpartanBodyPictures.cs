using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class SpartanBodyPictures : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_Auth_Users_KnownProfilePicture",
            schema: "Auth",
            table: "Users");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Auth_Users_KnownProfilePicture",
            schema: "Auth",
            table: "Users",
            sql: "\"ProfilePicture\" IN (0, 1, 2, 3, 4)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The choices going away show as the headshot, the default
        migrationBuilder.Sql("UPDATE \"Auth\".\"Users\" SET \"ProfilePicture\" = 2 WHERE \"ProfilePicture\" IN (3, 4);");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Auth_Users_KnownProfilePicture",
            schema: "Auth",
            table: "Users");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Auth_Users_KnownProfilePicture",
            schema: "Auth",
            table: "Users",
            sql: "\"ProfilePicture\" IN (0, 1, 2)");
    }
}
