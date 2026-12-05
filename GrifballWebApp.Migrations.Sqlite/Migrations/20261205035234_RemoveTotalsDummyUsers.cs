using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrifballWebApp.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261205035234_RemoveTotalsDummyUsers : Migration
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
        return $"UPPER(\"NormalizedUserName\") IN ({exact}) OR " + string.Join(" OR ", starts.Select(s => $"UPPER(\"NormalizedUserName\") LIKE 'HISTORICAL:{s}%'"));
    }

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql($$"""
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
                  {{LabelFilter()}}
              )
              AND "Email" IS NULL
                  AND "PasswordHash" IS NULL
                  AND "LockoutEnd" IS NULL
                  AND NOT EXISTS (SELECT 1 FROM "UserLogins" x WHERE x."UserId" = "Users"."Id")
                  AND NOT EXISTS (SELECT 1 FROM "UserRoles" x WHERE x."UserId" = "Users"."Id")
                  AND NOT EXISTS (SELECT 1 FROM "UserClaims" x WHERE x."UserId" = "Users"."Id")
                  AND NOT EXISTS (SELECT 1 FROM "UserTokens" x WHERE x."UserId" = "Users"."Id")
                  AND NOT EXISTS (SELECT 1 FROM "PasswordResetLinks" x WHERE x."UserId" = "Users"."Id")
                  AND NOT EXISTS (SELECT 1 FROM "UserMerges" x WHERE x."TargetUserID" = "Users"."Id")
              ;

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
