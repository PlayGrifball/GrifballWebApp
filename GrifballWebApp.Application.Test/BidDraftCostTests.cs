using System.Data.Common;
using System.Text.Json;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.Live;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace GrifballWebApp.Application.Test;

/// <summary>
/// What a bid draft of the league's size (14 teams, 60 players) costs the database: a fixed number of commands for a board pushed, a bid
/// and a run of the job, whatever the number of teams, players and bids.
/// </summary>
[TestFixture]
internal sealed class BidDraftCostTests : ApplicationDbContextTests
{
    private const int SeasonID = 1, Teams = 14, Players = 60;

    private sealed class Commands : DbCommandInterceptor
    {
        public int Count { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Count++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private readonly Commands _commands = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 20, 0, 0, TimeSpan.Zero));
    protected override IReadOnlyList<IInterceptor> Interceptors => [_commands];

    private BidDraftService Bids() => new(Context, Substitute.For<IDatabaseLocks>(), _time);

    /// <summary>The draft under way: users 1 to 14 captain, each with a bid on one of the 46 players up.</summary>
    [SetUp]
    public async Task SetUp()
    {
        var season = Season.Seed(seasonName: "Winter", seasonID: SeasonID);
        season.ChooseDraftType(DraftType.Bid, hasPicks: false);
        season.LockCaptains(true);
        Context.Seasons.Add(season);
        for (var id = 1; id <= Players; id++)
            Context.Users.Add(User.Seed(userName: $"user{id}", displayName: $"A Gamertag {id}", id: id));
        await Context.SaveChangesAsync();
        for (var id = 1; id <= Players; id++)
            Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, id));
        var teams = Enumerable.Range(1, Teams).Select(id => Team.Drafted(SeasonID, $"A Gamertag {id}'s Team", id, id)).ToList();
        Context.Teams.AddRange(teams);
        var draft = BidDraft.Of(SeasonID);
        Context.BidDrafts.Add(draft);
        await Context.SaveChangesAsync();
        foreach (var (team, captain) in teams.Select((t, i) => (t, i + 1)))
        {
            team.SetCaptain(captain);
            draft.Bid(team, teams, Teams + captain, 100, _time.GetUtcNow().UtcDateTime);
        }
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        _commands.Count = 0;
    }

    [Test]
    public async Task ABoardPushed_IsBuiltInAFixedNumberOfCommands()
    {
        var teams = new TeamService(Context, Substitute.For<IDatabaseLocks>(), _time);

        var pushed = (DraftLiveDto)(await new LiveSnapshots(teams, null!, null!, null!, null!, null!, null!, null!).For(LiveTopics.Draft(SeasonID), SeasonViewer.Public))!;

        var size = JsonSerializer.Serialize(pushed).Length;
        await TestContext.Out.WriteLineAsync($"A board pushed: {_commands.Count} commands, {size} characters");
        using (Assert.EnterMultipleScope())
        {
            Assert.That((pushed.Teams.Count, pushed.Bids!.Players.Count), Is.EqualTo((Teams, Players - Teams)));
            Assert.That(_commands.Count, Is.LessThanOrEqualTo(14));
            Assert.That(size, Is.LessThan(40_000));
        }
    }

    [Test]
    public async Task ABid_TakesAFixedNumberOfCommands()
    {
        await Bids().BidAsync(SeasonID, new PlaceBidDto { PersonID = Teams + 1, Amount = 120 }, 2);

        await TestContext.Out.WriteLineAsync($"A bid: {_commands.Count} commands");
        Assert.That(_commands.Count, Is.LessThanOrEqualTo(10));
    }

    [Test]
    public async Task TheJob_WithNothingToSell_AsksTwice_WhateverTheNumberOfDrafts()
    {
        for (var id = 2; id <= 6; id++)
        {
            var season = Season.Seed(seasonName: $"Winter {id}", seasonID: id);
            season.ChooseDraftType(DraftType.Bid, hasPicks: false);
            Context.Seasons.Add(season);
            Context.BidDrafts.Add(BidDraft.Of(id));
        }
        await Context.SaveChangesAsync();
        _commands.Count = 0;

        await Bids().SellDueAsync();

        Assert.That(_commands.Count, Is.EqualTo(2));
    }
}
