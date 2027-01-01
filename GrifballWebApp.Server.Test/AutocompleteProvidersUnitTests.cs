using GrifballWebApp.Domain.Players;
using GrifballWebApp.Server.Commands;
using NetCord.Rest;
using System.Text.Json;

namespace GrifballWebApp.Server.Test;

/// <summary>
/// The slash commands' autocomplete providers, each offering what holds the text typed so far, on a temp-file SQLite
/// GrifballContext: a season (Winter) with teams Grifs and Rivals and a match between them, and players with gamertags.
/// The option typed is Discord's JSON for it; the interaction context isn't read.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class AutocompleteProvidersUnitTests : SqliteGrifballContextFixture
{
    private static readonly string[] WinterOnly = ["Winter"];
    private static readonly string[] GrifsInWinter = ["Grifs (Winter)"];
    private static readonly string[] TheMatchInWinter = ["Grifs vs Rivals (Winter)"];
    private static readonly string[] HoldingGrif = ["Grifter1", "TheGrifter"];
    private static readonly string[] TheRenamedAccount = ["id:7001"];
    private static readonly string[] BothSpacings = ["id:7151", "id:7152"];
    private static readonly string[] TheEuropes = ["North Europe", "South Europe", "Europe", "None (clear it)"];

    private static NetCord.ApplicationCommandInteractionDataOption Typed(string value)
        => new(JsonSerializer.Deserialize<NetCord.JsonModels.JsonApplicationCommandInteractionDataOption>(
            JsonSerializer.Serialize(new { name = "option", type = 3, value, focused = true }))!);

    private static IEnumerable<string> Names(IEnumerable<ApplicationCommandOptionChoiceProperties>? choices) => choices!.Select(c => c.Name);

    private async Task SeedLeague()
    {
        var season = await AddSeason("Winter");
        await AddSeason("Summer");
        var grifs = await AddTeam(season, "Grifs");
        var rivals = await AddTeam(season, "Rivals");
        await AddSeasonMatch(season, grifs, rivals);
        await AddUser(5, "Grifter1");
        await AddUser(6, "Other");
        await AddUser(7, "TheGrifter");
    }

    [Test]
    public async Task SeasonAutocomplete_OffersTheSeasonsNamed()
    {
        await SeedLeague();

        var choices = await new SeasonAutocomplete(new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db))).GetChoicesAsync(Typed("Win"), null!);

        Assert.That(Names(choices), Is.EqualTo(WinterOnly));
    }

    [Test]
    public async Task TeamAutocomplete_OffersTheTeamsNamed_WithTheirSeason()
    {
        await SeedLeague();

        var choices = await new TeamAutocomplete(new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db))).GetChoicesAsync(Typed("Gri"), null!);

        Assert.That(Names(choices), Is.EqualTo(GrifsInWinter));
    }

    [Test]
    public async Task PlayerAutocomplete_OffersThePlayersWhoseGamertagHoldsIt()
    {
        await SeedLeague();

        var choices = await new PlayerAutocomplete(new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db))).GetChoicesAsync(Typed("Grif"), null!);

        Assert.That(Names(choices), Is.EqualTo(HoldingGrif));
    }

    [Test]
    public async Task SeasonMatchAutocomplete_OffersTheMatchesOfTheTeamsNamed()
    {
        await SeedLeague();

        var choices = await new SeasonMatchAutocomplete(new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db))).GetChoicesAsync(Typed("Rivals"), null!);

        Assert.That(Names(choices), Is.EqualTo(TheMatchInWinter));
    }

    [Test]
    public async Task GamertagAutocomplete_OffersTheGamertagsHoldingWhatIsTyped()
    {
        await SeedLeague();

        var choices = await new GamertagAutocomplete(new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db))).GetChoicesAsync(Typed("Grif"), null!);

        Assert.That(Names(choices), Is.EquivalentTo(HoldingGrif));
    }

    [Test]
    public async Task GamertagAutocomplete_OffersAPastGamertag_LabeledAsOne_AfterTheCurrentOnes_SentAsTheAccountsXUID()
    {
        var renamed = XboxUser.FromXbox(7001, "Brand New");
        renamed.RecordPastGamertag("Old Grif", null, null, GamertagHistorySource.Manual);
        // Found by its current gamertag: not listed again by its past one
        var current = XboxUser.FromXbox(7002, "Grif Case");
        current.RecordPastGamertag("Grif Older", null, null, GamertagHistorySource.Manual);
        Db.XboxUsers.AddRange(renamed, current, XboxUser.FromXbox(7003, "Grifter"));
        await Db.SaveChangesAsync();

        var choices = (await new GamertagAutocomplete(new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db))).GetChoicesAsync(Typed("Grif"), null!))!.ToList();

        Assert.That(choices.Select(c => (c.Name, c.StringValue)), Is.EqualTo(new[]
        {
            ("Grif Case", "id:7002"),
            ("Grifter", "id:7003"),
            ("Old Grif (Previous Gamertag) · now Brand New", "id:7001"),
        }));
    }

    [Test]
    public async Task GamertagAutocomplete_SearchesPastGamertags_OnlyFromTwoCharactersTyped()
    {
        var renamed = XboxUser.FromXbox(7001, "Brand New");
        renamed.RecordPastGamertag("Old Grif", null, null, GamertagHistorySource.Manual);
        Db.XboxUsers.Add(renamed);
        await Db.SaveChangesAsync();
        var autocomplete = new GamertagAutocomplete(new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db)));

        var one = (await autocomplete.GetChoicesAsync(Typed("G"), null!))!.ToList();
        var two = (await autocomplete.GetChoicesAsync(Typed("Gr"), null!))!.ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(one, Is.Empty, "one character reads no gamertag history");
            Assert.That(two.Select(c => c.StringValue), Is.EqualTo(TheRenamedAccount));
        }
    }

    [Test]
    public async Task GamertagAutocomplete_ListsAGamertagTwoAccountsShare_Once_AsTheOneThatPlayedLast()
    {
        // 7101's row is stale: its account renamed away from "Shared Tag", which 7102 holds now and has played under
        Db.XboxUsers.AddRange(XboxUser.FromXbox(7101, "Shared Tag"), XboxUser.FromXbox(7102, "Shared Tag"));
        var game = GrifballWebApp.Domain.Halo.Match.Seed(Guid.NewGuid(), startTime: new DateTime(2026, 10, 1, 20, 0, 0, DateTimeKind.Utc), duration: TimeSpan.FromMinutes(9));
        game.AddTeam(0, 50, GrifballWebApp.Domain.Halo.Outcomes.Won);
        game.AddParticipant(0, 7102, new GrifballWebApp.Domain.Halo.MatchParticipantStats());
        Db.Matches.Add(game);
        await Db.SaveChangesAsync();

        var choices = (await new GamertagAutocomplete(new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db)))
            .GetChoicesAsync(Typed("Shared"), null!))!.ToList();

        Assert.That(choices.Select(c => (c.Name, c.StringValue)), Is.EqualTo(new[] { ("Shared Tag", "id:7102") }));
    }

    [Test]
    public async Task GamertagAutocomplete_ListsAccountsWhoseGamertagsDifferOnlyInSpacing_Both()
    {
        Db.XboxUsers.AddRange(XboxUser.FromXbox(7151, "Space Tag"), XboxUser.FromXbox(7152, "Space  Tag"));
        await Db.SaveChangesAsync();

        var choices = (await new GamertagAutocomplete(new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db)))
            .GetChoicesAsync(Typed("Space"), null!))!.ToList();

        Assert.That(choices.Select(c => c.StringValue), Is.EquivalentTo(BothSpacings), "two gamertags, as typing each finds its own account");
    }

    [Test]
    public async Task GamertagAutocomplete_ListsAGamertagSharedAtTheCutoff_Once_AsTheOneThatPlayedLast()
    {
        // 24 accounts sort ahead of the shared gamertag, so its two accounts are the 25th and 26th rows
        for (var i = 1; i <= 24; i++)
            Db.XboxUsers.Add(XboxUser.FromXbox(7300 + i, $"Aa {i:00}"));
        Db.XboxUsers.AddRange(XboxUser.FromXbox(7401, "Ab Shared"), XboxUser.FromXbox(7402, "Ab Shared"));
        var game = GrifballWebApp.Domain.Halo.Match.Seed(Guid.NewGuid(), startTime: new DateTime(2026, 10, 1, 20, 0, 0, DateTimeKind.Utc), duration: TimeSpan.FromMinutes(9));
        game.AddTeam(0, 50, GrifballWebApp.Domain.Halo.Outcomes.Won);
        game.AddParticipant(0, 7402, new GrifballWebApp.Domain.Halo.MatchParticipantStats());
        Db.Matches.Add(game);
        await Db.SaveChangesAsync();

        var choices = (await new GamertagAutocomplete(new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db)))
            .GetChoicesAsync(Typed("A"), null!))!.ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(choices, Has.Count.EqualTo(25));
            Assert.That(choices.Last().StringValue, Is.EqualTo("id:7402"), "the account that played, not the stale row");
        }
    }

    [Test]
    public async Task GamertagAutocomplete_ListsAnAccount_ByItsCurrentGamertag_WhenItsPastOneDiffersOnlyInSpacing()
    {
        // Its gamertag now has two spaces: what was typed isn't in it, but the past one is the same gamertag
        var respaced = XboxUser.FromXbox(7201, "Foo  Bar");
        respaced.RecordPastGamertag("Foo Bar", null, null, GamertagHistorySource.Manual);
        Db.XboxUsers.Add(respaced);
        await Db.SaveChangesAsync();

        var choices = (await new GamertagAutocomplete(new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db)))
            .GetChoicesAsync(Typed("Foo B"), null!))!.ToList();

        Assert.That(choices.Select(c => (c.Name, c.StringValue)), Is.EqualTo(new[] { ("Foo  Bar", "id:7201") }), "listed, unlabeled: no alias");
    }

    [Test]
    public async Task RegionAutocomplete_OffersTheRegionsNamed_AndClearingIt()
    {
        var choices = await new RegionAutocomplete(new GrifballWebApp.Application.Profile.RegionService(Db)).GetChoicesAsync(Typed("europe"), null!);

        Assert.That(Names(choices), Is.EquivalentTo(TheEuropes));
    }

    [Test]
    public void RescheduleTimeAutocomplete_ReadsTheMatchPicked_InItsSubcommand()
    {
        // /reschedule request: the subcommand holds its options; new_time is the one being typed
        var options = JsonSerializer.Deserialize<NetCord.JsonModels.JsonApplicationCommandInteractionDataOption[]>(JsonSerializer.Serialize(new object[]
        {
            new { name = "request", type = 1, options = new object[] { new { name = "match", type = 3, value = "42" }, new { name = "new_time", type = 3, value = "", focused = true } } },
        }))!.Select(o => new NetCord.ApplicationCommandInteractionDataOption(o));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(RescheduleTimeAutocomplete.MatchPicked(options), Is.EqualTo("42"));
            Assert.That(RescheduleTimeAutocomplete.MatchPicked([Typed("x")]), Is.Null, "None picked yet");
        }
    }

    [Test]
    public void DraftPlayerAutocomplete_ReadsTheSeasonPicked_InItsSubcommand()
    {
        // /admin draft value: a group, its subcommand, and its options
        var options = JsonSerializer.Deserialize<NetCord.JsonModels.JsonApplicationCommandInteractionDataOption[]>(JsonSerializer.Serialize(new object[]
        {
            new { name = "draft", type = 2, options = new object[] { new { name = "value", type = 1, options = new object[]
                { new { name = "player", type = 3, value = "", focused = true }, new { name = "season", type = 3, value = "id:14" } } } } },
        }))!.Select(o => new NetCord.ApplicationCommandInteractionDataOption(o));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(DraftPlayerAutocomplete.SeasonPicked(options), Is.EqualTo("id:14"));
            Assert.That(DraftPlayerAutocomplete.SeasonPicked([Typed("x")]), Is.Null, "None picked yet");
        }
    }

    [Test]
    public void ATimeSetsWarnings_AreItsLastLines_AndNothingWithoutAny()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(AdminCommandsHandler.Warnings([]), Is.Empty);
            Assert.That(AdminCommandsHandler.Warnings([new(GrifballWebApp.Application.Scheduling.ScheduleConflictKind.TooManyTonight, "Reds play twice that night."),
                new(GrifballWebApp.Application.Scheduling.ScheduleConflictKind.HomeTeamUnavailable, "Reds can't play then.")]),
                Is.EqualTo("\nBut: Reds play twice that night. Reds can't play then."));
        }
    }
}
