using System.Net;
using GrifballWebApp.Application.Brackets;
using GrifballWebApp.Application.Championships;
using GrifballWebApp.Application.Grades;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical.Vods;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Application.Leaderboards;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Application.MatchPlanner;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Search;
using GrifballWebApp.Application.SeasonMatchPage;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.TeamPage;
using GrifballWebApp.Application.TeamStandings;
using GrifballWebApp.Application.Tools;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Mcp;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Database;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Team = GrifballWebApp.Domain.League.Team;
using User = GrifballWebApp.Domain.Players.User;
using ToolDescription = System.ComponentModel.DescriptionAttribute;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The agents' tools (<see cref="GrifTools"/>): each class against a database, as the MCP server calls them, and the rules every
/// tool keeps (a description on it and on each parameter, a unique snake_case name).
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class GrifToolsTests
{
    private GrifballContext _context = null!;
    // Inside the seasons AddSeason makes (2025-01-01 to 2025-03-01)
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2025, 2, 1, 12, 0, 0, TimeSpan.Zero));
    private SeasonService _seasons = null!;
    private Season _season = null!;
    private Team _team = null!;
    private User _captain = null!;

    private static readonly string[] Alpha = ["Alpha"];
    private static readonly string[] DiscordSignIn = ["Discord"];
    private static readonly string[] OldTag = ["OldTag"];
    private static readonly string[] ByDayThenTime = ["Monday 19:00", "Friday 19:00", "Friday 20:00"];

    private static GrifballWebApp.Application.Availability.TimeslotDto Slot(DayOfWeek day, int hour) => new() { DayOfWeek = day, Time = new TimeOnly(hour, 0) };
    private static readonly string[] PlayerRole = ["Player"];
    private static readonly string[] Pullers = ["Player", "Commissioner", "Sysadmin"];
    private static readonly string[] Staff = ["Commissioner", "Sysadmin"];
    private static readonly string[] SysadminOnly = ["Sysadmin"];
    private static readonly string[] StaffReachingHalo = ["pull_halo_game", "refresh_medals", "report_season_match_game", "set_user_gamertag"];

    [SetUp]
    public async Task SetUp()
    {
        _context = await TestDatabase.NewGrifballContext();
        _seasons = new SeasonService(_context, new SeasonStatsService(_context), new GrifballWebApp.Application.Seasons.SeasonVisibility(_context, _time), _time);
        _season = await _context.AddSeason("Spring");
        _captain = await _context.AddUser("cap", gamertag: "CaptainGT");
        _team = await _context.AddTeam(_season, "Alpha", _captain, 1);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.DropDatabaseAndDispose();
    }

    private SeasonTools SeasonTools(ToolCaller? caller = null) => new(caller ?? ToolCaller.Anonymous, _seasons, new GrifballWebApp.Application.Seasons.SeasonVisibility(_context, _time), new TeamStandingsService(_context), new MatchPlannerService(_context), new GradesService(_context),
        new SignupsService(_context, _time), Substitute.For<IBracketService>(), new GrifballWebApp.Application.Draft.DraftHelperService(_context, Leaderboards()),
        new GrifballWebApp.Application.Availability.AvailabilityService(_context));

    private VodService Vods() => new(_context, new YouTubeClient(new HttpClient(new FakeSourcesHandler(_ => FakeSourcesHandler.Status(HttpStatusCode.NotFound)))),
        Options.Create(new YouTubeOptions()), NullLogger<VodService>.Instance);

    private LeaderboardsService Leaderboards() => new(_context, new SeasonStatsService(_context), new MatchmakingStatsService(_context),
        GrifballWebApp.Infrastructure.Test.HybridCaches.InMemory(), new GrifballWebApp.Application.Leaderboards.MemoryLeaderboardsGeneration());

    private PlayerTools PlayerTools(ToolCaller caller) => new(caller,
        new ProfileStatsService(_context, new SeasonStatsService(_context), new MatchmakingStatsService(_context), _time),
        new ProfileCommendationsService(_context), new DeploymentHistoryService(_context, _time), Vods(), Leaderboards());

    private MatchTools MatchTools(ToolCaller caller) => new(caller,
        new SeasonMatchService(_context, Substitute.For<IDataPullService>(),
            new BracketService(_context, new TeamStandingsService(_context), new ChampionshipService(_context)), new ChampionshipService(_context)),
        new MatchDetailsService(_context), new GrifballWebApp.Application.Seasons.SeasonVisibility(_context, _time), new GrifballWebApp.Application.Scheduling.SchedulingService(_context, _time));

    [Test]
    public async Task ASeasonTool_SuggestsDraftPicks_ForATeam_AndRefusesAnUnknownSeasonOrTeam()
    {
        var suggestions = await SeasonTools().SuggestDraftPicks(_season.SeasonID, teamID: _team.TeamID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(suggestions.TeamID, Is.EqualTo(_team.TeamID));
            await Assert.ThrowsAsync<ToolException>(() => SeasonTools().SuggestDraftPicks(999_999));
            await Assert.ThrowsAsync<ToolException>(() => SeasonTools().SuggestDraftPicks(_season.SeasonID, teamID: 999_999));
        }
    }

    [Test]
    public async Task ASeasonTool_UsesTheRunningSeason_WhenGivenNone()
    {
        var standings = await SeasonTools().GetSeasonStandings();
        var summary = await SeasonTools().GetSeason();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(standings.Select(s => s.TeamName), Is.EqualTo(Alpha));
            Assert.That(summary.SeasonName, Is.EqualTo("Spring"));
        }
    }

    [Test]
    public async Task ASeasonTool_RefusesAnUnknownSeason_AndBetweenSeasonsUsesTheLatest()
    {
        var unknown = await Assert.ThrowsAsync<ToolException>(() => SeasonTools().GetSeasonSchedule(_season.SeasonID + 1000));
        Assert.That(unknown!.Message, Does.Contain($"no season {_season.SeasonID + 1000}").And.Contain("list_seasons"));

        _time.SetUtcNow(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        // Between seasons: the latest, as the slash commands and the season pages show
        var latest = await SeasonTools().GetSeasonStandings();
        var byID = await SeasonTools().GetSeasonStandings(_season.SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(latest.Select(s => s.TeamName), Is.EqualTo(Alpha));
            Assert.That(byID.Select(s => s.TeamName), Is.EqualTo(Alpha), "a season given by ID still answers");
        }
    }

    [Test]
    public async Task EverySeasonPage_ReadsTheRunningSeason()
    {
        var tools = SeasonTools();

        var schedule = await tools.GetSeasonSchedule();
        var stats = await tools.GetSeasonPlayerStats();
        var grades = await tools.GetSeasonGrades();
        var signups = await tools.GetSeasonSignups();
        await tools.GetSeasonBracket();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(schedule.Scheduled, Is.Empty);
            Assert.That(schedule.Unscheduled, Is.Empty);
            Assert.That(stats, Is.Empty);
            Assert.That(grades.Totals, Is.Empty);
            Assert.That(signups, Is.Empty);
        }
    }

    [Test]
    public async Task ListSeasons_ListsThem()
    {
        var seasons = await SeasonTools().ListSeasons();

        Assert.That(seasons.Results.Select(s => s.SeasonName), Does.Contain("Spring"));
    }

    [Test]
    public async Task ListSeasons_GivesTenToAPage_WithoutTeamNamesOrRosters()
    {
        for (var i = 1; i <= 10; i++)
            await _context.AddSeason($"Season {i}");

        var first = await SeasonTools().ListSeasons();
        var second = await SeasonTools().ListSeasons(page: 2);
        var sent = System.Text.Json.JsonSerializer.Serialize(first);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first.TotalCount, Is.EqualTo(11));
            Assert.That(first.Results, Has.Length.EqualTo(10));
            Assert.That(second.Results, Has.Length.EqualTo(1));
            Assert.That(sent, Does.Not.Contain("TeamNames").And.Not.Contain("Roster").And.Not.Contain("Alpha"));
        }
    }

    [Test]
    public async Task TeamTools_ShowATeam_AndRefuseAnUnknownOne()
    {
        var tools = new TeamTools(ToolCaller.Anonymous, new GrifballWebApp.Application.Seasons.SeasonVisibility(_context, _time), new TeamPageService(_context, _time), new TeamHistoryService(_context, new GrifballWebApp.Application.Seasons.SeasonVisibility(_context, _time), _time), Vods());

        var team = await tools.GetTeam(_team.TeamID);
        var matches = await tools.GetTeamMatches(_team.TeamID);
        var history = await tools.GetTeamHistory(_team.TeamID);
        var vods = await tools.GetTeamVods(_team.TeamID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(team.TeamName, Is.EqualTo("Alpha"));
            Assert.That(matches, Is.Empty);
            Assert.That(history.Seasons.Select(t => t.TeamName), Is.EqualTo(Alpha));
            Assert.That(vods, Is.Empty);
            Assert.That((await Assert.ThrowsAsync<ToolException>(() => tools.GetTeam(_team.TeamID + 1000)))!.Message, Does.Contain("search"));
            await Assert.ThrowsAsync<ToolException>(() => tools.GetTeamMatches(_team.TeamID + 1000));
            await Assert.ThrowsAsync<ToolException>(() => tools.GetTeamHistory(_team.TeamID + 1000));
            await Assert.ThrowsAsync<ToolException>(() => tools.GetTeamVods(_team.TeamID + 1000));
        }
    }

    [Test]
    public async Task PlayerTools_AreTheCallersOwn_WhenNoPlayerIsNamed()
    {
        var tools = PlayerTools(new ToolCaller(_captain.Id, ["Player"]));

        var me = await tools.WhoAmI();
        var profile = await tools.GetPlayer();
        var history = await tools.GetPlayerHistory();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(me.UserID, Is.EqualTo(_captain.Id));
            Assert.That(me.Gamertag, Is.EqualTo("CaptainGT"));
            Assert.That(me.Roles, Is.EqualTo(PlayerRole));
            Assert.That(profile.UserID, Is.EqualTo(_captain.Id));
            Assert.That(history.Select(h => h.TeamName), Is.EqualTo(Alpha));
        }
    }

    [Test]
    public async Task PlayerTools_RefuseAnUnknownPlayer()
    {
        var tools = PlayerTools(new ToolCaller(_captain.Id, []));
        var unknown = _captain.Id + 1000;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Assert.ThrowsAsync<ToolException>(() => tools.GetPlayer(unknown)))!.Message, Does.Contain($"no player {unknown}"));
            await Assert.ThrowsAsync<ToolException>(() => tools.GetPlayerCommendations(unknown));
            await Assert.ThrowsAsync<ToolException>(() => tools.GetPlayerHistory(unknown));
            await Assert.ThrowsAsync<ToolException>(() => tools.GetPlayerVods(unknown));
            Assert.That((await Assert.ThrowsAsync<ToolException>(() => tools.GetPlayerRank(gamertag: "NobodyHasThis")))!.Message, Does.Contain("NobodyHasThis"));
        }
        var mine = await tools.GetPlayerRank();
        var byID = await tools.GetPlayerRank(userID: _captain.Id);
        var nobody = await PlayerTools(new ToolCaller(unknown, [])).WhoAmI();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(mine.UserID, Is.EqualTo(_captain.Id), "no player named: the caller");
            Assert.That(byID.UserID, Is.EqualTo(_captain.Id));
            Assert.That((await Assert.ThrowsAsync<ToolException>(() => tools.GetPlayerRank(userID: unknown)))!.Message, Does.Contain("on no leaderboard"));
            Assert.That(nobody.Gamertag, Is.Null, "a caller with no profile has no gamertag");
        }
    }

    [Test]
    public async Task MatchTools_ShowASeasonMatch_AndRefuseUnknownOnes()
    {
        var other = await _context.AddTeamWithCaptain(_season, "OtherGT", 9_100_001);
        var match = SeasonMatch.Seed(_season.SeasonID, _team.TeamID, other.TeamID);
        _context.SeasonMatches.Add(match);
        await _context.SaveChangesAsync();
        var tools = MatchTools(new ToolCaller(_captain.Id, []));

        var page = await tools.GetSeasonMatch(match.SeasonMatchID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.HomeTeamName, Is.EqualTo("Alpha"));
            await Assert.ThrowsAsync<ToolException>(() => tools.GetSeasonMatch(match.SeasonMatchID + 1000));
            await Assert.ThrowsAsync<ToolException>(() => tools.GetGame(Guid.NewGuid()));
        }
    }

    [Test]
    public async Task MatchTools_GetGame_IsNoGameOfASeasonNotAnnouncedYet_ToAnyoneButStaff()
    {
        var seeded = await SeasonMatchTestData.SeedAsync(_context);
        var game = await SeasonMatchTestData.AddMatchAsync(_context, DateTime.UtcNow, [301, 302], Outcomes.Won, [303, 304], Outcomes.Lost);
        _context.Set<SeriesGame>().Add(new SeriesGame { SeasonMatchID = seeded.SeasonMatch.SeasonMatchID, GameNumber = 1, MatchID = game.MatchID });
        seeded.Season.AnnounceAt(null);
        await _context.SaveChangesAsync();

        var asStaff = await MatchTools(new ToolCaller(_captain.Id, ["Commissioner"])).GetGame(game.MatchID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(asStaff.MatchID, Is.EqualTo(game.MatchID), "staff set seasons up");
            Assert.That((await Assert.ThrowsAsync<ToolException>(() => MatchTools(new ToolCaller(_captain.Id, [])).GetGame(game.MatchID)))!.Message,
                Does.Contain("no recorded game"), "a player is told no more than for a game that was never pulled");
        }
    }

    [Test]
    public async Task MatchTools_SuggestTimesForASeasonMatch_AndRefuseUnknownOnes()
    {
        // A season with no timeslots: nothing to suggest, but it's a match
        var other = await _context.AddTeamWithCaptain(_season, "OtherGT", 9_100_001);
        var match = SeasonMatch.Seed(_season.SeasonID, _team.TeamID, other.TeamID);
        _context.SeasonMatches.Add(match);
        await _context.SaveChangesAsync();
        var tools = MatchTools(new ToolCaller(_captain.Id, []));

        var suggestions = await tools.SuggestMatchTimes(match.SeasonMatchID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(suggestions, Is.Empty);
            await Assert.ThrowsAsync<ToolException>(() => tools.SuggestMatchTimes(match.SeasonMatchID + 1000));
        }
    }

    [Test]
    public async Task BrowseTools_Search_AndRefuseAnUnknownLateLeagueSeason()
    {
        var tools = new BrowseTools(ToolCaller.Anonymous, new QuickSearchService(_context, new GrifballWebApp.Application.Seasons.SeasonVisibility(_context, _time)), Leaderboards(), new MatchmakingStatsService(_context),
            new GrifballWebApp.Application.Home.HomeEventsService(new GrifballWebApp.Application.Seasons.SeasonVisibility(_context, _time), _time));

        var hits = await tools.Search("Captain");
        var leaderboards = await tools.GetLeaderboards();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(hits.Players.Select(p => p.UserID), Does.Contain(_captain.Id));
            Assert.That(leaderboards.RingLeaders, Is.Empty, "no titles yet");
            Assert.That(await tools.ListLateLeagueSeasons(), Is.Empty);
            Assert.That((await Assert.ThrowsAsync<ToolException>(() => tools.GetLateLeagueSeason(4242)))!.Message, Does.Contain("list_late_league_seasons"));
        }
    }

    [Test]
    public async Task BrowseTools_UpcomingEvents_AreTheCalendars_AndSeasonTools_GiveASeasonsTimes()
    {
        var browse = new BrowseTools(ToolCaller.Anonymous, new QuickSearchService(_context, new GrifballWebApp.Application.Seasons.SeasonVisibility(_context, _time)), Leaderboards(),
            new MatchmakingStatsService(_context), new GrifballWebApp.Application.Home.HomeEventsService(new GrifballWebApp.Application.Seasons.SeasonVisibility(_context, _time), _time));

        var events = await browse.GetUpcomingEvents();
        var none = await SeasonTools().GetSeasonAvailability(_season.SeasonID);
        await new GrifballWebApp.Application.Availability.AvailabilityService(_context).UpdateSeasonAvailability(new GrifballWebApp.Application.Availability.SeasonAvailabilityDto
        {
            SeasonID = _season.SeasonID,
            Timeslots = [Slot(DayOfWeek.Friday, 20), Slot(DayOfWeek.Monday, 19), Slot(DayOfWeek.Friday, 19)],
        }, CancellationToken.None);
        var times = await SeasonTools().GetSeasonAvailability(_season.SeasonID);
        var unknown = await Assert.ThrowsAsync<ToolException>(() => SeasonTools().GetSeasonAvailability(_season.SeasonID + 1000));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(events.Select(e => (e.SeasonID, e.EventType)), Does.Contain((_season.SeasonID, GrifballWebApp.Application.Home.EventType.Season)), "it runs until March");
            Assert.That(none, Is.Empty, "none set");
            Assert.That(times.Select(t => $"{t.DayOfWeek} {t.Time:HH:mm}"), Is.EqualTo(ByDayThenTime), "as /availability show orders them");
            Assert.That(unknown?.Message, Does.Contain("list_seasons"));
        }
    }

    private static PersonalTools Personal(IServiceProvider services, ToolCaller caller) => ActivatorUtilities.CreateInstance<PersonalTools>(services, caller);

    [Test]
    public async Task PersonalTools_QueueStatus_IsTheQueuesSize_AndWhereTheCallerStands()
    {
        await using var services = ChatServices();
        var queued = await _context.AddUser("queued", gamertag: "QueuedGT");
        _context.QueuedPlayer.Add(GrifballWebApp.Domain.LateLeague.QueuedPlayer.Seed(queued.Id, _time.GetUtcNow().UtcDateTime));
        await _context.SaveChangesAsync();

        var anyone = await Personal(services, ToolCaller.Anonymous).GetQueueStatus();
        var captain = await Personal(services, new ToolCaller(_captain.Id, PlayerRole)).GetQueueStatus();
        var inIt = await Personal(services, new ToolCaller(queued.Id, PlayerRole)).GetQueueStatus();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(anyone, Is.EqualTo(new LateLeagueQueueDto(1, null, null)));
            Assert.That(captain, Is.EqualTo(new LateLeagueQueueDto(1, false, false)));
            Assert.That(inIt, Is.EqualTo(new LateLeagueQueueDto(1, true, false)));
        }
    }

    [Test]
    public async Task PersonalTools_MyAccount_IsTheCallersInPrivate_AndRefusedInPublicOrWithoutAnAccount()
    {
        await using var services = ChatServices();
        var region = GrifballWebApp.Domain.Shared.Region.Seed("Tools Region");
        _context.Regions.Add(region);
        _context.UserLogins.Add(new GrifballWebApp.Domain.Players.UserLogin { UserId = _captain.Id, LoginProvider = "Discord", ProviderKey = "42", ProviderDisplayName = "Discord" });
        var placeholder = await _context.AddUser("OldTag");
        _context.GamertagClaims.Add(GrifballWebApp.Domain.Archive.GamertagClaim.ClaimedByUser(_captain.Id, null, "OldTag", "OLDTAG", placeholder.Id, null, null));
        await _context.SaveChangesAsync();
        await services.GetRequiredService<RegionService>().Set(_captain.Id, region.RegionID);

        var mine = await Personal(services, new ToolCaller(_captain.Id, PlayerRole)).GetMyAccount();
        var inPublic = await Assert.ThrowsAsync<ToolException>(() => Personal(services, new ToolCaller(_captain.Id, PlayerRole) { InPublic = true }).GetMyAccount());
        var noAccount = await Assert.ThrowsAsync<ToolException>(() => Personal(services, ToolCaller.Anonymous).GetMyAccount());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(mine.UserID, Is.EqualTo(_captain.Id));
            Assert.That(mine.Region, Is.EqualTo("Tools Region"));
            // Their main Xbox account is one they sign in with too (User.MainAccountLogins)
            Assert.That(mine.SignIns, Is.SupersetOf(DiscordSignIn));
            Assert.That(mine.GamertagClaims.Select(c => c.Gamertag), Is.EqualTo(OldTag));
            Assert.That(mine.GamertagClaims.Single().RejectionReason, Is.Null, "not decided yet");
            Assert.That(inPublic?.Message, Is.EqualTo(PersonalTools.NotInPublic));
            Assert.That(noAccount?.Message, Does.Contain("no site account"));
        }
    }

    private static IEnumerable<System.Reflection.MethodInfo> AllTools() => GrifTools.All.SelectMany(set => GrifTools.Methods(set.Type));

    [Test]
    public void EveryTool_AndEachOfItsParameters_IsDescribed()
    {
        var undescribed = AllTools()
            .SelectMany(m => m.GetParameters()
                .Where(p => p.ParameterType != typeof(CancellationToken) && p.GetCustomAttributes(typeof(ToolDescription), false).Length == 0)
                .Select(p => $"{m.DeclaringType!.Name}.{m.Name}({p.Name})"))
            .ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(AllTools(), Is.Not.Empty);
            Assert.That(undescribed, Is.Empty, "the model reads these to pick a tool and fill it in");
        }
    }

    [Test]
    public void EffectByName_MatchesEachToolsSet_ForAReadOnlyAccessTokensFilter()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GrifTools.EffectByName["get_season_standings"], Is.EqualTo(ToolEffect.ReadsOnly));
            Assert.That(GrifTools.EffectByName["pull_season_match_games"], Is.EqualTo(ToolEffect.QueuesHaloPull));
            Assert.That(GrifTools.EffectByName["decide_gamertag_claim"], Is.EqualTo(ToolEffect.ChangesData));
            Assert.That(GrifTools.EffectByName["merge_users"], Is.EqualTo(ToolEffect.ChangesData));
            Assert.That(GrifTools.EffectByName["list_duplicate_users"], Is.EqualTo(ToolEffect.ReadsOnly));
            Assert.That(GrifTools.EffectByName.Keys, Is.EquivalentTo(AllTools().Select(GrifTools.Name)));
        }
    }

    [Test]
    public void ToolNames_AreSnakeCase_AndUnique()
    {
        var names = AllTools().Select(GrifTools.Name).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(names, Is.Unique);
            Assert.That(names, Has.All.Match("^[a-z]+(_[a-z]+)*$"));
            Assert.That(names, Does.Contain("get_season_standings").And.Contain("who_am_i"));
        }
    }

    [Test]
    public void TheMcpServer_HasOneToolPerMethod_MarkedWithWhatItDoes()
    {
        var tools = GrifMcp.Tools(GrifTools.All).ToDictionary(t => t.ProtocolTool.Name, t => t.ProtocolTool.Annotations);
        var names = GrifTools.All.SelectMany(s => GrifTools.Methods(s.Type).Select(m => (Name: GrifTools.Name(m), s.Effect))).ToList();
        var reading = names.Where(n => n.Effect is ToolEffect.ReadsOnly).Select(n => tools[n.Name]).ToList();
        var changing = names.Where(n => n.Effect is ToolEffect.ChangesData).Select(n => tools[n.Name]).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(tools.Keys, Is.EquivalentTo(AllTools().Select(GrifTools.Name)));
            Assert.That(reading.Select(a => a?.ReadOnlyHint), Has.All.True);
            Assert.That(reading.Select(a => a?.OpenWorldHint), Has.All.False);
            Assert.That(tools["pull_season_match_games"]?.ReadOnlyHint, Is.False, "its pull saves the games it finds: clients ask first");
            Assert.That(tools["pull_season_match_games"]?.OpenWorldHint, Is.True, "it reaches Halo");
            Assert.That(tools["pull_season_match_games"]?.IdempotentHint, Is.False, "a second pull can save games played since");
            Assert.That(tools["pull_xbox_account_games"]?.ReadOnlyHint, Is.False);
            Assert.That(tools["pull_xbox_account_games"]?.OpenWorldHint, Is.True);
            Assert.That(changing, Is.Not.Empty);
            Assert.That(changing.Select(a => a?.ReadOnlyHint), Has.All.False, "staff's actions change data: clients ask first");
            Assert.That(changing.Select(a => a?.DestructiveHint), Has.All.True, "a result undone, a claim decided");
            Assert.That(names.Where(n => n.Effect is ToolEffect.ChangesData && tools[n.Name]?.OpenWorldHint == true).Select(n => n.Name), Is.EquivalentTo(StaffReachingHalo), "they call Halo's API");
            Assert.That(names.Where(n => n.Effect is not ToolEffect.ChangesData).Select(n => tools[n.Name]?.DestructiveHint), Has.All.False, "reads and pulls change or delete nothing");
        }
    }

    [Test]
    public void TheChatTools_AreAllTools()
    {
        Assert.That(GrifTools.Chat, Is.SubsetOf(AllTools().Select(GrifTools.Name)).And.Unique);
    }

    [Test]
    public void APrivateOnlyTool_IsOnNoPublicList()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GrifTools.PrivateOnly, Is.SubsetOf(AllTools().Select(GrifTools.Name)).And.Contains(GrifTools.GetMyAccount));
            Assert.That(GrifTools.Chat.Intersect(GrifTools.PrivateOnly), Is.Empty, "a channel's short list");
            Assert.That(GrifTools.EveryPublic.Intersect(GrifTools.PrivateOnly), Is.Empty, "a channel's long list");
            Assert.That(GrifTools.PrivateChat, Is.SupersetOf(GrifTools.PrivateOnly));
            Assert.That(GrifTools.Every, Is.SupersetOf(GrifTools.PrivateOnly));
        }
    }

    [Test]
    public async Task AnAnonymousCaller_NamesThePlayer_ForEveryToolAboutThem()
    {
        var tools = PlayerTools(ToolCaller.Anonymous);

        var me = await tools.WhoAmI();
        var named = await tools.GetPlayer(_captain.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(me.UserID, Is.Null);
            Assert.That(me.Roles, Is.Empty);
            Assert.That(named.UserID, Is.EqualTo(_captain.Id));
            Assert.That((await Assert.ThrowsAsync<ToolException>(() => tools.GetPlayer()))!.Message, Does.Contain("no site account"));
            await Assert.ThrowsAsync<ToolException>(() => tools.GetPlayerHistory());
            await Assert.ThrowsAsync<ToolException>(() => tools.GetPlayerRank());
        }
    }

    [Test]
    public void GetCurrentTime_IsTheClocksTime_InUtcAndUnixSeconds()
    {
        var now = new ClockTools(_time).GetCurrentTime();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(now.Utc, Is.EqualTo(_time.GetUtcNow()));
            Assert.That(now.UnixSeconds, Is.EqualTo(_time.GetUtcNow().ToUnixTimeSeconds()));
        }
    }

    /// <summary>The services a chat host's scope has: the Application's, on the test's database and clock.</summary>
    private ServiceProvider ChatServices()
        => new ServiceCollection()
            .AddApplication(new ConfigurationBuilder().Build())
            .AddLogging()
            .AddSingleton(GrifballWebApp.Infrastructure.Test.HybridCaches.InMemory())
            .AddSingleton<TimeProvider>(_time)
            .AddSingleton<IApplicationDbContext>(_context)
            .AddSingleton(Substitute.For<IDataPullService>())
            .AddSingleton(Substitute.For<IGetsertXboxUserService>())
            .AddSingleton(new YouTubeClient(new HttpClient(new FakeSourcesHandler(_ => FakeSourcesHandler.Status(HttpStatusCode.NotFound)))))
            .BuildServiceProvider();

    private static AIFunction Function(IEnumerable<AITool> tools, string name) => tools.OfType<AIFunction>().Single(t => t.Name == name);

    [Test]
    public async Task AIFunctions_AreTheNamedTools_RunAsTheCaller()
    {
        await using var services = ChatServices();

        var tools = GrifTools.AIFunctions(services.GetRequiredService<IServiceScopeFactory>(), new ToolCaller(_captain.Id, PlayerRole), GrifTools.Chat);
        var me = await Function(tools, "who_am_i").InvokeAsync(new AIFunctionArguments());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(tools.Select(t => t.Name), Is.EquivalentTo(GrifTools.Chat));
            Assert.That(Json(me).GetProperty("userID").GetInt32(), Is.EqualTo(_captain.Id));
        }
    }

    [Test]
    public async Task AIFunctions_GiveARefusal_AsTheToolsResult()
    {
        await using var services = ChatServices();
        var tools = GrifTools.AIFunctions(services.GetRequiredService<IServiceScopeFactory>(), ToolCaller.Anonymous, GrifTools.Chat);

        Assert.That(tools.Select(t => t.Name), Does.Not.Contain("pull_season_match_games").And.Not.Contain("pull_xbox_account_games"), "an anonymous caller has no role to pull with");
        var unknown = await Function(tools, "get_season").InvokeAsync(new AIFunctionArguments { ["seasonID"] = 987654 });
        var aboutMe = await Function(tools, "get_player").InvokeAsync(new AIFunctionArguments());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(unknown, Is.EqualTo("Refused: There is no season 987654: list_seasons has their IDs."));
            Assert.That(aboutMe?.ToString(), Does.StartWith("Refused: You have no site account"));
        }
    }

    /// <summary>A function's result as JSON, whether it gave it marshalled or as its own value.</summary>
    private static System.Text.Json.JsonElement Json(object? result)
        => result is System.Text.Json.JsonElement json ? json : System.Text.Json.JsonSerializer.SerializeToElement(result, AIJsonUtilities.DefaultOptions);

    /// <summary>A clock a scope makes, which says when its scope is done with it.</summary>
    private sealed class ScopedClock(DateTimeOffset now) : FakeTimeProvider(now), IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    [Test]
    public async Task AIFunctions_RunEachCallInAScopeOfItsOwn()
    {
        // The bot saves its streamed reply on its own scope's context meanwhile: a tool sharing it would race those saves
        var clocks = new List<ScopedClock>();
        await using var services = new ServiceCollection()
            .AddScoped<TimeProvider>(_ =>
            {
                var clock = new ScopedClock(_time.GetUtcNow());
                clocks.Add(clock);
                return clock;
            })
            .BuildServiceProvider();
        var now = Function(GrifTools.AIFunctions(services.GetRequiredService<IServiceScopeFactory>(), ToolCaller.Anonymous, GrifTools.Chat), "get_current_time");

        await now.InvokeAsync(new AIFunctionArguments());
        await now.InvokeAsync(new AIFunctionArguments());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(clocks, Has.Count.EqualTo(2), "a scope per call");
            Assert.That(clocks.Select(c => c.Disposed), Has.All.True, "each scope ended with its call");
        }
    }

    [Test]
    public void ARoleTool_IsForItsRoles_AndTheRestForAnyone()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GrifTools.RolesByName["pull_season_match_games"], Is.EquivalentTo(Pullers));
            Assert.That(GrifTools.RolesByName["pull_xbox_account_games"], Is.EquivalentTo(Pullers));
            Assert.That(GrifTools.RolesByName["get_commissioner_dashboard"], Is.EquivalentTo(Staff));
            Assert.That(GrifTools.RolesByName["decide_reschedule"], Is.EquivalentTo(Staff));
            Assert.That(GrifTools.RolesByName["publish_season_rules"], Is.EquivalentTo(Staff));
            Assert.That(GrifTools.RolesByName["forfeit_season_match"], Is.EquivalentTo(Staff));
            Assert.That(GrifTools.RolesByName["decide_gamertag_claim"], Is.EquivalentTo(SysadminOnly));
            Assert.That(GrifTools.RolesByName["list_pending_gamertag_claims"], Is.EquivalentTo(SysadminOnly));
            Assert.That(GrifTools.RolesByName["list_duplicate_users"], Is.EquivalentTo(SysadminOnly));
            Assert.That(GrifTools.RolesByName["list_user_merges"], Is.EquivalentTo(SysadminOnly));
            Assert.That(GrifTools.RolesByName["merge_duplicate_user"], Is.EquivalentTo(SysadminOnly));
            Assert.That(GrifTools.RolesByName["dismiss_duplicate_user"], Is.EquivalentTo(SysadminOnly));
            Assert.That(GrifTools.RolesByName["merge_users"], Is.EquivalentTo(SysadminOnly));
            Assert.That(GrifTools.RolesByName["undo_user_merge"], Is.EquivalentTo(SysadminOnly));
            Assert.That(GrifTools.Methods(typeof(SeasonTools)).Concat(GrifTools.Methods(typeof(TeamTools))).Select(m => GrifTools.RolesByName[GrifTools.Name(m)]), Has.All.Empty, "the site's public pages' tools are for anyone");
            Assert.That(GrifTools.Methods(typeof(StaffTools)).Concat(GrifTools.Methods(typeof(CommissionerTools))).Concat(GrifTools.Methods(typeof(SysadminTools)))
                .Select(m => GrifTools.RolesByName[GrifTools.Name(m)]), Has.None.Empty, "every staff tool names its roles");
        }
    }

    [Test]
    public void IsReadOnlyTool_AnUnknownName_FailsClosed()
    {
        // GetValueOrDefault's default for a missing key is default(ToolEffect), which is ReadsOnly (0): that would make
        // an unknown tool name read-only by accident. IsReadOnlyTool must refuse it instead (#549 review).
        Assert.That(GrifTools.IsReadOnlyTool("not_a_real_tool"), Is.False);
    }

    [Test]
    public void IsReadOnlyTool_AgreesWithEffectByName_ForEveryRealTool()
    {
        using (Assert.EnterMultipleScope())
        {
            foreach (var (name, effect) in GrifTools.EffectByName)
                Assert.That(GrifTools.IsReadOnlyTool(name), Is.EqualTo(effect is ToolEffect.ReadsOnly), name);
        }
    }
}
