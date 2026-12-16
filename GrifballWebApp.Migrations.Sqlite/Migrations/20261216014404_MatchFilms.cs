using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261216014404_MatchFilms : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MatchFilms",
            schema: "Infinite",
            columns: table => new
            {
                MatchID = table.Column<Guid>(type: "TEXT", nullable: false),
                State = table.Column<int>(type: "INTEGER", nullable: false),
                CheckedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                Attempts = table.Column<int>(type: "INTEGER", nullable: false),
                RetryAfter = table.Column<DateTime>(type: "TEXT", nullable: true),
                Error = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true, collation: "NOCASE"),
                SavedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                MajorVersion = table.Column<int>(type: "INTEGER", nullable: true),
                MinorVersion = table.Column<int>(type: "INTEGER", nullable: true),
                LengthMs = table.Column<int>(type: "INTEGER", nullable: true),
                ChunkCount = table.Column<int>(type: "INTEGER", nullable: false),
                Bytes = table.Column<long>(type: "INTEGER", nullable: false),
                ReplayState = table.Column<int>(type: "INTEGER", nullable: false),
                Decoder = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true, collation: "NOCASE"),
                DecodedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                ReplayError = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true, collation: "NOCASE")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MatchFilms", x => x.MatchID);
                table.CheckConstraint("CK_Infinite_MatchFilms_KnownReplayState", "ReplayState IN (0, 1, 2, 3)");
                table.CheckConstraint("CK_Infinite_MatchFilms_KnownState", "State IN (1, 2, 3)");
                table.ForeignKey(
                    name: "FK_MatchFilms_Matches_MatchID",
                    column: x => x.MatchID,
                    principalSchema: "Infinite",
                    principalTable: "Matches",
                    principalColumn: "MatchID",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "MatchFilmChunks",
            schema: "Infinite",
            columns: table => new
            {
                MatchID = table.Column<Guid>(type: "TEXT", nullable: false),
                Index = table.Column<int>(type: "INTEGER", nullable: false),
                ChunkType = table.Column<int>(type: "INTEGER", nullable: false),
                Content = table.Column<byte[]>(type: "BLOB", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MatchFilmChunks", x => new { x.MatchID, x.Index });
                table.ForeignKey(
                    name: "FK_MatchFilmChunks_MatchFilms_MatchID",
                    column: x => x.MatchID,
                    principalSchema: "Infinite",
                    principalTable: "MatchFilms",
                    principalColumn: "MatchID",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "MatchReplays",
            schema: "Infinite",
            columns: table => new
            {
                MatchID = table.Column<Guid>(type: "TEXT", nullable: false),
                Format = table.Column<int>(type: "INTEGER", nullable: false),
                Content = table.Column<byte[]>(type: "BLOB", nullable: false),
                Length = table.Column<int>(type: "INTEGER", nullable: false),
                MapAssetID = table.Column<Guid>(type: "TEXT", nullable: true),
                MapVersionID = table.Column<Guid>(type: "TEXT", nullable: true),
                Court = table.Column<string>(type: "TEXT", maxLength: 16000, nullable: true, collation: "NOCASE")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MatchReplays", x => x.MatchID);
                table.ForeignKey(
                    name: "FK_MatchReplays_MatchFilms_MatchID",
                    column: x => x.MatchID,
                    principalSchema: "Infinite",
                    principalTable: "MatchFilms",
                    principalColumn: "MatchID",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MatchFilms_State_Decoder",
            schema: "Infinite",
            table: "MatchFilms",
            columns: new[] { "State", "Decoder" });

        migrationBuilder.CreateIndex(
            name: "IX_MatchFilms_State_RetryAfter",
            schema: "Infinite",
            table: "MatchFilms",
            columns: new[] { "State", "RetryAfter" });

        migrationBuilder.CreateIndex(
            name: "IX_MatchReplays_MapAssetID_MapVersionID",
            schema: "Infinite",
            table: "MatchReplays",
            columns: new[] { "MapAssetID", "MapVersionID" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MatchFilmChunks",
            schema: "Infinite");

        migrationBuilder.DropTable(
            name: "MatchReplays",
            schema: "Infinite");

        migrationBuilder.DropTable(
            name: "MatchFilms",
            schema: "Infinite");
    }
}
