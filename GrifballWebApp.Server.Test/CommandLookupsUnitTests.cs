using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Server.Commands;

namespace GrifballWebApp.Server.Test;

/// <summary>
/// CommandLookups's unit tests, on a real GrifballContext over a temp-file SQLite database (#402): no database server, no
/// host, no network. Its queries are too tied to the database to run over a substitute one.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class CommandLookupsUnitTests : SqliteGrifballContextFixture
{
    private static readonly DateTime Now = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly string[] OnlySecret = ["Secret"];
    private static readonly string[] PlayerRole = ["Player"];
    private static readonly string[] CommissionerRole = ["Commissioner"];
    private static readonly string[] WithATbd = ["Home Team vs TBD (Winter 2026)", "TBD vs Away Team (Winter 2026)"];

    private CommandLookups Lookups() => new(Db, new SeasonService(Db, null!, new GrifballWebApp.Application.Seasons.SeasonVisibility(Db, new FixedTimeProvider(Now)), new FixedTimeProvider(Now)), new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db, new FixedTimeProvider(Now)));

    [Test]
    public async Task Season_WithNoInput_AndNoSeasons_ReturnsNull()
    {
        Assert.That(await Lookups().Season(null), Is.Null);
    }

    [Test]
    public async Task Season_WithNoInput_DefaultCurrent_AndARunningSeason_ReturnsIt()
    {
        var running = await AddSeason("Running");
        running.WithDates(signupsOpen: Now.AddDays(-30), signupsClose: Now.AddDays(-20), draftStart: Now.AddDays(-10), seasonStart: Now.AddDays(-1), seasonEnd: Now.AddDays(30));
        await AddSeason("Latest"); // not running, not started: the latest by ID when none is running
        await Db.SaveChangesAsync();

        var result = await Lookups().Season(null, SeasonPurpose.Current);

        Assert.That(result, Is.EqualTo(running.SeasonID));
    }

    [Test]
    public async Task Season_WithNoInput_DefaultCurrent_AndNoneRunning_ReturnsTheLatestByID()
    {
        await AddSeason("Older");
        var newer = await AddSeason("Newer");

        var result = await Lookups().Season(null, SeasonPurpose.Current);

        Assert.That(result, Is.EqualTo(newer.SeasonID));
    }

    [Test]
    public async Task Season_WithNoInput_DefaultUpcoming_AndAnUpcomingSeason_ReturnsTheEarliestUpcoming()
    {
        // Sooner is inserted first (the lower ID), so only its earlier SeasonStart - not the latest-by-ID fallback -
        // explains the result. CommandLookups now reads the same FixedTimeProvider as Lookups() wires up, so both
        // seasons are safely relative to the fixed Now.
        var sooner = await AddSeason("Sooner");
        sooner.WithDates(signupsOpen: Now.AddDays(1), signupsClose: Now.AddDays(5), draftStart: Now.AddDays(8), seasonStart: Now.AddDays(30), seasonEnd: Now.AddDays(60), publicAt: Now.AddDays(-1));
        var later = await AddSeason("Later");
        later.WithDates(signupsOpen: Now.AddDays(10), signupsClose: Now.AddDays(20), draftStart: Now.AddDays(25), seasonStart: Now.AddDays(60), seasonEnd: Now.AddDays(90), publicAt: Now.AddDays(-1));
        await Db.SaveChangesAsync();

        var result = await Lookups().Season(null, SeasonPurpose.Upcoming);

        Assert.That(result, Is.EqualTo(sooner.SeasonID));
    }

    [Test]
    public async Task Season_ANotAnnouncedSeason_IsNoDefaultOrNameForThePublic_ButIsForStaff()
    {
        var secret = await AddSeason("Secret");
        secret.WithDates(signupsOpen: Now.AddDays(1), signupsClose: Now.AddDays(5), draftStart: Now.AddDays(8), seasonStart: Now.AddDays(30), seasonEnd: Now.AddDays(60), publicAt: Now.AddDays(3));
        await Db.SaveChangesAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Lookups().Season(null, SeasonPurpose.Upcoming), Is.Null, "no default for the public");
            Assert.That(await Lookups().Season("Secret"), Is.Null, "typed: no such season");
            Assert.That(await Lookups().Season(CommandLookups.ChoiceValue(secret.SeasonID)), Is.Null, "picked by ID: no such season");
            Assert.That((await Lookups().SeasonChoices("Sec")).Select(c => c.Name), Is.Empty);
            Assert.That(await Lookups().Season(null, SeasonPurpose.Upcoming, SeasonViewer.Staff), Is.EqualTo(secret.SeasonID));
            Assert.That(await Lookups().Season("Secret", viewer: SeasonViewer.Staff), Is.EqualTo(secret.SeasonID));
            Assert.That((await Lookups().SeasonChoices("Sec", SeasonViewer.Staff)).Select(c => c.Name), Is.EqualTo(OnlySecret));
        }
    }

    [Test]
    public async Task Season_WithNoInput_DefaultUpcoming_AndNoneUpcoming_FallsBackToCurrent()
    {
        var running = await AddSeason("Running");
        running.WithDates(signupsOpen: Now.AddDays(-30), signupsClose: Now.AddDays(-20), draftStart: Now.AddDays(-10), seasonStart: Now.AddDays(-1), seasonEnd: Now.AddDays(30));
        await Db.SaveChangesAsync();

        var result = await Lookups().Season(null, SeasonPurpose.Upcoming);

        Assert.That(result, Is.EqualTo(running.SeasonID));
    }

    [Test]
    public async Task Season_ByPickedChoice_ReturnsThatID_WhenItExists()
    {
        var season = await AddSeason("Winter");

        Assert.That(await Lookups().Season(CommandLookups.ChoiceValue(season.SeasonID)), Is.EqualTo(season.SeasonID));
    }

    [Test]
    public async Task Season_ByPickedChoice_ReturnsNull_WhenItDoesNotExist()
    {
        Assert.That(await Lookups().Season(CommandLookups.ChoiceValue(999)), Is.Null);
    }

    [Test]
    public async Task Season_ByExactName_ReturnsIt()
    {
        var season = await AddSeason("Winter 2026");

        Assert.That(await Lookups().Season("Winter 2026"), Is.EqualTo(season.SeasonID));
    }

    [Test]
    public async Task Season_ByUniquePartialName_ReturnsIt()
    {
        var season = await AddSeason("Winter 2026");

        Assert.That(await Lookups().Season("inter"), Is.EqualTo(season.SeasonID));
    }

    [Test]
    public async Task Season_ByAmbiguousPartialName_ReturnsNull()
    {
        await AddSeason("Winter 2025");
        await AddSeason("Winter 2026");

        Assert.That(await Lookups().Season("Winter"), Is.Null);
    }

    [Test]
    public async Task Season_ByDigitsThatMatchNoName_ButAreAnID_ReturnsIt_WhenItExists()
    {
        var season = await AddSeason("Winter");

        Assert.That(await Lookups().Season(season.SeasonID.ToString()), Is.EqualTo(season.SeasonID));
    }

    [Test]
    public async Task Season_ByTextThatMatchesNoNameAndIsNotAnID_ReturnsNull()
    {
        await AddSeason("Winter");

        Assert.That(await Lookups().Season("nonsense"), Is.Null);
    }

    [Test]
    public async Task SeasonFor_ReturnsTheID_WhenFound()
    {
        var season = await AddSeason("Winter");
        var discord = new CommandContextRecorder();

        var result = await Lookups().SeasonFor(discord.Context, "Winter");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(season.SeasonID));
            Assert.That(discord.Edits, Is.Empty);
        }
    }

    [Test]
    public async Task SeasonFor_RepliesNoSuchSeason_WhenNotFound()
    {
        var discord = new CommandContextRecorder();

        var result = await Lookups().SeasonFor(discord.Context, "nonsense");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.Null);
            Assert.That(discord.Content(), Is.EqualTo(CommandLookups.NoSuchSeason));
        }
    }

    [Test]
    public async Task Team_ByExactName_ReturnsItsSeasonAndTeamID()
    {
        var season = await AddSeason("Winter");
        var team = await AddTeam(season, "Grifters");

        var result = await Lookups().Team("Grifters");

        Assert.That(result, Is.EqualTo((season.SeasonID, team.TeamID)));
    }

    [Test]
    public async Task Team_ByPickedChoice_ReturnsIt()
    {
        var season = await AddSeason("Winter");
        var team = await AddTeam(season, "Grifters");

        var result = await Lookups().Team(CommandLookups.ChoiceValue(team.TeamID));

        Assert.That(result, Is.EqualTo((season.SeasonID, team.TeamID)));
    }

    [Test]
    public async Task Team_ByAmbiguousPartialName_ReturnsNull()
    {
        var season = await AddSeason("Winter");
        await AddTeam(season, "Grifters One");
        await AddTeam(season, "Grifters Two");

        Assert.That(await Lookups().Team("Grifters"), Is.Null);
    }

    [Test]
    public async Task Team_ThatDoesNotExist_ReturnsNull()
    {
        Assert.That(await Lookups().Team("nonsense"), Is.Null);
    }

    [Test]
    public async Task Player_ByGamertag_ReturnsTheUserID()
    {
        var user = await AddUser(discordUserId: 1, gamertag: "Grifter1");

        Assert.That(await Lookups().Player("Grifter1"), Is.EqualTo(user.Id));
    }

    [Test]
    public async Task Player_ByPickedChoice_ReturnsIt()
    {
        var user = await AddUser(discordUserId: 1, gamertag: "Grifter1");

        Assert.That(await Lookups().Player(CommandLookups.ChoiceValue(user.Id)), Is.EqualTo(user.Id));
    }

    [Test]
    public async Task Player_ThatDoesNotExist_ReturnsNull()
    {
        Assert.That(await Lookups().Player("nonsense"), Is.Null);
    }

    [Test]
    public async Task SeasonMatch_ByTeamName_ReturnsTheOnlyMatchForThatTeam()
    {
        var season = await AddSeason("Winter");
        var home = await AddTeam(season, "Home Team");
        var away = await AddTeam(season, "Away Team");
        var match = await AddSeasonMatch(season, home, away);

        Assert.That(await Lookups().SeasonMatch("Home Team"), Is.EqualTo(match.SeasonMatchID));
    }

    [Test]
    public async Task SeasonMatch_ByPickedChoice_ReturnsIt()
    {
        var season = await AddSeason("Winter");
        var home = await AddTeam(season, "Home Team");
        var away = await AddTeam(season, "Away Team");
        var match = await AddSeasonMatch(season, home, away);

        Assert.That(await Lookups().SeasonMatch(CommandLookups.ChoiceValue(match.SeasonMatchID)), Is.EqualTo(match.SeasonMatchID));
    }

    [Test]
    public async Task SeasonMatch_ThatDoesNotExist_ReturnsNull()
    {
        Assert.That(await Lookups().SeasonMatch("nonsense"), Is.Null);
    }

    [Test]
    public async Task SeasonMatchFor_ReturnsTheID_WhenFound()
    {
        var season = await AddSeason("Winter");
        var home = await AddTeam(season, "Home Team");
        var away = await AddTeam(season, "Away Team");
        var match = await AddSeasonMatch(season, home, away);
        var discord = new CommandContextRecorder();

        var result = await Lookups().SeasonMatchFor(discord.Context, "Home Team");

        Assert.That(result, Is.EqualTo(match.SeasonMatchID));
    }

    [Test]
    public async Task SeasonMatchFor_RepliesNoSuchMatch_WhenNotFound()
    {
        var discord = new CommandContextRecorder();

        var result = await Lookups().SeasonMatchFor(discord.Context, "nonsense");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.Null);
            Assert.That(discord.Content(), Is.EqualTo(CommandLookups.NoSuchMatch));
        }
    }

    [Test]
    public async Task SeasonChoices_ReturnsMatchingSeasons_NewestFirst()
    {
        var older = await AddSeason("Winter 2025");
        var newer = await AddSeason("Winter 2026");
        await AddSeason("Summer 2025");

        var choices = await Lookups().SeasonChoices("Winter");

        Assert.That(choices.Select(x => x.StringValue), Is.EqualTo(new[] { CommandLookups.ChoiceValue(newer.SeasonID), CommandLookups.ChoiceValue(older.SeasonID) }));
    }

    [Test]
    public async Task TeamChoices_ReturnsMatchingTeams_LabeledWithTheirSeason()
    {
        var season = await AddSeason("Winter 2026");
        await AddTeam(season, "Grifters");

        var choices = await Lookups().TeamChoices("Grif");

        Assert.That(choices.Single().Name, Is.EqualTo("Grifters (Winter 2026)"));
    }

    [Test]
    public async Task PlayerChoices_ReturnsMatchingPlayers()
    {
        var user = await AddUser(discordUserId: 1, gamertag: "Grifter1");

        var choices = await Lookups().PlayerChoices("Grif");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(choices.Single().Name, Is.EqualTo("Grifter1"));
            Assert.That(choices.Single().StringValue, Is.EqualTo(CommandLookups.ChoiceValue(user.Id)));
        }
    }

    [Test]
    public async Task SeasonMatchChoices_ReturnsMatchingMatches()
    {
        var season = await AddSeason("Winter 2026");
        var home = await AddTeam(season, "Home Team");
        var away = await AddTeam(season, "Away Team");
        var match = await AddSeasonMatch(season, home, away);

        var choices = await Lookups().SeasonMatchChoices("Home");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(choices.Single().Name, Is.EqualTo("Home Team vs Away Team (Winter 2026)"));
            Assert.That(choices.Single().StringValue, Is.EqualTo(CommandLookups.ChoiceValue(match.SeasonMatchID)));
        }
    }

    [Test]
    public async Task SeasonMatchChoices_NameAMissingTeam_Tbd()
    {
        var season = await AddSeason("Winter 2026");
        var home = await AddTeam(season, "Home Team");
        var away = await AddTeam(season, "Away Team");
        Db.SeasonMatches.AddRange(SeasonMatch.Seed(season.SeasonID, home.TeamID, null), SeasonMatch.Seed(season.SeasonID, null, away.TeamID));
        await Db.SaveChangesAsync();

        var choices = await Lookups().SeasonMatchChoices("Team");

        Assert.That(choices.Select(c => c.Name), Is.EquivalentTo(WithATbd));
    }

    [Test]
    public async Task SeasonMatchChoices_NameABye()
    {
        var season = await AddSeason("Winter 2026");
        var home = await AddTeam(season, "Home Team");
        Db.SeasonMatches.Add(SeasonMatch.Seed(season.SeasonID, home.TeamID, null).WonOnBye(SeasonMatchSide.Away));
        await Db.SaveChangesAsync();

        Assert.That((await Lookups().SeasonMatchChoices("Home")).Single().Name, Is.EqualTo("Home Team vs BYE (Winter 2026)"));
    }

    [Test]
    public async Task SeasonMatchChoices_NameATeamAnImportedMatchLacks_Unknown()
    {
        var season = Season.Seed(seasonName: "Archive", historicalSourceID: "archive");
        Db.Seasons.Add(season);
        await Db.SaveChangesAsync();
        var home = await AddTeam(season, "Home Team");
        Db.SeasonMatches.Add(SeasonMatch.Seed(season.SeasonID, home.TeamID, null));
        await Db.SaveChangesAsync();

        var choices = await Lookups().SeasonMatchChoices("Home");

        Assert.That(choices.Single().Name, Is.EqualTo("Home Team vs Unknown team (Archive)"));
    }

    [Test]
    public async Task RescheduleMatchChoices_AreAPlayersOwnOpenMatches_AndAnOrganizersOwnFirst_ThenTheRest()
    {
        var season = await AddSeason("Winter 2026");
        var mine = await AddTeam(season, "Mine");
        var theirs = await AddTeam(season, "Theirs");
        var others = await AddTeam(season, "Others");
        var player = await AddUser(1, "Player", "Player");
        var organizer = await AddUser(2, "Organizer", "Commissioner");
        Db.Set<TeamPlayer>().AddRange(TeamPlayer.Seed(teamID: mine.TeamID, userID: player.Id), TeamPlayer.Seed(teamID: others.TeamID, userID: organizer.Id));
        await Db.SaveChangesAsync();
        var players = await AddSeasonMatch(season, mine, theirs);
        var organizers = await AddSeasonMatch(season, theirs, others);
        // Missing a team: no match to move yet
        Db.SeasonMatches.Add(SeasonMatch.Seed(season.SeasonID, mine.TeamID, null));
        await Db.SaveChangesAsync();
        // A request pending already: the service would refuse another
        var requested = await AddSeasonMatch(season, mine, others);
        Assert.That(MatchReschedule.Request(requested, null, "Away", player.Id, Now).Reschedule, Is.Not.Null);
        await Db.SaveChangesAsync();

        var forPlayer = await Lookups().RescheduleMatchChoices("", new GrifballWebApp.Application.Tools.ToolCaller(player.Id, PlayerRole));
        var forOrganizer = await Lookups().RescheduleMatchChoices("", new GrifballWebApp.Application.Tools.ToolCaller(organizer.Id, CommissionerRole));
        var forNoAccount = await Lookups().RescheduleMatchChoices("", GrifballWebApp.Application.Tools.ToolCaller.Anonymous);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(forPlayer.Select(c => c.StringValue), Is.EqualTo(new[] { CommandLookups.ChoiceValue(players.SeasonMatchID) }), "theirs, and only open ones");
            Assert.That(forOrganizer.Select(c => c.StringValue),
                Is.EqualTo(new[] { CommandLookups.ChoiceValue(organizers.SeasonMatchID), CommandLookups.ChoiceValue(players.SeasonMatchID) }), "their own first");
            Assert.That(forNoAccount, Is.Empty);
        }
    }

    [TestCase("2026-11-20 20:00", true)]
    [TestCase("not a time", false)]
    public void TryParseUtc_ParsesInvariantDates(string input, bool expected)
    {
        Assert.That(CommandLookups.TryParseUtc(input, out _), Is.EqualTo(expected));
    }

    [Test]
    public void ChoiceName_CutsNamesLongerThan100Characters()
    {
        var long_ = new string('a', 150);

        var result = CommandLookups.ChoiceName(long_);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new string('a', 99) + "…"));
            Assert.That(result, Has.Length.EqualTo(100));
        }
    }

    [Test]
    public void ChoiceName_LeavesAShortNameAlone()
    {
        Assert.That(CommandLookups.ChoiceName("Grifters"), Is.EqualTo("Grifters"));
    }

    [Test]
    public void ChoiceValue_PrefixesTheID()
    {
        Assert.That(CommandLookups.ChoiceValue(42), Is.EqualTo("id:42"));
    }
}
