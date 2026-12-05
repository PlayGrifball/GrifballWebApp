using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The RemoveTotalsDummyUsers migration deletes the placeholders of spreadsheet summary rows, with their roster places, and
/// nothing that could be a person or that somebody has since touched, alike on whichever database the suite runs on.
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

    private static readonly string[] Kept = ["TotalCrazy Joe", "Total-Kaos", "Total For Life", "Total:2535400000000001"];

    private GrifballContext _context;

    [SetUp]
    public async Task SetUp() => _context = await TestDatabase.NewGrifballContext();

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private static User Placeholder(string gamertag) => User.ImportPlaceholder($"historical:{gamertag}", gamertag, null);

    [Test]
    public async Task SummaryRowsGo_WithTheirRosterPlaces_AndAnythingThatMayBeSomeoneStays()
    {
        var migrator = _context.GetService<IMigrator>();
        var migrations = _context.Database.GetMigrations().ToList();
        var mine = migrations.Single(m => m.EndsWith("_RemoveTotalsDummyUsers"));
        await migrator.MigrateAsync(migrations[migrations.IndexOf(mine) - 1]);
        var summaries = Labels.Select(Placeholder).ToList();
        var kept = Kept.Select(Placeholder).ToList();
        var signedInto = Placeholder("Totals");
        _context.Users.AddRange(summaries.Concat(kept).Append(signedInto));
        var season = Season.Seed(seasonName: "S1");
        _context.Seasons.Add(season);
        await _context.SaveChangesAsync();
        _context.UserLogins.Add(new UserLogin { UserId = signedInto.Id, LoginProvider = "Discord", ProviderKey = "7" });
        var team = Team.Seed(seasonID: season.SeasonID, teamName: "A");
        team.SeedPlayer(user: summaries[0]);
        _context.Teams.Add(team);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        await migrator.MigrateAsync();

        var left = await _context.Users.AsNoTracking().Where(u => u.IsDummyUser).Select(u => u.UserName).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(left, Is.EquivalentTo(kept.Append(signedInto).Select(u => u.UserName)));
            Assert.That(await _context.Set<TeamPlayer>().AnyAsync(), Is.False);
        }
    }
}
