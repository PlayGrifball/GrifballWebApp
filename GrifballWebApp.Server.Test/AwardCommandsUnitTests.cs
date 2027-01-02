using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.XboxAccounts;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Server.Commands;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace GrifballWebApp.Server.Test;

/// <summary>
/// /admin awards (staff: the awards given by hand, and the voting set up, opened, moved and closed) and /vote (a player voting), on a
/// temp-file SQLite GrifballContext with the real services. Every reply is the caller's alone, and nothing shows a count.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class AwardCommandsUnitTests : SqliteGrifballContextFixture
{
    private const string SeasonName = "Winter";

    private readonly IDatabaseLocks _locks = Substitute.For<IDatabaseLocks>();
    private Season _season = null!;
    private Team _red = null!;
    private Team _blue = null!;

    [SetUp]
    public async Task SetUpSeason()
    {
        _season = await AddDraftSeason(SeasonName);
        // Awards come after the season: it ended yesterday
        _season.WithDates(seasonStart: DateTime.UtcNow.AddDays(-30), seasonEnd: DateTime.UtcNow.AddDays(-1));
        _red = await AddTeam(_season, "Red");
        _blue = await AddTeam(_season, "Blue");
        var alpha = await AddUser(1, "Alpha");
        var bravo = await AddUser(2, "Bravo");
        await AddUser(3, "Outsider");
        await AddUser(42, "Staffer", DiscordCaller.Roles.Commissioner);
        Db.Set<TeamPlayer>().AddRange(TeamPlayer.Seed(_red.TeamID, alpha.Id), TeamPlayer.Seed(_blue.TeamID, bravo.Id));
        await Db.SaveChangesAsync();
    }

    private AwardCommandsHandler Awards() => new(new DiscordCaller(Db), Lookups(), new SeasonAwardService(Db, new SeasonStatsService(Db), _locks), Voting(), Urls());

    private VoteCommandsHandler Votes() => new(new DiscordCaller(Db), Lookups(), Voting(), Urls());

    private SeasonAwardVotingService Voting() => new(Db, _locks);

    private CommandLookups Lookups() => new(Db, null!, new XboxAccountService(Db), new SeasonVisibility(Db));

    private static CommandContextRecorder Staff() => new(discordUserId: 42);

    private static CommandContextRecorder Player(ulong discordUserId) => new(discordUserId);

    private static string Said(CommandContextRecorder discord) => discord.Content()!;

    [Test]
    public async Task Give_MakesADraftOfPlayersAndTeams_ListedForStaff_PublishedAndTakenBack()
    {
        var give = Staff();
        await Awards().Give(give.Context, SeasonName, "MVP", "Alpha, Blue", "12");
        var list = Staff();
        await Awards().List(list.Context, SeasonName);
        var publish = Staff();
        await Awards().Publish(publish.Context, SeasonName, null);
        var again = Staff();
        await Awards().Publish(again.Context, SeasonName, null);
        var withdraw = Staff();
        await Awards().Withdraw(withdraw.Context, SeasonName, "MVP");
        var nothing = Staff();
        await Awards().Withdraw(nothing.Context, SeasonName, "MVP");
        var remove = Staff();
        await Awards().Remove(remove.Context, SeasonName, "MVP");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Said(give), Does.StartWith("The award MVP is given, as a draft"));
            Assert.That(list.Embed().Description, Does.Contain("**Draft** · **MVP**: Alpha, Blue"));
            Assert.That(Said(publish), Is.EqualTo("Published: MVP."));
            Assert.That(Said(again), Is.EqualTo("No draft was left to publish."));
            Assert.That(Said(withdraw), Is.EqualTo("Back to drafts: MVP."));
            Assert.That(Said(nothing), Is.EqualTo("No published award was left to take back."));
            Assert.That(Said(remove), Is.EqualTo("The award MVP is removed."));
        }
    }

    [Test]
    public async Task Give_WithoutWinners_OrAWinnerThatIsNeitherAPlayerNorATeam_SaysWhy()
    {
        var none = Staff();
        await Awards().Give(none.Context, SeasonName, "MVP", " , ", null);
        var unknown = Staff();
        await Awards().Give(unknown.Context, SeasonName, "MVP", "Nobody Atall", null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Said(none), Is.EqualTo(AwardCommandsHandler.NoWinners));
            Assert.That(Said(unknown), Does.StartWith("I found no single player or team of the season for Nobody Atall"));
        }
    }

    [Test]
    public async Task TheVoting_IsSetUp_Opened_Moved_AndClosed_ByStaff_WithTheStateInTheList()
    {
        var badKind = Staff();
        await Awards().BallotAdd(badKind.Context, SeasonName, "MVP", "Everyone");
        var playerAward = Staff();
        await Awards().BallotAdd(playerAward.Context, SeasonName, "MVP", "player");
        var teamAward = Staff();
        await Awards().BallotAdd(teamAward.Context, SeasonName, "Best Team", "Team");
        var removed = Staff();
        await Awards().BallotRemove(removed.Context, SeasonName, "Best Team");
        var before = Staff();
        await Awards().List(before.Context, SeasonName);
        var open = Staff();
        await Awards().Open(open.Context, SeasonName, 48);
        var during = Staff();
        await Awards().List(during.Context, SeasonName);
        var moved = Staff();
        await Awards().Closing(moved.Context, SeasonName, 24);
        var close = Staff();
        await Awards().Close(close.Context, SeasonName, confirm: true);
        var after = Staff();
        await Awards().List(after.Context, SeasonName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Said(badKind), Is.EqualTo("Say who can win it: Player or Team."));
            Assert.That(Said(playerAward), Does.StartWith("The award MVP is on the ballot"));
            Assert.That(Said(teamAward), Does.StartWith("The award Best Team is on the ballot"));
            Assert.That(Said(removed), Is.EqualTo("The award Best Team is off the ballot."));
            Assert.That(before.Embed().Description, Does.StartWith("**Voting** not open yet: MVP (player)."));
            Assert.That(Said(open), Is.EqualTo("Voting is open for 48 hours. /admin awards close counts it early."));
            Assert.That(during.Embed().Description, Does.StartWith("**Voting** is open until <t:").And.Contain("MVP (player)"));
            Assert.That(Said(moved), Is.EqualTo("Voting now closes in 24 hours."));
            Assert.That(Said(close), Does.StartWith("Voting is closed and counted"));
            Assert.That(after.Embed().Description, Does.StartWith("**Voting** is closed: MVP (player)."));
        }
    }

    [Test]
    public async Task APlayerWithoutStaffsRole_IsRefusedTheStaffCommands()
    {
        var discord = Player(1);

        await Awards().BallotAdd(discord.Context, SeasonName, "MVP", "Player");

        Assert.That(await Voting().GetAsync(_season.SeasonID), Has.Property(nameof(AwardVotingDto.Awards)).Empty);
    }

    [Test]
    public async Task Show_WithNoOpenVoting_SaysSo()
    {
        var discord = Player(1);

        await Votes().Show(discord.Context, SeasonName);

        Assert.That(Said(discord), Is.EqualTo(VoteCommandsHandler.NoOpenVoting));
    }

    private async Task OpenBothAwards()
    {
        await Voting().SetUpAsync(_season.SeasonID, new SetUpAwardVoteRequestDto { Name = "MVP", Candidates = AwardCandidates.Player });
        await Voting().SetUpAsync(_season.SeasonID, new SetUpAwardVoteRequestDto { Name = "Best Team", Candidates = AwardCandidates.Team });
        await Voting().OpenAsync(_season.SeasonID, DateTime.UtcNow.AddDays(2));
    }

    [Test]
    public async Task APlayer_VotesForAPlayerAndATeam_SeesOnlyTheirOwnChoices_AndChangesThem()
    {
        await OpenBothAwards();

        var before = Player(1);
        await Votes().Show(before.Context, SeasonName);
        var forPlayer = Player(1);
        await Votes().Cast(forPlayer.Context, SeasonName, "mvp", "Bravo");
        var forTeam = Player(1);
        await Votes().Cast(forTeam.Context, SeasonName, "Best Team", "Red");
        var changed = Player(1);
        await Votes().Cast(changed.Context, SeasonName, "MVP", "Alpha");
        var after = Player(1);
        await Votes().Show(after.Context, SeasonName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before.Embed().Description, Does.Contain("**MVP** (a player): not voted yet").And.Contain("**Best Team** (a team): not voted yet").And.Contain("Voting closes <t:"));
            Assert.That(Said(forPlayer), Is.EqualTo("Your vote for MVP is in: Bravo. You can change it until voting closes."));
            Assert.That(Said(forTeam), Does.StartWith("Your vote for Best Team is in: Red."));
            Assert.That(Said(changed), Does.StartWith("Your vote for MVP is in: Alpha."));
            Assert.That(after.Embed().Description, Does.Contain("**MVP** (a player): Alpha").And.Contain("**Best Team** (a team): Red"));
        }
    }

    [Test]
    public async Task Cast_ForAnAwardNotOnTheBallot_AnUnknownPlayer_OrAnUnknownTeam_SaysWhy()
    {
        await OpenBothAwards();

        var noAward = Player(1);
        await Votes().Cast(noAward.Context, SeasonName, "Rookie", "Bravo");
        var noPlayer = Player(1);
        await Votes().Cast(noPlayer.Context, SeasonName, "MVP", "Nobody Atall");
        var noTeam = Player(1);
        await Votes().Cast(noTeam.Context, SeasonName, "Best Team", "Green");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Said(noAward), Does.StartWith("There is no award called Rookie open to vote on"));
            Assert.That(Said(noPlayer), Is.EqualTo(PlayerCommandsHandler.NoSuchPlayer));
            Assert.That(Said(noTeam), Is.EqualTo("I found no single team for that: pick one of the list, or type the team's name."));
        }
    }

    [Test]
    public async Task SomeoneOnNoRoster_SeesTheBallotButCannotVote()
    {
        await OpenBothAwards();

        var show = Player(3);
        await Votes().Show(show.Context, SeasonName);
        var cast = Player(3);
        await Assert.ThrowsAsync<SeasonRefusedException>(() => Votes().Cast(cast.Context, SeasonName, "MVP", "Bravo"));

        Assert.That(show.Embed().Description, Does.Contain("Only the season's players, those on a team's roster, vote."));
        Db.ChangeTracker.Clear();
        Assert.That(await Db.Set<SeasonAwardVote>().CountAsync(), Is.Zero);
    }

    [Test]
    public async Task ATeamAward_IsNotVotedForByAPlayersPickedId_AndNamesTheChoice()
    {
        await OpenBothAwards();
        var bravo = await Db.Users.AsNoTracking().SingleAsync(u => u.UserName == "Bravo" || u.DisplayName == "Bravo");
        // A player picked from the list arrives as id:<userID>: for a team award that must not be read as a team's ID
        var clash = Player(1);
        await Votes().Cast(clash.Context, SeasonName, "Best Team", $"id:{bravo.Id}");
        var typed = Player(1);
        await Votes().Cast(typed.Context, SeasonName, "Best Team", "Blue");

        Db.ChangeTracker.Clear();
        var votes = await Db.Set<SeasonAwardVote>().AsNoTracking().ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Said(clash), Does.Not.Contain("is in"));
            Assert.That(Said(typed), Does.Contain("Blue").And.Contain("is in"), "The reply names the choice");
            Assert.That(votes.Select(v => v.CandidateTeamID), Is.EqualTo(new List<int?> { _blue.TeamID }));
        }
    }

    [Test]
    public async Task ATeamAward_AcceptsTheSeasonsOwnTeam_WhenALaterSeasonHasOneOfTheSameName()
    {
        await OpenBothAwards();
        var later = await AddSeason("Spring");
        await AddTeam(later, "Red");

        var discord = Player(1);
        await Votes().Cast(discord.Context, SeasonName, "Best Team", "Red");

        Assert.That(Said(discord), Does.Contain("Red").And.Contain("is in"));
    }

    [Test]
    public async Task Give_PrefersTheSeasonsTeamOfThatExactName_ToAPlayerWhoseGamertagContainsIt_AndNamesTheWinners()
    {
        await AddUser(5, "Blueberry");
        var give = Staff();
        await Awards().Give(give.Context, SeasonName, "Best Team", "Blue", null);
        var list = Staff();
        await Awards().List(list.Context, SeasonName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Said(give), Does.Contain("Winners: Blue"));
            Assert.That(list.Embed().Description, Does.Contain("**Best Team**: Blue").And.Not.Contain("Blueberry"));
        }
    }

    [Test]
    public async Task TheCandidateAutocomplete_ListsTheAwardsOwnChoices_ForTheCallersBallot()
    {
        await OpenBothAwards();
        var autocomplete = new AwardCandidateAutocomplete(Voting(), Lookups(), new DiscordCaller(Db));

        var players = await autocomplete.Choices(1, "mvp", SeasonName, null);
        var typed = await autocomplete.Choices(1, "MVP", SeasonName, " bra ");
        var teams = await autocomplete.Choices(1, "Best Team", SeasonName, "");
        var noAward = await autocomplete.Choices(1, null, SeasonName, "");
        var unknownAward = await autocomplete.Choices(1, "Rookie", SeasonName, "");
        var unknownSeason = await autocomplete.Choices(1, "MVP", "No such season", "");
        var stranger = await autocomplete.Choices(999, "MVP", SeasonName, "");

        var bravo = await Db.Users.AsNoTracking().Where(u => u.DiscordUserID == 2).Select(u => u.Id).SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(players.Select(c => c.Name), Is.EqualTo(new List<string> { "Alpha (Red)", "Bravo (Blue)" }));
            Assert.That(typed.Select(c => c.StringValue), Is.EqualTo(new List<string> { $"user:{bravo}" }));
            Assert.That(teams.Select(c => (c.Name, c.StringValue)), Is.EqualTo(new List<(string, string?)> { ("Blue", $"team:{_blue.TeamID}"), ("Red", $"team:{_red.TeamID}") }));
            Assert.That(new[] { noAward.Count, unknownAward.Count, unknownSeason.Count, stranger.Count }, Is.All.Zero);
        }
    }

    [Test]
    public void AChoice_IsThePickedId_OfTheAwardsKind_ElseTheOneNameThatFits()
    {
        var players = new MyAwardBallotDto
        {
            Name = "MVP",
            Candidates = AwardCandidates.Player,
            Options = [new() { UserID = 1, TeamID = 10, Name = "Ann" }, new() { UserID = 2, TeamID = 10, Name = "Annie" }, new() { UserID = 3, TeamID = 11, Name = "Twin" }, new() { UserID = 4, TeamID = 11, Name = "Twin" }],
        };
        var teams = new MyAwardBallotDto { Name = "Best Team", Candidates = AwardCandidates.Team, Options = [new() { TeamID = 10, Name = "Red" }] };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(VoteCommandsHandler.Choice(players, "user:2")!.Name, Is.EqualTo("Annie"));
            Assert.That(VoteCommandsHandler.Choice(players, "id:1")!.Name, Is.EqualTo("Ann"));
            Assert.That(VoteCommandsHandler.Choice(players, " ann ")!.UserID, Is.EqualTo(1), "The exact name, though it is part of another");
            Assert.That(VoteCommandsHandler.Choice(players, "nni")!.UserID, Is.EqualTo(2));
            Assert.That(VoteCommandsHandler.Choice(players, "An"), Is.Null, "Two have it in their name");
            Assert.That(VoteCommandsHandler.Choice(players, "Twin"), Is.Null, "Two are called it");
            Assert.That(VoteCommandsHandler.Choice(players, "team:10"), Is.Null);
            Assert.That(VoteCommandsHandler.Choice(teams, "team:10")!.Name, Is.EqualTo("Red"));
            Assert.That(VoteCommandsHandler.Choice(teams, "user:1"), Is.Null);
            Assert.That(VoteCommandsHandler.Choice(teams, "id:10"), Is.Null);
        }
    }

    [Test]
    public async Task EveryStaffCommand_IsRefusedToAPlayer_AndChangesNothing()
    {
        await OpenBothAwards();
        var commands = new Func<CommandContextRecorder, Task>[]
        {
            d => Awards().List(d.Context, SeasonName),
            d => Awards().Give(d.Context, SeasonName, "Rookie", "Alpha", null),
            d => Awards().Remove(d.Context, SeasonName, "Rookie"),
            d => Awards().Publish(d.Context, SeasonName, null),
            d => Awards().Withdraw(d.Context, SeasonName, null),
            d => Awards().BallotRemove(d.Context, SeasonName, "MVP"),
            d => Awards().Open(d.Context, SeasonName, 1),
            d => Awards().Closing(d.Context, SeasonName, 1),
            d => Awards().Close(d.Context, SeasonName, confirm: true),
        };

        foreach (var command in commands)
            await command(Player(1));

        var state = await Voting().GetAsync(_season.SeasonID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((state.Stage, state.Awards.Count), Is.EqualTo((AwardVotingStage.Open, 2)));
            Assert.That(await Db.Seasons.SelectMany(s => s.Awards).CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task Give_TakesATeamByPartOfItsName_AndPublishesOneByName()
    {
        var give = Staff();
        await Awards().Give(give.Context, SeasonName, "Best Team", "Blu", null);
        var publish = Staff();
        await Awards().Publish(publish.Context, SeasonName, "Best Team");
        await Voting().SetUpAsync(_season.SeasonID, new SetUpAwardVoteRequestDto { Name = "Fan Team", Candidates = AwardCandidates.Team });
        var list = Staff();
        await Awards().List(list.Context, SeasonName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Said(give), Does.Contain("Winners: Blue"));
            Assert.That(Said(publish), Is.EqualTo("Published: Best Team."));
            Assert.That(list.Embed().Description, Does.Contain("Fan Team (team)"));
        }
    }

    [Test]
    public async Task Reopen_WarnsOfAnnouncedWinners_UntilConfirmed()
    {
        await OpenBothAwards();
        await Votes().Cast(Player(1).Context, SeasonName, "MVP", "Bravo");
        await Awards().Close(Staff().Context, SeasonName, confirm: true);
        await Awards().Publish(Staff().Context, SeasonName, null);

        var warned = Staff();
        await Awards().Reopen(warned.Context, SeasonName, 24);
        var stage = (await Voting().GetAsync(_season.SeasonID)).Stage;
        var confirmed = Staff();
        await Awards().Reopen(confirmed.Context, SeasonName, 24, confirm: true);
        var refused = Player(1);
        await Awards().Reopen(refused.Context, SeasonName, 24, confirm: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Said(warned), Does.Contain("MVP are announced already").And.Contain("confirm set to True"));
            Assert.That(stage, Is.EqualTo(AwardVotingStage.Closed));
            Assert.That(Said(confirmed), Is.EqualTo("Voting is open again for 24 hours. The votes cast are kept."));
            Assert.That((await Voting().GetAsync(_season.SeasonID)).Stage, Is.EqualTo(AwardVotingStage.Open));
        }
    }

    [Test]
    public async Task AReopenedVote_IsNotClosedOrShortenedFromDiscord()
    {
        await OpenBothAwards();
        await Awards().Close(Staff().Context, SeasonName, confirm: true);
        await Awards().Reopen(Staff().Context, SeasonName, 24);

        var unconfirmed = Staff();
        await Awards().Close(unconfirmed.Context, SeasonName);
        await Assert.ThrowsAsync<SeasonRefusedException>(() => Awards().Close(Staff().Context, SeasonName, confirm: true));
        await Assert.ThrowsAsync<SeasonRefusedException>(() => Awards().Closing(Staff().Context, SeasonName, 2));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Said(unconfirmed), Does.StartWith("A reopened vote can't be closed by hand").And.Not.Contain("confirm"));
            Assert.That((await Voting().GetAsync(_season.SeasonID)).Stage, Is.EqualTo(AwardVotingStage.Open));
        }
    }

    [Test]
    public async Task AReopenedVote_LeavesAHandGivenAwardOff_SaysSoToStaff_AndToAVoterWhoStillTries()
    {
        await OpenBothAwards();
        await Awards().Close(Staff().Context, SeasonName, confirm: true);
        await Awards().Give(Staff().Context, SeasonName, "MVP", "Alpha", null);
        var reopen = Staff();
        await Awards().Reopen(reopen.Context, SeasonName, 24);

        var list = Staff();
        await Awards().List(list.Context, SeasonName);
        var show = Player(1);
        await Votes().Show(show.Context, SeasonName);
        var cast = Player(1);
        await Votes().Cast(cast.Context, SeasonName, "MVP", "Bravo");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Said(reopen), Does.Contain("Left off the ballot").And.Contain("MVP"));
            Assert.That(list.Embed().Description, Does.Contain("Left off the ballot, as staff gave or changed them by hand: MVP."));
            Assert.That(show.Embed().Description, Does.Contain("Best Team").And.Not.Contain("**MVP**"));
            Assert.That(Said(cast), Is.EqualTo("MVP isn't on the ballot: staff gave or changed that award by hand, and their choice stands."));
        }
    }

    [Test]
    public async Task Close_WithoutConfirmation_ExplainsAndChangesNothing()
    {
        await OpenBothAwards();

        var discord = Staff();
        await Awards().Close(discord.Context, SeasonName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Voting().GetAsync(_season.SeasonID)).Stage, Is.EqualTo(AwardVotingStage.Open));
            Assert.That(Said(discord), Does.Contain("reopen the vote later").And.Contain("confirm").And.Not.Contain("for good"));
        }
    }
}
