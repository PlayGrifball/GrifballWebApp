using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class StopRenamingToUnknown : Migration
{
    /// <summary>The weekly gamertag refresh once took Halo's "Unknown" (what it says for an account it cannot resolve) for a
    /// rename. Each account now called that gets back the gamertag it last had: the history row seen last (any source, never one
    /// named Unknown, ties by id), deleted when the rename created it (a detected rename); with none to restore it is left as it is.
    /// Every account called Unknown is marked as no longer resolving, and the detected renames to Unknown are removed from
    /// the history. Does nothing without such accounts, and nothing the second time.</summary>
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "XboxUserGamertagChecks",
            schema: "Xbox",
            columns: table => new
            {
                XboxUserID = table.Column<long>(type: "bigint", nullable: false),
                CheckedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                NoLongerResolves = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_XboxUserGamertagChecks", x => x.XboxUserID);
                table.ForeignKey(
                    name: "FK_XboxUserGamertagChecks_XboxUsers_XboxUserID",
                    column: x => x.XboxUserID,
                    principalSchema: "Xbox",
                    principalTable: "XboxUsers",
                    principalColumn: "XboxUserID",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.Sql("""
            CREATE TABLE #UnknownGamertags ([XboxUserID] bigint NOT NULL PRIMARY KEY, [HistoryID] int NULL, [Gamertag] nvarchar(max) NULL);

            INSERT INTO #UnknownGamertags ([XboxUserID], [HistoryID], [Gamertag])
            SELECT u.[XboxUserID], h.[XboxGamertagHistoryID], h.[Gamertag]
            FROM [Xbox].[XboxUsers] u
            OUTER APPLY (
                SELECT TOP 1 x.[XboxGamertagHistoryID], x.[Gamertag]
                FROM [Xbox].[PastGamertags] x
                WHERE x.[XboxUserID] = u.[XboxUserID] AND x.[NormalizedGamertag] <> 'UNKNOWN'
                ORDER BY CASE WHEN x.[LastSeen] IS NULL THEN 1 ELSE 0 END, x.[LastSeen] DESC, x.[XboxGamertagHistoryID] DESC
            ) h
            WHERE UPPER(LTRIM(RTRIM(u.[Gamertag]))) = 'UNKNOWN';

            UPDATE [Xbox].[XboxUsers]
            SET [Gamertag] = (SELECT t.[Gamertag] FROM #UnknownGamertags t WHERE t.[XboxUserID] = [Xbox].[XboxUsers].[XboxUserID])
            WHERE [XboxUserID] IN (SELECT [XboxUserID] FROM #UnknownGamertags WHERE [HistoryID] IS NOT NULL);

            DELETE FROM [Xbox].[PastGamertags]
            WHERE [Source] = 1 AND [XboxGamertagHistoryID] IN (SELECT [HistoryID] FROM #UnknownGamertags WHERE [HistoryID] IS NOT NULL);

            DELETE FROM [Xbox].[PastGamertags] WHERE [Source] = 1 AND [NormalizedGamertag] = 'UNKNOWN';

            INSERT INTO [Xbox].[XboxUserGamertagChecks] ([XboxUserID], [CheckedAt], [NoLongerResolves])
            SELECT t.[XboxUserID], SYSUTCDATETIME(), 1 FROM #UnknownGamertags t
            WHERE NOT EXISTS (SELECT 1 FROM [Xbox].[XboxUserGamertagChecks] c WHERE c.[XboxUserID] = t.[XboxUserID]);

            UPDATE [Xbox].[XboxUserGamertagChecks] SET [NoLongerResolves] = 1 WHERE [XboxUserID] IN (SELECT [XboxUserID] FROM #UnknownGamertags);

            DROP TABLE #UnknownGamertags;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "XboxUserGamertagChecks",
            schema: "Xbox");
    }
}
