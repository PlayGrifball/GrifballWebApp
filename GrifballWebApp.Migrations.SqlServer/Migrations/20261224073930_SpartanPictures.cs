using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261224073930_SpartanPictures : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "PicturesShared",
            schema: "Xbox",
            table: "UserSpartanFiles",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "SpartanPictures",
            schema: "Xbox",
            columns: table => new
            {
                Id = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                NamedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SpartanPictures", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "UserSpartanFilePictures",
            schema: "Xbox",
            columns: table => new
            {
                UserId = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                PictureId = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserSpartanFilePictures", x => new { x.UserId, x.Name, x.PictureId });
                table.ForeignKey(
                    name: "FK_UserSpartanFilePictures_SpartanPictures_PictureId",
                    column: x => x.PictureId,
                    principalSchema: "Xbox",
                    principalTable: "SpartanPictures",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UserSpartanFilePictures_UserSpartanFiles_UserId_Name",
                    columns: x => new { x.UserId, x.Name },
                    principalSchema: "Xbox",
                    principalTable: "UserSpartanFiles",
                    principalColumns: new[] { "UserId", "Name" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SpartanPictures_NamedAt",
            schema: "Xbox",
            table: "SpartanPictures",
            column: "NamedAt");

        migrationBuilder.CreateIndex(
            name: "IX_UserSpartanFilePictures_PictureId",
            schema: "Xbox",
            table: "UserSpartanFilePictures",
            column: "PictureId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "UserSpartanFilePictures",
            schema: "Xbox");

        migrationBuilder.DropTable(
            name: "SpartanPictures",
            schema: "Xbox");

        migrationBuilder.DropColumn(
            name: "PicturesShared",
            schema: "Xbox",
            table: "UserSpartanFiles");
    }
}
