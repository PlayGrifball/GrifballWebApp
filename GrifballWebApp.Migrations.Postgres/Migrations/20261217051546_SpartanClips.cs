using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261217051546_SpartanClips : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SpartanClips",
            schema: "Infinite",
            columns: table => new
            {
                WeaponClass = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, collation: "case_insensitive"),
                State = table.Column<int>(type: "integer", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, collation: "case_insensitive"),
                RendererETag = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true, collation: "case_insensitive"),
                FetchedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CheckedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RetryAfter = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true, collation: "case_insensitive")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SpartanClips", x => x.WeaponClass);
                table.CheckConstraint("CK_Infinite_SpartanClips_KnownState", "\"State\" IN (1, 2, 3)");
            });

        migrationBuilder.CreateTable(
            name: "SpartanClipFiles",
            schema: "Infinite",
            columns: table => new
            {
                WeaponClass = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, collation: "case_insensitive"),
                Content = table.Column<byte[]>(type: "bytea", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SpartanClipFiles", x => x.WeaponClass);
                table.ForeignKey(
                    name: "FK_SpartanClipFiles_SpartanClips_WeaponClass",
                    column: x => x.WeaponClass,
                    principalSchema: "Infinite",
                    principalTable: "SpartanClips",
                    principalColumn: "WeaponClass",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SpartanClipFiles",
            schema: "Infinite");

        migrationBuilder.DropTable(
            name: "SpartanClips",
            schema: "Infinite");
    }
}
