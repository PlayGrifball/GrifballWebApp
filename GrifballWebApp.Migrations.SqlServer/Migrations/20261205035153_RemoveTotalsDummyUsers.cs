using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261205035153_RemoveTotalsDummyUsers : Migration
{
    /// <summary>The spreadsheet summary labels imported as players, as placeholders' normalized user names: each label plain, with a
    /// colon, or with a note in parentheses, and the banners that begin with one.</summary>
    private static string LabelFilter()
    {
        string[] prefixes = ["", "SUB ", "SUB-", "SUB", "TEAM ", "TEAM", "GRAND ", "GRAND-", "GRAND", "LEAGUE ", "LEAGUE", "SEASON ", "COMBINED ", "OVERALL ", "PLAYOFF ", "PLAYOFFS ", "REGULAR SEASON "];
        string[] words = ["TOTAL", "TOTALS", "AVERAGE", "AVERAGES"];
        var labels = prefixes.SelectMany(p => words.Select(w => p + w))
            .Concat(["TEAM STATS", "TOTAL KILLS", "TOTAL DEATHS", "TOTAL GAMES", "TOTAL STATS", "TOTAL SCORE", "TOTAL COST",
                "LEAGUE TOTALS PER MINUTE", "LEAGUE TOTALS PER GAME", "TOTALS PER MINUTE", "TOTALS PER GAME"])
            .ToList();
        var exact = string.Join(", ", labels.SelectMany(l => new[] { l, l + ":" }).Select(l => $"'HISTORICAL:{l}'"));
        // A banner's colon or dash is followed by a space: "historical:Total:<xuid>" is an account's own placeholder, not one
        var starts = labels.SelectMany(l => new[] { l + " (", l + "(", l + ": ", l + " - " })
            .Concat(["TOTAL STATS ", "TOTALS FOR ", "AVERAGES FOR ", "TOTAL FOR TEAM "])
            .Concat(prefixes.Where(p => p.Length > 0).Select(p => p + "TOTALS FOR "));
        return $"[NormalizedUserName] IN ({exact}) OR " + string.Join(" OR ", starts.Select(s => $"[NormalizedUserName] LIKE 'HISTORICAL:{s}%'"));
    }

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql($$"""
            CREATE TABLE #TotalsDummyUsers ([Id] int NOT NULL PRIMARY KEY);

            INSERT INTO #TotalsDummyUsers ([Id])
            SELECT [Id]
            FROM [Auth].[Users]
            WHERE [IsDummyUser] = 1
              AND [XboxUserID] IS NULL
              AND [DiscordUserID] IS NULL
              AND [NormalizedUserName] IS NOT NULL
              AND (
                  {{LabelFilter()}}
              )
              AND [Email] IS NULL
                  AND [PasswordHash] IS NULL
                  AND [LockoutEnd] IS NULL
                  AND NOT EXISTS (SELECT 1 FROM [Auth].[UserLogins] x WHERE x.[UserId] = [Auth].[Users].[Id])
                  AND NOT EXISTS (SELECT 1 FROM [Auth].[UserRoles] x WHERE x.[UserId] = [Auth].[Users].[Id])
                  AND NOT EXISTS (SELECT 1 FROM [Auth].[UserClaims] x WHERE x.[UserId] = [Auth].[Users].[Id])
                  AND NOT EXISTS (SELECT 1 FROM [Auth].[UserTokens] x WHERE x.[UserId] = [Auth].[Users].[Id])
                  AND NOT EXISTS (SELECT 1 FROM [Auth].[PasswordResetLinks] x WHERE x.[UserId] = [Auth].[Users].[Id])
                  AND NOT EXISTS (SELECT 1 FROM [Auth].[UserMerges] x WHERE x.[TargetUserID] = [Auth].[Users].[Id])
              ;

            IF EXISTS (SELECT 1 FROM #TotalsDummyUsers)
            BEGIN
                UPDATE [Event].[Teams]
                SET [CaptainID] = NULL
                WHERE [CaptainID] IN (
                    SELECT [TeamPlayerID] FROM [Event].[TeamPlayers] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers)
                );

                DELETE FROM [Event].[TeamPlayers] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);

                DELETE FROM [Matchmaking].[MatchedKickVotes]
                WHERE [KickMatchedPlayerId] IN (SELECT [Id] FROM [Matchmaking].[MatchedPlayers] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers))
                   OR [VoterMatchedPlayerId] IN (SELECT [Id] FROM [Matchmaking].[MatchedPlayers] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers));
                DELETE FROM [Matchmaking].[MatchedWinnerVotes]
                WHERE [MatchedPlayerId] IN (SELECT [Id] FROM [Matchmaking].[MatchedPlayers] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers));
                DELETE FROM [Matchmaking].[MatchedPlayers] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);

                DELETE FROM [Event].[MatchReschedules]
                WHERE [RequestedByUserID] IN (SELECT [Id] FROM #TotalsDummyUsers)
                   OR [ApprovedByUserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Auth].[StaffActions] WHERE [ActorUserID] IN (SELECT [Id] FROM #TotalsDummyUsers);

                DELETE FROM [Event].[SignupAvailability]
                WHERE [SeasonSignupID] IN (SELECT [SeasonSignupID] FROM [Event].[SeasonSignups] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers));
                DELETE FROM [Event].[SeasonSignups] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);

                DELETE FROM [Xbox].[UserSpartanFiles] WHERE [UserId] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Xbox].[UserSpartanRenders] WHERE [UserId] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Xbox].[UserSpartans] WHERE [UserId] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Xbox].[XuidLookups] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);

                DELETE FROM [Event].[GamertagClaims]
                WHERE [PlaceholderUserID] IN (SELECT [Id] FROM #TotalsDummyUsers)
                   OR [ClaimantUserID] IN (SELECT [Id] FROM #TotalsDummyUsers)
                   OR [DecidedByUserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Event].[StatFlags]
                WHERE [PlayerUserID] IN (SELECT [Id] FROM #TotalsDummyUsers)
                   OR [DismissedByUserID] IN (SELECT [Id] FROM #TotalsDummyUsers);

                DELETE FROM [Event].[PlayerSeasonStats] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Event].[PlayerChampionships] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Event].[SeasonAwards] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Matchmaking].[PlayerStats] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Matchmaking].[LadderRanks] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Matchmaking].[PlayerStrikes]
                WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers)
                   OR [GivenByUserID] IN (SELECT [Id] FROM #TotalsDummyUsers)
                   OR [LiftedByUserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Matchmaking].[QueuedPlayers] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Recorded].[GameParticipants] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Auth].[DuplicateDismissals]
                WHERE [LowUserID] IN (SELECT [Id] FROM #TotalsDummyUsers)
                   OR [HighUserID] IN (SELECT [Id] FROM #TotalsDummyUsers)
                   OR [DismissedByUserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Other].[UserExperiences] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Auth].[MmrAdjustments]
                WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers)
                   OR [ByUserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Auth].[PasswordResetLinks] WHERE [UserId] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Auth].[UserClaims] WHERE [UserId] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Auth].[UserLogins] WHERE [UserId] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Auth].[UserRoles] WHERE [UserId] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Auth].[UserTokens] WHERE [UserId] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Auth].[ChatChoices] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);
                DELETE FROM [Auth].[ChatMonths] WHERE [UserID] IN (SELECT [Id] FROM #TotalsDummyUsers);

                DELETE FROM [Auth].[Users] WHERE [Id] IN (SELECT [Id] FROM #TotalsDummyUsers);
            END

            DROP TABLE #TotalsDummyUsers;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Removed summary/totals placeholder users are not recreated on downgrade.
    }
}
