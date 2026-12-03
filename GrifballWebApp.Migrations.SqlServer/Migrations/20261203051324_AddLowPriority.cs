using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class AddLowPriority : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "LowPriorityGames",
                schema: "Auth",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Auth_Users_LowPriorityGames",
                schema: "Auth",
                table: "Users",
                sql: "LowPriorityGames >= 0 AND LowPriorityGames <= 50");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Auth_Users_LowPriorityGames",
                schema: "Auth",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LowPriorityGames",
                schema: "Auth",
                table: "Users");
        }
    }
}
