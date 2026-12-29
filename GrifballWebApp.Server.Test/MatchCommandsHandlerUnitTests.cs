using GrifballWebApp.Application;
using GrifballWebApp.Application.Brackets;
using GrifballWebApp.Application.Championships;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Application.SeasonMatchPage;
using GrifballWebApp.Server.Commands;
using NSubstitute;

namespace GrifballWebApp.Server.Test;

/// <summary>
/// MatchCommandsHandler's unit tests, on a real GrifballContext (temp-file SQLite, #402) for the lookups and services it
/// goes through: no database server, no host. Open to everyone: no DiscordCaller gate.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MatchCommandsHandlerUnitTests : SqliteGrifballContextFixture
{
    private MatchCommandsHandler Handler()
    {
        var seasonMatches = new SeasonMatchService(Db, Substitute.For<IDataPullService>(), Substitute.For<IBracketService>(), new ChampionshipService(Db));
        var matchDetails = new MatchDetailsService(Db);
        return new MatchCommandsHandler(new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db)), seasonMatches, matchDetails, Urls(), new DiscordCaller(Db), null!);
    }

    [Test]
    public async Task Info_DefersPublicly_ThenRepliesNoSuchMatch_WhenTheMatchIsNotFound()
    {
        var discord = new CommandContextRecorder();

        await Handler().Info(discord.Context, "nonsense");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(discord.DeferredPublicly(), Is.True);
            Assert.That(discord.Content(), Is.EqualTo(MatchCommandsHandler.NoSuchMatch));
        }
    }

    [Test]
    public async Task Game_RepliesNoSuchGame_ForAnUnparsableID()
    {
        var discord = new CommandContextRecorder();

        await Handler().Game(discord.Context, "not-a-guid");

        Assert.That(discord.Content(), Is.EqualTo(MatchCommandsHandler.NoSuchGame));
    }

    [Test]
    public async Task Game_RepliesNoSuchGame_ForAGuidThatWasNeverPulled()
    {
        var discord = new CommandContextRecorder();

        await Handler().Game(discord.Context, Guid.NewGuid().ToString());

        Assert.That(discord.Content(), Is.EqualTo(MatchCommandsHandler.NoSuchGame));
    }

    [Test]
    public async Task Info_RepliesWithTheMatch_WhenItIsFound()
    {
        var season = await AddSeason("Winter League");
        var home = await AddTeam(season, "Home");
        var away = await AddTeam(season, "Away");
        var match = await AddSeasonMatch(season, home, away);
        var discord = new CommandContextRecorder();

        await Handler().Info(discord.Context, match.SeasonMatchID.ToString());

        var embed = discord.Embed();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(discord.DeferredPublicly(), Is.True);
            Assert.That(embed.Title, Is.EqualTo("Home vs Away"));
            Assert.That(embed.Fields!.ToList()[0].Value, Does.Contain("Winter League"));
        }
    }

    private static SeasonMatchPageDto Page(SeasonMatchResultDto home, SeasonMatchResultDto away, SeasonMatchDecisionDto? decidedBy,
        bool imported = false, int? homeScore = null, int? awayScore = null) => new()
    {
        SeasonID = 1, SeasonName = "S", IsPlayoff = false, HomeTeamName = null, HomeTeamID = null, HomeTeamScore = homeScore, HomeTeamResult = home,
        AwayTeamName = null, AwayTeamID = null, AwayTeamScore = awayScore, AwayTeamResult = away, DecidedBy = decidedBy, ScheduledTime = null,
        BestOf = 3, ReportedGames = [], IsImported = imported, BracketInfo = null,
    };

    [TestCase(SeasonMatchResultDto.Won, SeasonMatchResultDto.Bye, "Reds advanced with a BYE")]
    [TestCase(SeasonMatchResultDto.Bye, SeasonMatchResultDto.Won, "Blues advanced with a BYE")]
    [TestCase(SeasonMatchResultDto.TBD, SeasonMatchResultDto.Bye, "To be played")]
    [TestCase(SeasonMatchResultDto.Bye, SeasonMatchResultDto.TBD, "To be played")]
    [TestCase(SeasonMatchResultDto.Bye, SeasonMatchResultDto.Bye, "BYE")]
    public void ResultText_NamesAByesWinner_OnlyWhenASideWon(SeasonMatchResultDto home, SeasonMatchResultDto away, string expected)
        => Assert.That(MatchCommandsHandler.ResultText(Page(home, away, SeasonMatchDecisionDto.Bye), "Reds", "Blues"), Is.EqualTo(expected));

    [Test]
    public void ResultText_ShowsAnImportedDrawsScore()
        => Assert.That(MatchCommandsHandler.ResultText(Page(SeasonMatchResultDto.TBD, SeasonMatchResultDto.TBD, null, imported: true, homeScore: 1, awayScore: 1), "Reds", "Blues"),
            Is.EqualTo("Reds 1 - 1 Blues"));

    [Test]
    public void ResultText_SaysNoResultWasRecorded_ForAnImportedMatchWithoutOne()
        => Assert.That(MatchCommandsHandler.ResultText(Page(SeasonMatchResultDto.TBD, SeasonMatchResultDto.TBD, null, imported: true), "Reds", "Blues"),
            Is.EqualTo("No result recorded"));

    [TestCase(true, SeasonMatchDecisionDto.Games)]
    [TestCase(false, SeasonMatchDecisionDto.Games)]
    [TestCase(false, null)]
    public void ResultText_GivesTheScore_OfADecidedMatch_AndOfAnUndecidedOneThatIsNotWaitingOnATeam(bool imported, SeasonMatchDecisionDto? decidedBy)
        => Assert.That(MatchCommandsHandler.ResultText(Page(SeasonMatchResultDto.Won, SeasonMatchResultDto.Loss, decidedBy, imported, 2, 0), "Reds", "Blues"),
            Is.EqualTo("Reds 2 - 0 Blues"));

    [Test]
    public void ResultText_SaysToBePlayed_WhenOnlyTheAwaySideIsStillToCome()
        => Assert.That(MatchCommandsHandler.ResultText(Page(SeasonMatchResultDto.Won, SeasonMatchResultDto.TBD, null), "Reds", "Blues"), Is.EqualTo("To be played"));

    [Test]
    public void ResultText_SaysToBePlayed_ForAnUndecidedMatchOfTheApp()
        => Assert.That(MatchCommandsHandler.ResultText(Page(SeasonMatchResultDto.TBD, SeasonMatchResultDto.TBD, null), "Reds", "Blues"),
            Is.EqualTo("To be played"));

    [Test]
    public async Task Game_RepliesWithTheMatch_WhenItHasBeenPulled()
    {
        var matchID = Guid.NewGuid();
        Db.Matches.Add(GrifballWebApp.Domain.Halo.Match.Seed(matchID));
        await Db.SaveChangesAsync();
        var discord = new CommandContextRecorder();

        await Handler().Game(discord.Context, matchID.ToString());

        var embed = discord.Embed();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(discord.DeferredPublicly(), Is.True);
            Assert.That(embed.Title, Is.EqualTo("Halo Infinite match"));
            Assert.That(embed.Fields!.ToList(), Has.Count.EqualTo(2));
        }
    }

    [Test]
    public async Task Pull_OpensThePullModal_WhenBackToSeasonStartIsNotGiven()
    {
        await AddUser(discordUserId: 42, gamertag: "Puller", DiscordCaller.Roles.Player);
        var season = await AddSeason("Winter League");
        var match = await AddSeasonMatch(season, await AddTeam(season, "Home"), await AddTeam(season, "Away"));
        var discord = new CommandContextRecorder(discordUserId: 42);

        await Handler().Pull(discord.Context, match.SeasonMatchID.ToString(), backToSeasonStart: null);

        var modal = discord.Modal();
        var checkbox = (NetCord.Rest.CheckboxProperties)modal.Components.OfType<NetCord.Rest.LabelProperties>().Single().Component;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(modal.CustomId, Is.EqualTo($"match_pull:{match.SeasonMatchID}"));
            Assert.That(checkbox.CustomId, Is.EqualTo(MatchCommandsHandler.BackToSeasonStartInput));
        }
    }

    [Test]
    public async Task Pull_RepliesNoSuchMatch_InANewReply_WhenBackToSeasonStartIsNotGiven()
    {
        await AddUser(discordUserId: 42, gamertag: "Puller", DiscordCaller.Roles.Player);
        var discord = new CommandContextRecorder(discordUserId: 42);

        await Handler().Pull(discord.Context, "nonsense", backToSeasonStart: null);

        Assert.That(discord.Message().Content, Is.EqualTo(MatchCommandsHandler.NoSuchMatch));
    }

    [Test]
    public async Task Pull_OffersTheSetGamertagButton_InANewReply_WhenBackToSeasonStartIsNotGiven_AndTheCallerHasNoAccount()
    {
        var discord = new CommandContextRecorder(discordUserId: 909090);

        await Handler().Pull(discord.Context, "nonsense", backToSeasonStart: null);

        Assert.That(discord.Message().Content, Is.EqualTo(DiscordCaller.NoGamertag));
    }
}
