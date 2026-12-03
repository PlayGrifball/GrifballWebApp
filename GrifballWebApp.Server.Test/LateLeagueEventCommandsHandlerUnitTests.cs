using System.Text.Json;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Server.Commands;
using Microsoft.Extensions.Time.Testing;
using NetCord.Rest;

namespace GrifballWebApp.Server.Test;

/// <summary>/lateleague event: the top players of the event named, else the current one, else the latest; and its autocomplete.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LateLeagueEventCommandsHandlerUnitTests : SqliteGrifballContextFixture
{
    private static readonly DateTime Now = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
    private static readonly string[] CurrentThenPast = ["Winter wins", "Autumn wins"];
    private static readonly string[] OnlyAutumn = ["Autumn wins"];

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Now));

    private LateLeagueEventService Events() => new(Db, _time);

    private LateLeagueEventCommandsHandler Handler() => new(Events(), Urls());

    private async Task<int> AddEvent(string name, DateTime start, DateTime end)
    {
        var created = await Events().CreateAsync(new SaveLateLeagueEventRequest { Name = name, StartsAt = start, EndsAt = end, Metric = LateLeagueEventMetric.Wins, MinGames = 0 });
        return created.LateLeagueEventID;
    }

    private async Task<int[]> AddPlayers(params string[] names)
    {
        var users = names.Select(n => User.Seed(userName: n.ToLowerInvariant(), displayName: n)).ToList();
        Db.Users.AddRange(users);
        await Db.SaveChangesAsync();
        return [.. users.Select(u => u.Id)];
    }

    /// <summary>A game decided by vote, the first player's side the winner, in the window of an event.</summary>
    private async Task AddVoteGame(DateTime startedAt, int winner, int loser)
    {
        var match = MatchedMatch.Start([winner], [loser], startedAt);
        match.DecideByVote(MatchedSide.Home);
        Db.MatchedMatches.Add(match);
        await Db.SaveChangesAsync();
    }

    private static NetCord.ApplicationCommandInteractionDataOption Typed(string value)
        => new(JsonSerializer.Deserialize<NetCord.JsonModels.JsonApplicationCommandInteractionDataOption>(
            JsonSerializer.Serialize(new { name = "event", type = 3, value, focused = true }))!);

    [Test]
    public async Task Event_WithNoEventsAtAll_SaysSo()
    {
        var discord = new CommandContextRecorder();

        await Handler().Event(discord.Context, null);

        Assert.That(discord.Content(), Is.EqualTo(LateLeagueEventCommandsHandler.NoEventsYet));
    }

    [Test]
    public async Task Event_WithOnlyAnEventNotStartedYet_SaysThereAreNone()
    {
        await AddEvent("Spring wins", Now.AddDays(30), Now.AddDays(40));
        var discord = new CommandContextRecorder();

        await Handler().Event(discord.Context, null);

        Assert.That(discord.Content(), Is.EqualTo(LateLeagueEventCommandsHandler.NoEventsYet));
    }

    [Test]
    public async Task Event_ShowsTheCurrentEventsTopPlayers_AsRankedWithTheirValueAndRecord()
    {
        var id = await AddEvent("Winter wins", Now.AddDays(-1), Now.AddDays(6));
        var players = await AddPlayers("Alice", "Bob");
        await AddVoteGame(Now.AddHours(-3), players[0], players[1]);
        var discord = new CommandContextRecorder();

        await Handler().Event(discord.Context, null);

        var embed = discord.Embed();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((embed.Title, embed.Url), Is.EqualTo(("Winter wins", $"https://grif.test/late-league/events/{id}")));
            Assert.That(embed.Description, Does.Contain("Wins · no minimum games"));
            Assert.That(embed.Description, Does.Contain($"1. [Alice](https://grif.test/profile/{players[0]}) · 1 · 1-0"));
            Assert.That(embed.Description, Does.Contain($"2. [Bob](https://grif.test/profile/{players[1]}) · 0 · 0-1"));
        }
    }

    [Test]
    public async Task Event_WithNoGamesYet_SaysNobodyIsRanked()
    {
        await AddEvent("Winter wins", Now.AddDays(-1), Now.AddDays(6));
        var discord = new CommandContextRecorder();

        await Handler().Event(discord.Context, null);

        Assert.That(discord.Embed().Description, Does.EndWith("Nobody is ranked yet."));
    }

    [TestCase("Autumn", "Autumn wins")]
    [TestCase("autumn WINS", "Autumn wins")]
    [TestCase("  Winter wins  ", "Winter wins")]
    public async Task Event_ByItsName_ShowsIt(string typed, string shown)
    {
        await AddEvent("Winter wins", Now.AddDays(-1), Now.AddDays(6));
        await AddEvent("Autumn wins", Now.AddDays(-60), Now.AddDays(-50));
        var discord = new CommandContextRecorder();

        await Handler().Event(discord.Context, typed);

        Assert.That(discord.Embed().Title, Is.EqualTo(shown));
    }

    [Test]
    public async Task Event_ByTheIdPicked_OrItsNumber_ShowsIt()
    {
        await AddEvent("Winter wins", Now.AddDays(-1), Now.AddDays(6));
        var autumn = await AddEvent("Autumn wins", Now.AddDays(-60), Now.AddDays(-50));
        var picked = new CommandContextRecorder();
        var typed = new CommandContextRecorder();

        await Handler().Event(picked.Context, CommandLookups.ChoiceValue(autumn));
        await Handler().Event(typed.Context, autumn.ToString());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(picked.Embed().Title, Is.EqualTo("Autumn wins"));
            Assert.That(typed.Embed().Title, Is.EqualTo("Autumn wins"));
        }
    }

    [Test]
    public async Task Event_WithNoSingleEventForWhatWasTyped_AsksToPickOne()
    {
        await AddEvent("Winter wins", Now.AddDays(-1), Now.AddDays(6));
        await AddEvent("Autumn wins", Now.AddDays(-60), Now.AddDays(-50));
        var nothing = new CommandContextRecorder();
        var several = new CommandContextRecorder();

        await Handler().Event(nothing.Context, "nonsense");
        await Handler().Event(several.Context, "wins");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(nothing.Content(), Is.EqualTo(LateLeagueEventCommandsHandler.NoSuchEvent));
            Assert.That(several.Content(), Is.EqualTo(LateLeagueEventCommandsHandler.NoSuchEvent));
        }
    }

    [Test]
    public async Task Autocomplete_OffersTheStartedEvents_ByName_AsPicksOfTheirId()
    {
        var winter = await AddEvent("Winter wins", Now.AddDays(-1), Now.AddDays(6));
        await AddEvent("Autumn wins", Now.AddDays(-60), Now.AddDays(-50));
        await AddEvent("Spring wins", Now.AddDays(30), Now.AddDays(40));
        var provider = new LateLeagueEventAutocomplete(Events());

        var all = (await provider.GetChoicesAsync(Typed(""), null!))!.ToList();
        var autumn = (await provider.GetChoicesAsync(Typed("autumn"), null!))!.ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(all.Select(c => c.Name), Is.EqualTo(CurrentThenPast));
            Assert.That(all[0].StringValue, Is.EqualTo(CommandLookups.ChoiceValue(winter)));
            Assert.That(autumn.Select(c => c.Name), Is.EqualTo(OnlyAutumn));
        }
    }
}
