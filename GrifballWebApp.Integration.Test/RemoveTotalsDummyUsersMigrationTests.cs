using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The RemoveTotalsDummyUsers migration deletes the placeholders of spreadsheet summary rows, with all their related
/// rows (clearing team captaincy first), and nothing that could be a person or that somebody has since touched, alike
/// on whichever database the suite runs on.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class RemoveTotalsDummyUsersMigrationTests
{
    private static readonly string[] Labels =
    [
        "Total", "Totals:", "League Totals:", "Total Kills:", "Season Total", "Sub-Total (Week 1)", "Team Average (Week 2)",
        "Averages for Team A", "Total(3)", "Totals per game", "GrandTotal", "TeamTotals (A)", "Total Stats For Players Who Subbed",
    ];

    private static readonly string[] Kept = ["TotalCrazy Joe", "Team Totally", "Total-Kaos", "Total For Life", "Total:2535400000000001"];

    private GrifballContext _context;

    [SetUp]
    public async Task SetUp() => _context = await TestDatabase.NewGrifballContext();

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private static User Placeholder(string gamertag) => User.ImportPlaceholder($"historical:{gamertag}", gamertag, null);

    [Test]
    public async Task SummaryRowsGo_WithTheirRows_AndAnythingThatMayBeSomeoneOrTouchedStays()
    {
        var migrator = _context.GetService<IMigrator>();
        var migrations = _context.Database.GetMigrations().ToList();
        var mine = migrations.Single(m => m.EndsWith("_RemoveTotalsDummyUsers"));
        await migrator.MigrateAsync(migrations[migrations.IndexOf(mine) - 1]);

        // Its rows are written as the model of that day had them: no staff awards, no voting
        var current = _context;
        _context = BeforeStaffSeasonAwardsContext.On(current);

        var xbox = XboxUser.FromXbox(2535400000000002, "Total");
        var discord = DiscordUser.FromDiscord(9001, "Total");
        _context.XboxUsers.Add(xbox);
        _context.DiscordUsers.Add(discord);

        var summaries = Labels.Select(Placeholder).ToList();
        var total = summaries[0];
        var kept = Kept.Select(Placeholder).ToList();

        var signedInto = Placeholder("Totals");
        var withRole = Placeholder("Sub-Totals");
        var withClaim = Placeholder("Grand-Total");
        var renamed = Placeholder("Team Average");
        renamed.Rename("Real Player");
        var modifiedByStaff = Placeholder("Overall Total");
        var nonDummy = User.Seed(userName: "historical:Regular Season Total", normalizedUserName: "HISTORICAL:REGULAR SEASON TOTAL",
            displayName: "Regular Season Total", isDummyUser: false);
        var withXbox = User.ImportPlaceholder("historical:Combined Total", "Combined Total", xbox.XboxUserID, signInTaken: true);
        var withDiscord = User.Seed(userName: "historical:Playoff Total", normalizedUserName: "HISTORICAL:PLAYOFF TOTAL",
            displayName: "Playoff Total", isDummyUser: true, discordUser: discord);

        _context.Users.AddRange(summaries.Concat(kept).Concat([signedInto, withRole, withClaim, renamed, modifiedByStaff, withXbox, withDiscord, nonDummy]));
        _context.UserLogins.Add(new UserLogin { User = nonDummy, LoginProvider = User.XboxLoginProvider, ProviderKey = xbox.XboxUserID.ToString() });

        var season = Season.Seed(seasonName: "S1", historicalSourceID: "test/s1", gameVersionID: 1);
        var mmSeason = MatchmakingSeason.Seed("MM1", gameVersionID: 1);
        _context.MatchmakingSeasons.Add(mmSeason);
        await _context.SaveChangesAsync();
        // The season as that model had it (no remembered end of its draft), then followed here for the awards added to it
        await using (var before = BeforeSeasonSourceLinksContext.On(_context))
        {
            before.Seasons.Add(season);
            await before.SaveChangesAsync();
        }
        _context.Seasons.Attach(season);

        ((IAuditStamp)modifiedByStaff).ModifiedByID = nonDummy.Id;
        _context.UserLogins.Add(new UserLogin { UserId = signedInto.Id, LoginProvider = "Discord", ProviderKey = "7" });
        _context.UserRoles.Add(new UserRole { UserId = withRole.Id, RoleId = 3 });
        _context.UserClaims.Add(new UserClaim { UserId = withClaim.Id, ClaimType = "note", ClaimValue = "keep" });

        // The team as that model had it: not when its player joined, nor what was paid for them
        Team team;
        await using (var old = BeforeSeasonSourceLinksContext.On(_context))
        {
            team = Team.Seed(seasonID: season.SeasonID, teamName: "A");
            team.SeedPlayer(total.Id);
            old.Teams.Add(team);
            await old.SaveChangesAsync();
            team.SetCaptain(total.Id);
            await old.SaveChangesAsync();
        }
        _context.Attach(season);
        _context.PlayerSeasonStats.Add(PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = "Total", GamesPlayed = 1 },
            seasonID: season.SeasonID, userID: total.Id, gameVersionID: 1, teamID: team.TeamID));
        _context.Set<PlayerChampionship>().Add(PlayerChampionship.Seed(seasonID: season.SeasonID, teamID: team.TeamID,
            userID: total.Id, tier: "Pro", gamertagUsed: "Total", isCaptain: true, gameVersionID: 1));
        season.RecordArchivedAwards([new SeasonAwardWinner("MVP", "Total", total.Id, team, "10")]);
        _context.MatchmakingLadderRanks.Add(MatchmakingLadderRank.Seed(new LadderStanding { Gamertag = "Total", Position = 1 },
            matchmakingSeasonID: mmSeason.MatchmakingSeasonID, userID: total.Id));
        var game = RecordedGame.Seed("test/g1", gameVersionID: 1, seasonID: season.SeasonID);
        game.SeedPlayer(new RecordedPlayerLine(total.Id, 1, "Total", 1, 0, 0));
        _context.RecordedGames.Add(game);
        _context.GamertagClaims.Add(GamertagClaim.ClaimedByUser(nonDummy.Id, null, "Total", "TOTAL", total.Id, null, null));
        _context.XuidLookups.Add(new XuidLookup { UserID = total.Id, LookedUpAt = DateTime.UtcNow, Status = XuidLookupStatus.NotFound });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        await _context.DisposeAsync();
        _context = current;

        await migrator.MigrateAsync();

        var expectedDummy = kept.Concat([signedInto, withRole, withClaim, renamed, modifiedByStaff, withXbox, withDiscord]).Select(u => u.UserName);
        var leftDummy = await _context.Users.AsNoTracking().Where(u => u.IsDummyUser).Select(u => u.UserName).ToListAsync();
        var nonDummyLeft = await _context.Users.AsNoTracking().AnyAsync(u => u.Id == nonDummy.Id);
        var savedTeam = await _context.Teams.AsNoTracking().SingleAsync(t => t.TeamID == team.TeamID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(leftDummy, Is.EquivalentTo(expectedDummy));
            Assert.That(nonDummyLeft, Is.True);
            Assert.That(savedTeam.CaptainID, Is.Null);
            Assert.That(await _context.Set<TeamPlayer>().AnyAsync(), Is.False);
            Assert.That(await _context.PlayerSeasonStats.AnyAsync(), Is.False);
            Assert.That(await _context.Set<PlayerChampionship>().AnyAsync(), Is.False);
            Assert.That(await _context.Set<SeasonAward>().AnyAsync(), Is.False);
            Assert.That(await _context.MatchmakingLadderRanks.AnyAsync(), Is.False);
            Assert.That(await _context.Set<RecordedGameParticipant>().AnyAsync(), Is.False);
            Assert.That(await _context.GamertagClaims.AnyAsync(), Is.False);
            Assert.That(await _context.XuidLookups.AnyAsync(), Is.False);
            Assert.That(await _context.UserLogins.AnyAsync(l => l.UserId == signedInto.Id), Is.True);
            Assert.That(await _context.UserRoles.AnyAsync(r => r.UserId == withRole.Id), Is.True);
            Assert.That(await _context.UserClaims.AnyAsync(c => c.UserId == withClaim.Id), Is.True);
        }
    }
}
