using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261216023937_MatchFilms : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MapCourtModels",
            schema: "Infinite",
            columns: table => new
            {
                MapAssetID = table.Column<Guid>(type: "uuid", nullable: false),
                MapVersionID = table.Column<Guid>(type: "uuid", nullable: false),
                State = table.Column<int>(type: "integer", nullable: false),
                RenderID = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "case_insensitive"),
                RequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                RenderedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RetryAfter = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true, collation: "case_insensitive"),
                Placed = table.Column<int>(type: "integer", nullable: false),
                Skipped = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MapCourtModels", x => new { x.MapAssetID, x.MapVersionID });
                table.CheckConstraint("CK_Infinite_MapCourtModels_KnownState", "\"State\" IN (1, 2, 3)");
            });

        migrationBuilder.CreateTable(
            name: "MatchFilms",
            schema: "Infinite",
            columns: table => new
            {
                MatchID = table.Column<Guid>(type: "uuid", nullable: false),
                State = table.Column<int>(type: "integer", nullable: false),
                CheckedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                RetryAfter = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true, collation: "case_insensitive"),
                SavedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                MajorVersion = table.Column<int>(type: "integer", nullable: true),
                MinorVersion = table.Column<int>(type: "integer", nullable: true),
                LengthMs = table.Column<int>(type: "integer", nullable: true),
                ChunkCount = table.Column<int>(type: "integer", nullable: false),
                Bytes = table.Column<long>(type: "bigint", nullable: false),
                ReplayState = table.Column<int>(type: "integer", nullable: false),
                Decoder = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true, collation: "case_insensitive"),
                DecodedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ReplayError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true, collation: "case_insensitive")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MatchFilms", x => x.MatchID);
                table.CheckConstraint("CK_Infinite_MatchFilms_KnownReplayState", "\"ReplayState\" IN (0, 1, 2, 3)");
                table.CheckConstraint("CK_Infinite_MatchFilms_KnownState", "\"State\" IN (1, 2, 3)");
                table.ForeignKey(
                    name: "FK_MatchFilms_Matches_MatchID",
                    column: x => x.MatchID,
                    principalSchema: "Infinite",
                    principalTable: "Matches",
                    principalColumn: "MatchID",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "MapCourtModelFiles",
            schema: "Infinite",
            columns: table => new
            {
                MapAssetID = table.Column<Guid>(type: "uuid", nullable: false),
                MapVersionID = table.Column<Guid>(type: "uuid", nullable: false),
                Content = table.Column<byte[]>(type: "bytea", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MapCourtModelFiles", x => new { x.MapAssetID, x.MapVersionID });
                table.ForeignKey(
                    name: "FK_MapCourtModelFiles_MapCourtModels_MapAssetID_MapVersionID",
                    columns: x => new { x.MapAssetID, x.MapVersionID },
                    principalSchema: "Infinite",
                    principalTable: "MapCourtModels",
                    principalColumns: new[] { "MapAssetID", "MapVersionID" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "MatchFilmChunks",
            schema: "Infinite",
            columns: table => new
            {
                MatchID = table.Column<Guid>(type: "uuid", nullable: false),
                Index = table.Column<int>(type: "integer", nullable: false),
                ChunkType = table.Column<int>(type: "integer", nullable: false),
                Content = table.Column<byte[]>(type: "bytea", nullable: false)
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
                MatchID = table.Column<Guid>(type: "uuid", nullable: false),
                Format = table.Column<int>(type: "integer", nullable: false),
                Content = table.Column<byte[]>(type: "bytea", nullable: false),
                Length = table.Column<int>(type: "integer", nullable: false),
                MapAssetID = table.Column<Guid>(type: "uuid", nullable: true),
                MapVersionID = table.Column<Guid>(type: "uuid", nullable: true),
                Court = table.Column<string>(type: "character varying(16000)", maxLength: 16000, nullable: true, collation: "case_insensitive")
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
            name: "MapCourtModelFiles",
            schema: "Infinite");

        migrationBuilder.DropTable(
            name: "MatchFilmChunks",
            schema: "Infinite");

        migrationBuilder.DropTable(
            name: "MatchReplays",
            schema: "Infinite");

        migrationBuilder.DropTable(
            name: "MapCourtModels",
            schema: "Infinite");

        migrationBuilder.DropTable(
            name: "MatchFilms",
            schema: "Infinite");
    }
}
