using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261205035157_RemoveTotalsDummyUsers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TEMP TABLE IF NOT EXISTS "_TotalsDummyUsers" ("Id" integer PRIMARY KEY);
            DELETE FROM "_TotalsDummyUsers";

            INSERT INTO "_TotalsDummyUsers" ("Id")
            SELECT "Id"
            FROM "Auth"."Users"
            WHERE "IsDummyUser" = true
              AND "XboxUserID" IS NULL
              AND "DiscordUserID" IS NULL
              AND "NormalizedUserName" IS NOT NULL
              AND (
                  "NormalizedUserName" IN (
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
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TOTAL STATS %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TOTAL STATS:%'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TOTALS FOR %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TOTAL FOR %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TOTAL:%'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TOTALS:%'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TOTAL - %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TOTALS - %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TEAM TOTAL FOR %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TEAM TOTALS FOR %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TEAM TOTAL - %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TEAM TOTALS - %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TEAM TOTAL:%'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TEAM TOTALS:%'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:GRAND TOTAL FOR %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:GRAND TOTALS FOR %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:GRAND TOTAL - %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:GRAND TOTALS - %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:GRAND TOTAL:%'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:GRAND TOTALS:%'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:SEASON TOTALS FOR %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:SEASON TOTALS - %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:PLAYOFF TOTALS FOR %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:PLAYOFF TOTALS - %'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TOTAL (%'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TOTALS (%'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:SUBTOTAL (%'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:SUBTOTAL(%'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TEAM TOTAL (%'
                  OR "NormalizedUserName" LIKE 'HISTORICAL:TEAM TOTALS (%'
              );

            UPDATE "Event"."Teams"
            SET "CaptainID" = NULL
            WHERE "CaptainID" IN (
                SELECT "TeamPlayerID" FROM "Event"."TeamPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
            );

            DELETE FROM "Event"."TeamPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DELETE FROM "Matchmaking"."MatchedKickVotes"
            WHERE "KickMatchedPlayerId" IN (SELECT "Id" FROM "Matchmaking"."MatchedPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers"))
               OR "VoterMatchedPlayerId" IN (SELECT "Id" FROM "Matchmaking"."MatchedPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers"));
            DELETE FROM "Matchmaking"."MatchedWinnerVotes"
            WHERE "MatchedPlayerId" IN (SELECT "Id" FROM "Matchmaking"."MatchedPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers"));
            DELETE FROM "Matchmaking"."MatchedPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DELETE FROM "Event"."MatchReschedules"
            WHERE "RequestedByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "ApprovedByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Auth"."StaffActions" WHERE "ActorUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Event"."HistoricalProvenance"
            WHERE "Entity" = 'User'
              AND "EntityKey" IN (SELECT CAST("Id" AS text) FROM "_TotalsDummyUsers");

            DELETE FROM "Event"."SignupAvailability"
            WHERE "SeasonSignupID" IN (SELECT "SeasonSignupID" FROM "Event"."SeasonSignups" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers"));
            DELETE FROM "Event"."SeasonSignups" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DELETE FROM "Xbox"."UserSpartanFiles" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Xbox"."UserSpartanRenders" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Xbox"."UserSpartans" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Xbox"."XuidLookups" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DELETE FROM "Event"."GamertagClaims"
            WHERE "PlaceholderUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "ClaimantUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "DecidedByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Event"."StatFlags"
            WHERE "PlayerUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "DismissedByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Auth"."UserMerges"
            WHERE "SourceUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "TargetUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "TriggeredByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "UndoneByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DELETE FROM "Event"."PlayerSeasonStats" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Event"."PlayerChampionships" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Event"."SeasonAwards" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Matchmaking"."PlayerStats" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Matchmaking"."LadderRanks" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Matchmaking"."PlayerStrikes"
            WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "GivenByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "LiftedByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Matchmaking"."QueuedPlayers" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Recorded"."GameParticipants" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Auth"."DuplicateDismissals"
            WHERE "LowUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "HighUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "DismissedByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Other"."UserExperiences" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Auth"."MmrAdjustments"
            WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers")
               OR "ByUserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Auth"."PasswordResetLinks" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Auth"."UserClaims" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Auth"."UserLogins" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Auth"."UserRoles" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Auth"."UserTokens" WHERE "UserId" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Auth"."ChatChoices" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");
            DELETE FROM "Auth"."ChatMonths" WHERE "UserID" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DELETE FROM "Auth"."Users" WHERE "Id" IN (SELECT "Id" FROM "_TotalsDummyUsers");

            DROP TABLE "_TotalsDummyUsers";
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Removed summary/totals placeholder users are not recreated on downgrade.
    }
}
