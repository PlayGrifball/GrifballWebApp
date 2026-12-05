using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261205035234_RemoveTotalsDummyUsers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TEMP TABLE IF NOT EXISTS "_TotalsDummyUsers" ("Id" INTEGER PRIMARY KEY);
            DELETE FROM "_TotalsDummyUsers";

            INSERT INTO "_TotalsDummyUsers" ("Id")
            SELECT "Id"
            FROM "Users"
            WHERE "IsDummyUser" = 1
              AND "XboxUserID" IS NULL
              AND "DiscordUserID" IS NULL
              AND "NormalizedUserName" IS NOT NULL
              AND (
                  UPPER("NormalizedUserName") IN (
                      'HISTORICAL:TOTAL', 'HISTORICAL:TOTALS', 'HISTORICAL:TOTAL:', 'HISTORICAL:TOTALS:',
                      'HISTORICAL:AVERAGE', 'HISTORICAL:AVERAGES', 'HISTORICAL:AVERAGE:', 'HISTORICAL:AVERAGES:',
                      'HISTORICAL:SUBTOTAL', 'HISTORICAL:SUBTOTALS', 'HISTORICAL:SUB TOTAL', 'HISTORICAL:SUB TOTALS',
                      'HISTORICAL:SUB-TOTAL', 'HISTORICAL:SUB-TOTALS', 'HISTORICAL:SUB AVERAGE', 'HISTORICAL:SUB AVERAGES',
                      'HISTORICAL:SUBAVERAGE', 'HISTORICAL:SUBAVERAGES',
                      'HISTORICAL:TEAM TOTAL', 'HISTORICAL:TEAM TOTALS', 'HISTORICAL:TEAM AVERAGE', 'HISTORICAL:TEAM AVERAGES',
                      'HISTORICAL:GRAND TOTAL', 'HISTORICAL:GRAND TOTALS', 'HISTORICAL:GRAND-TOTAL', 'HISTORICAL:GRAND-TOTALS',
                      'HISTORICAL:GRAND AVERAGE', 'HISTORICAL:GRAND AVERAGES',
                      'HISTORICAL:LEAGUE TOTAL', 'HISTORICAL:LEAGUE TOTALS', 'HISTORICAL:LEAGUE AVERAGE', 'HISTORICAL:LEAGUE AVERAGES',
                      'HISTORICAL:LEAGUE AVERAGE:', 'HISTORICAL:LEAGUE AVERAGES:',
                      'HISTORICAL:LEAGUE TOTALS PER MINUTE', 'HISTORICAL:LEAGUE TOTALS PER GAME',
                      'HISTORICAL:SEASON TOTAL', 'HISTORICAL:SEASON TOTALS', 'HISTORICAL:SEASON AVERAGE', 'HISTORICAL:SEASON AVERAGES',
                      'HISTORICAL:COMBINED TOTAL', 'HISTORICAL:COMBINED TOTALS', 'HISTORICAL:COMBINED AVERAGE', 'HISTORICAL:COMBINED AVERAGES',
                      'HISTORICAL:OVERALL TOTAL', 'HISTORICAL:OVERALL TOTALS', 'HISTORICAL:OVERALL AVERAGE', 'HISTORICAL:OVERALL AVERAGES',
                      'HISTORICAL:PLAYOFF TOTAL', 'HISTORICAL:PLAYOFF TOTALS', 'HISTORICAL:PLAYOFF AVERAGE', 'HISTORICAL:PLAYOFF AVERAGES',
                      'HISTORICAL:PLAYOFFS TOTAL', 'HISTORICAL:PLAYOFFS TOTALS', 'HISTORICAL:PLAYOFFS AVERAGE', 'HISTORICAL:PLAYOFFS AVERAGES',
                      'HISTORICAL:REGULAR SEASON TOTAL', 'HISTORICAL:REGULAR SEASON TOTALS',
                      'HISTORICAL:REGULAR SEASON AVERAGE', 'HISTORICAL:REGULAR SEASON AVERAGES',
                      'HISTORICAL:TEAM STATS', 'HISTORICAL:TOTAL KILLS', 'HISTORICAL:TOTAL DEATHS',
                      'HISTORICAL:TOTAL GAMES', 'HISTORICAL:TOTAL STATS', 'HISTORICAL:TOTAL SCORE', 'HISTORICAL:TOTAL COST'
                  )
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TOTAL STATS %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TOTAL STATS:%'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TOTALS FOR %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TOTAL FOR %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TOTAL:%'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TOTALS:%'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TOTAL - %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TOTALS - %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TEAM TOTAL FOR %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TEAM TOTALS FOR %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TEAM TOTAL - %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TEAM TOTALS - %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TEAM TOTAL:%'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TEAM TOTALS:%'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:GRAND TOTAL FOR %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:GRAND TOTALS FOR %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:GRAND TOTAL - %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:GRAND TOTALS - %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:GRAND TOTAL:%'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:GRAND TOTALS:%'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:SEASON TOTALS FOR %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:SEASON TOTALS - %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:PLAYOFF TOTALS FOR %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:PLAYOFF TOTALS - %'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TOTAL (%'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TOTALS (%'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:SUBTOTAL (%'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:SUBTOTAL(%'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TEAM TOTAL (%'
                  OR UPPER("NormalizedUserName") LIKE 'HISTORICAL:TEAM TOTALS (%'
              );

            UPDATE "Teams"
            SET "CaptainID" = NULL
            WHERE "CaptainID" IN (
                SELECT "TeamPlayerID" FROM "TeamPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
            );

            DELETE FROM "TeamPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DELETE FROM "MatchedKickVotes"
            WHERE "KickMatchedPlayerId" IN (SELECT "Id" FROM "MatchedPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers"))
               OR "VoterMatchedPlayerId" IN (SELECT "Id" FROM "MatchedPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers"));
            DELETE FROM "MatchedWinnerVotes"
            WHERE "MatchedPlayerId" IN (SELECT "Id" FROM "MatchedPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers"));
            DELETE FROM "MatchedPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DELETE FROM "MatchReschedules"
            WHERE "RequestedByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "ApprovedByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "StaffActions" WHERE "ActorUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "HistoricalProvenance"
            WHERE "Entity" = 'User'
              AND "EntityKey" IN (SELECT CAST("Id" AS TEXT) FROM "_TotalsDummyUsers");

            DELETE FROM "SignupAvailability"
            WHERE "SeasonSignupID" IN (SELECT "SeasonSignupID" FROM "SeasonSignups" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers"));
            DELETE FROM "SeasonSignups" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DELETE FROM "UserSpartanFiles" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "UserSpartanRenders" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "UserSpartans" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "XuidLookups" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DELETE FROM "GamertagClaims"
            WHERE "PlaceholderUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "ClaimantUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "DecidedByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "StatFlags"
            WHERE "PlayerUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "DismissedByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "UserMerges"
            WHERE "SourceUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "TargetUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "TriggeredByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "UndoneByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DELETE FROM "PlayerSeasonStats" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "PlayerChampionships" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "SeasonAwards" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "PlayerStats" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "LadderRanks" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "PlayerStrikes"
            WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "GivenByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "LiftedByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "QueuedPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "GameParticipants" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "DuplicateDismissals"
            WHERE "LowUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "HighUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "DismissedByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "UserExperiences" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "MmrAdjustments"
            WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "ByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "PasswordResetLinks" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "UserClaims" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "UserLogins" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "UserRoles" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "UserTokens" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "ChatChoices" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "ChatMonths" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DELETE FROM "Users" WHERE "Id" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DROP TABLE "_TotalsDummyUsers";
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Removed summary/totals placeholder users are not recreated on downgrade.
    }
}
