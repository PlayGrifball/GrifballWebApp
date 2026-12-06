using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class StopRenamingToUnknown : Migration
{
    /// <summary>The weekly gamertag refresh once took Halo's "Unknown" (what it says for an account it cannot resolve) for a
    /// rename. Each account now called that, with a detected rename in its history, gets the gamertag of the latest such
    /// row back, and that row goes. Does nothing without such accounts, and nothing the second time.</summary>
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE #UnknownGamertags ([XboxUserID] bigint NOT NULL PRIMARY KEY, [HistoryID] int NOT NULL, [Gamertag] nvarchar(50) NOT NULL);

            INSERT INTO #UnknownGamertags ([XboxUserID], [HistoryID], [Gamertag])
            SELECT u.[XboxUserID], h.[XboxGamertagHistoryID], h.[Gamertag]
            FROM [Xbox].[XboxUsers] u
            JOIN [Xbox].[PastGamertags] h ON h.[XboxUserID] = u.[XboxUserID]
            WHERE UPPER(LTRIM(RTRIM(u.[Gamertag]))) = 'UNKNOWN'
              AND h.[Source] = 1
              AND h.[XboxGamertagHistoryID] = (
                  SELECT MAX(x.[XboxGamertagHistoryID]) FROM [Xbox].[PastGamertags] x WHERE x.[XboxUserID] = u.[XboxUserID] AND x.[Source] = 1
              );

            UPDATE [Xbox].[XboxUsers]
            SET [Gamertag] = (SELECT t.[Gamertag] FROM #UnknownGamertags t WHERE t.[XboxUserID] = [Xbox].[XboxUsers].[XboxUserID])
            WHERE [XboxUserID] IN (SELECT [XboxUserID] FROM #UnknownGamertags);

            DELETE FROM [Xbox].[PastGamertags] WHERE [XboxGamertagHistoryID] IN (SELECT [HistoryID] FROM #UnknownGamertags);

            DROP TABLE #UnknownGamertags;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The gamertags put back are not renamed to "Unknown" again on downgrade.
    }
}
