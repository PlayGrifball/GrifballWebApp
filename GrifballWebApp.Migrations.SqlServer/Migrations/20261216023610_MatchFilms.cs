using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261216023610_MatchFilms : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MapCourtModels",
            schema: "Infinite",
            columns: table => new
            {
                MapAssetID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MapVersionID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                State = table.Column<int>(type: "int", nullable: false),
                RenderID = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                RenderedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                RetryAfter = table.Column<DateTime>(type: "datetime2", nullable: true),
                Error = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Placed = table.Column<int>(type: "int", nullable: false),
                Skipped = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MapCourtModels", x => new { x.MapAssetID, x.MapVersionID });
                table.CheckConstraint("CK_Infinite_MapCourtModels_KnownState", "State IN (1, 2, 3)");
            });

        migrationBuilder.CreateTable(
            name: "MatchFilms",
            schema: "Infinite",
            columns: table => new
            {
                MatchID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                State = table.Column<int>(type: "int", nullable: false),
                CheckedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                Attempts = table.Column<int>(type: "int", nullable: false),
                RetryAfter = table.Column<DateTime>(type: "datetime2", nullable: true),
                Error = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                SavedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                MajorVersion = table.Column<int>(type: "int", nullable: true),
                MinorVersion = table.Column<int>(type: "int", nullable: true),
                LengthMs = table.Column<int>(type: "int", nullable: true),
                ChunkCount = table.Column<int>(type: "int", nullable: false),
                Bytes = table.Column<long>(type: "bigint", nullable: false),
                ReplayState = table.Column<int>(type: "int", nullable: false),
                Decoder = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                DecodedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                ReplayError = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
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
            name: "MapCourtModelFiles",
            schema: "Infinite",
            columns: table => new
            {
                MapAssetID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MapVersionID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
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
                MatchID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Index = table.Column<int>(type: "int", nullable: false),
                ChunkType = table.Column<int>(type: "int", nullable: false),
                Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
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
                MatchID = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Format = table.Column<int>(type: "int", nullable: false),
                Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                Length = table.Column<int>(type: "int", nullable: false),
                MapAssetID = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                MapVersionID = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Court = table.Column<string>(type: "nvarchar(max)", maxLength: 16000, nullable: true)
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
