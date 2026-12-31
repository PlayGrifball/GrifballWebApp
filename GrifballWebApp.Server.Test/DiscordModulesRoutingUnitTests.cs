using GrifballWebApp.Application;
using GrifballWebApp.Application.Availability;
using GrifballWebApp.Application.Brackets;
using GrifballWebApp.Application.Championships;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Dtos;
using GrifballWebApp.Application.Grades;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Historical.Vods;
using GrifballWebApp.Application.Home;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Application.Leaderboards;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Application.MatchPlanner;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Application.Notifications;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Reschedule;
using GrifballWebApp.Application.Scheduler;
using GrifballWebApp.Application.Search;
using GrifballWebApp.Application.SeasonMatchPage;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.TeamPage;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.TeamStandings;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Infrastructure.Jobs;
using GrifballWebApp.Infrastructure.SeasonMatchPage;
using GrifballWebApp.Server.Commands;
using GrifballWebApp.Server.Matchmaking;
using GrifballWebApp.Server.Signups;
using GrifballWebApp.Server.Teams;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NetCord;
using NetCord.Rest;
using NetCord.Services;
using NetCord.Services.ApplicationCommands;
using NetCord.Services.ComponentInteractions;
using NSubstitute;
using Quartz;
using Quartz.Extensibility;
using MsOptions = Microsoft.Extensions.Options.Options;
using LeagueTeam = GrifballWebApp.Domain.League.Team;
using Season = GrifballWebApp.Domain.League.Season;
using Trade = GrifballWebApp.Domain.League.Trade;
using TradeSeason = GrifballWebApp.Domain.League.TradeSeason;
using TradeStatus = GrifballWebApp.Domain.League.TradeStatus;
using User = GrifballWebApp.Domain.Players.User;

namespace GrifballWebApp.Server.Test;

/// <summary>
/// The server's NetCord modules, as Program.cs registers them (AddModules on the server assembly), run in-process: a
/// command or component interaction read from Discord's JSON is executed by NetCord's own services, which bind its
/// options and build the module from DI, and the module hands it to its handler, real over a temp-file SQLite
/// GrifballContext (Quartz, Discord's REST and the Halo pull substituted). The caller is staff with a gamertag, and each
/// case is set up so its handler method gives a reply no other method gives: the reply shows the interaction reached the
/// right method, with its options bound to the right parameters. No host or gateway.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class DiscordModulesRoutingUnitTests : SqliteGrifballContextFixture
{
    private const ulong CallerDiscordID = 909090;
    private const string NotSignedUp = "77";
    private static readonly DateTime Now = new(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly JobKey Cleanup = new("cleanup", "Maintenance");
    private static readonly JobKey PullJob = OnDemandJobs.JobKeyOf(typeof(SeasonMatchPullJob));

    private static readonly ApplicationCommandService<ApplicationCommandContext, AutocompleteInteractionContext> SlashCommands = CommandsOf();
    private static readonly ApplicationCommandService<UserCommandContext> UserCommandModules = UserCommandsOf();
    private static readonly ComponentInteractionService<ButtonInteractionContext> ButtonModules = ComponentsOf<ButtonInteractionContext>();
    private static readonly ComponentInteractionService<StringMenuInteractionContext> StringMenuModules = ComponentsOf<StringMenuInteractionContext>();
    private static readonly ComponentInteractionService<ModalInteractionContext> ModalModules = ComponentsOf<ModalInteractionContext>();

    private static ApplicationCommandService<ApplicationCommandContext, AutocompleteInteractionContext> CommandsOf()
    {
        var service = new ApplicationCommandService<ApplicationCommandContext, AutocompleteInteractionContext>();
        service.AddModules(typeof(Program).Assembly);
        return service;
    }

    private static ApplicationCommandService<UserCommandContext> UserCommandsOf()
    {
        var service = new ApplicationCommandService<UserCommandContext>();
        service.AddModules(typeof(Program).Assembly);
        return service;
    }

    private static ComponentInteractionService<TContext> ComponentsOf<TContext>() where TContext : IComponentInteractionContext
    {
        var service = new ComponentInteractionService<TContext>();
        service.AddModules(typeof(Program).Assembly);
        return service;
    }

    private readonly FakeRestRequestHandler _rest = new();
    private readonly List<InteractionCallbackProperties> _callbacks = [];
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Now));
    private readonly IDiscordGamertagSetter _discordSetter = Substitute.For<IDiscordGamertagSetter>();
    private ServiceProvider? _services;

    /// <summary>The seeded rows the cases name: the caller, the season, the match, two pending claims, the pull job.</summary>
    private Dictionary<string, string> _seeded = [];

    [TearDown]
    public async Task TearDownServices()
    {
        _rest.Dispose();
        if (_services is not null)
            await _services.DisposeAsync();
    }

    private Task<InteractionCallbackResponse?> SendResponse(IInteraction _, InteractionCallbackProperties callback, bool __, RestRequestProperties? ___, CancellationToken ____)
    {
        _callbacks.Add(callback);
        return Task.FromResult<InteractionCallbackResponse?>(null);
    }

    private RestClient Rest() => new(new RestClientConfiguration { RequestHandler = _rest });

    /// <summary>
    /// A staff caller (Sysadmin, Commissioner, Player) with a gamertag; season Winter, its signups open, with teams Grifs
    /// and Rivals and a match between them; two pending gamertag claims.
    /// </summary>
    private async Task Seed()
    {
        var caller = await AddUser(CallerDiscordID, "Staffer", "Sysadmin", "Commissioner", "Player");
        var season = Season.Seed(seasonName: "Winter").WithDates(signupsOpen: Now.AddDays(-1), signupsClose: Now.AddDays(5), draftStart: Now.AddDays(8),
            seasonStart: Now.AddDays(10), seasonEnd: Now.AddDays(60), publicAt: Now.AddDays(-2));
        Db.Seasons.Add(season);
        await Db.SaveChangesAsync();
        var match = await AddSeasonMatch(season, await AddTeam(season, "Grifs"), await AddTeam(season, "Rivals"));
        var claimant = await AddDiscordOnlyUser(7, "Claimant");
        var approve = GamertagClaim.ClaimedByUser(claimantUserID: claimant.Id, gamertag: "OldTagA", normalizedGamertag: "OLDTAGA");
        var reject = GamertagClaim.ClaimedByUser(claimantUserID: claimant.Id, gamertag: "OldTagB", normalizedGamertag: "OLDTAGB");
        Db.Set<GamertagClaim>().AddRange(approve, reject);
        await Db.SaveChangesAsync();
        _seeded = new()
        {
            ["{caller}"] = caller.Id.ToString(),
            ["{season}"] = season.SeasonID.ToString(),
            ["{match}"] = match.SeasonMatchID.ToString(),
            ["{claimA}"] = approve.GamertagClaimID.ToString(),
            ["{claimB}"] = reject.GamertagClaimID.ToString(),
            ["{pullJob}"] = $"{PullJob.Group}/{PullJob.Name}",
        };
    }

    private string Fill(string text) => _seeded.Aggregate(text, (filled, row) => filled.Replace(row.Key, row.Value, StringComparison.Ordinal));

    /// <summary>Each module's handler over the test's database: the services real, past what touches Quartz, Discord or Halo.</summary>
    private ServiceProvider Services()
    {
        var urls = Urls();
        var stats = new SeasonStatsService(Db);
        var seasons = new SeasonService(Db, stats, new GrifballWebApp.Application.Seasons.SeasonVisibility(Db, _time), _time);
        var lookups = new CommandLookups(Db, seasons, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db));
        var caller = new DiscordCaller(Db);
        var queue = Substitute.For<IQueueRepository>();
        // In the queue already: /queue join and its button are refused; /queue leave too, as nothing is removed
        queue.PlayerState(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(c => new QueuePlayerState(c.Arg<int>(), true, InQueue: true, InMatch: false, QueueCount: 1));
        queue.PlayerStateByDiscord((long)CallerDiscordID, Arg.Any<CancellationToken>()).Returns(new QueuePlayerState(1, true, InQueue: true, InMatch: false, QueueCount: 1));
        var membership = new QueueMembership(queue, Db);
        var (schedulers, history) = QuartzStore();
        var brackets = Substitute.For<IBracketService>();
        brackets.GetBracketsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(new BracketDto { WinnerRounds = [], LoserRounds = [] });
        var dataPull = Substitute.For<IDataPullService>();
        var seasonMatches = new SeasonMatchService(Db, dataPull, brackets, new ChampionshipService(Db));
        var teams = new TeamService(Db, Substitute.For<IDatabaseLocks>(), _time);
        var reschedules = new RescheduleService(Db, Substitute.For<IOutbox>());
        var suggestions = new RescheduleSuggestions(lookups, new GrifballWebApp.Application.Scheduling.SchedulingService(Db, _time));
        var signups = new SignupsService(Db, _time);
        var vods = new VodService(Db, null!, MsOptions.Create(new YouTubeOptions()), null!);
        var leaderboards = new LeaderboardsService(Db, stats, new MatchmakingStatsService(Db), GrifballWebApp.Infrastructure.Test.HybridCaches.Uncached(), new GrifballWebApp.Application.Leaderboards.MemoryLeaderboardsGeneration());
        var recentMatches = new DiscordCommandsHandler(lookups, new GrifballWebApp.Application.Tools.HaloTools(Db, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db)));
        _discordSetter.SetGamertagForDiscordUser(Arg.Any<ulong>(), Arg.Any<string?>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((string?)null);
        var admin = new AdminCommandsHandler(caller, lookups, reschedules,
            new GrifballWebApp.Application.Commissioner.CommissionerDashboardService(reschedules, new GrifballWebApp.Application.EventOrganizer.EventOrganizerService(Db),
                new GrifballWebApp.Application.StatFlags.StaffStatFlagService(Db), new GrifballWebApp.Application.Commissioner.SeasonDashboardService(Db), new GrifballWebApp.Application.Audit.StaffActionService(Db), new GrifballWebApp.Application.Trades.TradeService(Db, Substitute.For<GrifballWebApp.Application.Database.IDatabaseLocks>())), seasonMatches, new MatchPlannerService(Db), brackets, teams,
            new ScheduleRecommendations(Db, _time), new GrifballWebApp.Infrastructure.Scheduler.ScheduleRecommendationRuns(new OnDemandJobs(schedulers, history)),
            new JobsService(schedulers, history, new RecurringJobs().AddOnDemand<SeasonMatchPullJob>("season-match-pull", "Pulls a match's games"), _time),
            new GamertagClaimService(Db, Substitute.For<IUserMergeService>(), null, _time), dataPull, urls, signups);
        _services = new ServiceCollection()
            .AddSingleton<ApplicationCommandService<ApplicationCommandContext>>(SlashCommands)
            .AddSingleton(new HelpCommandsHandler(SlashCommands, urls))
            .AddSingleton(admin)
            .AddSingleton(new TradeCommandsHandler(caller, lookups, new GrifballWebApp.Application.Trades.TradeService(Db, Substitute.For<IDatabaseLocks>(), _time), urls))
            .AddSingleton(new LowPriorityCommandsHandler(caller, lookups, new GrifballWebApp.Application.Matchmaking.LowPriorityService(Db, new GrifballWebApp.Infrastructure.ContextDatabaseLocks(Db), MsOptions.Create(new GrifballWebApp.Application.Discord.DiscordOptions()))))
            .AddSingleton(new RosterCommandsHandler(caller, lookups, new RosterService(Db, new GrifballWebApp.Infrastructure.ContextDatabaseLocks(Db), _time)))
            .AddSingleton(new LateLeagueStaffCommandsHandler(caller, lookups,
                new GrifballWebApp.Application.Matchmaking.LateLeagueStaffService(Db, new GrifballWebApp.Infrastructure.ContextDatabaseLocks(Db), new QueueRepository(Db), MsOptions.Create(new GrifballWebApp.Application.Discord.DiscordOptions()), _time),
                new GrifballWebApp.Application.Matchmaking.PlayerStrikeService(Db, new GrifballWebApp.Infrastructure.ContextDatabaseLocks(Db), _time), new GrifballWebApp.Application.Matchmaking.MmrAdjustmentService(Db, new GrifballWebApp.Infrastructure.ContextDatabaseLocks(Db), _time)))
            .AddSingleton(new PersonalCommandsHandler(caller, lookups, membership, queue, null!, new RegionService(Db),
                new UserGamertagClaimService(Db, new GamertagMatching(Db), _time, MsOptions.Create(new UserClaimOptions())), signups, seasons,
                new AvailabilityService(Db), reschedules, urls, new SignupButtonHandler(Db, signups, urls), suggestions))
            .AddSingleton(suggestions)
            .AddSingleton(new BrowseCommandsHandler(leaderboards, new MatchmakingStatsService(Db), new HomeEventsService(new GrifballWebApp.Application.Seasons.SeasonVisibility(Db, _time), _time), new QuickSearchService(Db, new GrifballWebApp.Application.Seasons.SeasonVisibility(Db, _time)), lookups, urls))
            .AddSingleton(new LateLeagueEventCommandsHandler(new LateLeagueEventService(Db, _time), urls))
            .AddSingleton(new SeasonRulesCommandsHandler(caller, lookups, seasons, new GrifballWebApp.Application.Rules.SeasonRulesService(Db, _time), urls))
            .AddSingleton(new SeasonCommandsHandler(lookups, seasons, new TeamStandingsService(Db), new MatchPlannerService(Db), new GradesService(Db), signups, brackets, urls))
            .AddSingleton(new PlayerCommandsHandler(lookups, caller, new ProfileStatsService(Db, stats, new MatchmakingStatsService(Db)), new ProfileCommendationsService(Db),
                new DeploymentHistoryService(Db, _time), vods, urls, null!))
            .AddSingleton(new TeamCommandsHandler(lookups, new TeamPageService(Db, _time), new TeamHistoryService(Db, new GrifballWebApp.Application.Seasons.SeasonVisibility(Db, _time), _time), vods, urls))
            .AddSingleton(new MatchCommandsHandler(lookups, seasonMatches, new MatchDetailsService(Db), urls, null!, null!))
            .AddSingleton(recentMatches)
            .AddSingleton(new UserCommandsHandler(caller, _discordSetter))
            .AddSingleton(new DiscordVerifyPrompt(urls))
            .AddSingleton(new MatchmakingButtonHandler(membership, Substitute.For<IServiceScopeFactory>(), Db, null!, null!, new RecordingLogger<MatchmakingButtonHandler>()))
            .AddSingleton(new SignupButtonHandler(Db, signups, urls))
            .AddSingleton(new MatchmakingStringMenuHandler(Db, null!, null!))
            .AddSingleton(new BidDraftCommandsHandler(caller, lookups, new GrifballWebApp.Application.Draft.BidDraftService(Db, new GrifballWebApp.Infrastructure.ContextDatabaseLocks(Db), _time), urls, GrifballWebApp.Infrastructure.Test.HybridCaches.Uncached()))
            .AddSingleton(new DraftStringMenuHandler(Db, teams, new RecordingLogger<DraftStringMenuHandler>()))
            .BuildServiceProvider();
        return _services;
    }

    /// <summary>
    /// Quartz's store as a worker left it: nothing running, each on-demand run queued (a request adds nothing), the recurring
    /// job Maintenance/cleanup and the season match pull's on-demand job there.
    /// </summary>
    private static (ISchedulerFactory Schedulers, IExecutionHistoryStore History) QuartzStore()
    {
        var schedulers = Substitute.For<ISchedulerFactory>();
        var scheduler = Substitute.For<IScheduler>();
        schedulers.GetScheduler(Arg.Any<CancellationToken>()).Returns(scheduler);
        scheduler.SchedulerName.Returns("routing-test");
        scheduler.QueryFireInstances(Arg.Any<FireInstanceQuery>(), Arg.Any<CancellationToken>()).Returns(new PagedResult<FireInstance>([], false));
        scheduler.GetTriggerState(Arg.Any<TriggerKey>(), Arg.Any<CancellationToken>()).Returns(TriggerState.Normal);
        scheduler.GetTrigger(Arg.Any<TriggerKey>(), Arg.Any<CancellationToken>()).Returns((ITrigger?)null);
        scheduler.QueryJobs(Arg.Any<JobQuery>(), Arg.Any<CancellationToken>()).Returns(new PagedResult<JobHeader>([new JobHeader(Cleanup, "Cleans up", "Cleanup", true, false, false, false)], false));
        scheduler.QueryClusterNodes(Arg.Any<CancellationToken>()).Returns(new List<ClusterNode>());
        scheduler.Exists(Arg.Any<JobKey>(), Arg.Any<CancellationToken>()).Returns(true);
        var history = Substitute.For<IExecutionHistoryStore>();
        history.QueryExecutions(Arg.Any<ExecutionHistoryQuery>(), Arg.Any<CancellationToken>()).Returns(new PagedResult<ExecutionHistoryEntry>([], false));
        history.QueryJobRunStatuses(Arg.Any<JobRunStatusQuery>(), Arg.Any<CancellationToken>()).Returns(new PagedResult<JobRunStatus>([], false));
        return (schedulers, history);
    }

    /// <summary>The reply: the deferred response's edit (its text, else its embed's title), else the message sent.</summary>
    private string? Reply()
    {
        var edit = _rest.Requests.LastOrDefault(r => r.Method == HttpMethod.Patch);
        if (edit is null)
            return ((InteractionCallbackProperties<InteractionMessageProperties>)_callbacks[^1]).Data.Content;
        using var json = edit.Json;
        return json.RootElement.TryGetProperty("content", out var content) && content.ValueKind == System.Text.Json.JsonValueKind.String
            ? content.GetString()
            : json.RootElement.GetProperty("embeds")[0].GetProperty("title").GetString();
    }

    private (string Name, string Value)[] OptionsOf(string options)
        => options.Length == 0 ? [] : Fill(options).Split('|').Select(o => o.Split('=', 2)).Select(p => (p[0], p[1])).ToArray();

    /// <summary>The interaction's result was a success and its reply <paramref name="expected"/>; or, for an expected "!message",
    /// the handler threw that (the pipeline replies with it).</summary>
    private void AssertReplied(IExecutionResult result, string expected)
    {
        using (Assert.EnterMultipleScope())
        {
            if (expected.StartsWith('!'))
            {
                Assert.That(result, Is.InstanceOf<IExceptionResult>());
                Assert.That((result as IExceptionResult)?.Exception.Message, Is.EqualTo(expected[1..]));
            }
            else
            {
                Assert.That(result, Is.Not.InstanceOf<IFailResult>(), (result as IFailResult)?.Message);
                Assert.That(Reply(), Is.EqualTo(Fill(expected)));
            }
        }
    }

    [TestCase("admin dashboard", "", "Commissioner dashboard")]
    [TestCase("admin overdue", "", "Overdue matches")]
    [TestCase("admin medals", "", "The medals are refreshed.")]
    [TestCase("admin match report", "match={match}|match_id=not-a-guid|replaces=2", MatchCommandsHandler.NoSuchGame)]
    [TestCase("admin match forfeit", "match={match}|side=1", "Forfeited (away).")]
    [TestCase("admin match undo", "match={match}", "!This match has no result to undo")]
    [TestCase("admin match time", "match={match}|time=2026-11-20 20:00", "The match is set for <t:1795204800>.")]
    [TestCase("admin season generate", "season=Winter|home_matches=1|best_of=3", "The matches are made. Schedule them on [the season page](https://grif.test/season/{season}).")]
    [TestCase("admin bracket create", "season=Winter|participants=8|best_of=3|double_elimination=true", "The bracket is made. Seed it with /admin bracket seed, or set custom seeds on the site.")]
    [TestCase("admin bracket seed", "season=Winter", "The bracket is seeded by the standings.")]
    [TestCase("admin draft lock", "season=Winter", "The captains are locked.")]
    [TestCase("admin draft unlock", "season=Winter", "The captains are unlocked.")]
    [TestCase("admin draft settings", "type=1|money=500|season=Winter", "The season is drafted by bids: 500 for each team unless you set another for it, bids from 10, raises from 10, 4 players a team, 5 minutes a bid.")]
    [TestCase("admin draft money", "captain=Staffer|money=380|season=Winter", "This season isn't drafted by bids.")]
    [TestCase("admin draft fill-values", "save=true|season=Winter", "!This season isn't drafted by bids")]
    [TestCase("admin draft value", "player=Staffer|value=10|season=Winter", "This season isn't drafted by bids.")]
    [TestCase("admin draft remove-bid", "player=Staffer|season=Winter", "This season isn't drafted by bids.")]
    [TestCase("admin draft end-bidding", "season=Winter", "!This season isn't drafted by bids")]
    [TestCase("admin draft reopen-bidding", "season=Winter", "!This season isn't drafted by bids")]
    [TestCase("draft board", "season=Winter", "This season isn't drafted by bids.")]
    [TestCase("draft bid", "player=Staffer|amount=10|captain=Staffer|season=Winter", "This season isn't drafted by bids.")]
    [TestCase("admin roster add", "team=Grifs|player=Staffer", "!The draft isn't over yet: change the teams on the draft board")]
    [TestCase("admin roster remove", "team=Nobody's|player=Staffer|reason=0", RosterCommandsHandler.NoSuchTeam)]
    [TestCase("admin roster captain", "team=Grifs|player=Nobody", RosterCommandsHandler.NoSuchPlayer)]
    [TestCase("admin schedule show", "season=Winter", "Schedule (queued)")]
    [TestCase("admin schedule run", "season=Winter", "The recommendation is queued. See it with /admin schedule show.")]
    [TestCase("admin schedule apply", "recommendation=999", "That recommendation doesn't exist or was applied already.")]
    [TestCase("admin halo pull", "match_id=6f0c1c7e-1a52-4c11-9d7e-3f1c2b9a0a01", "Pulled: [the game](https://grif.test/match/6f0c1c7e-1a52-4c11-9d7e-3f1c2b9a0a01).")]
    [TestCase("admin jobs list", "", "Jobs")]
    [TestCase("admin jobs run", "job=Maintenance/cleanup", AdminCommandsHandler.Done)]
    [TestCase("admin jobs pause", "job={pullJob}|paused=true", "The job can't do that now (it is running or paused).")]
    [TestCase("admin claims list", "", "Pending gamertag claims")]
    [TestCase("admin claims approve", "claim={claimA}", "Approved.")]
    [TestCase("admin claims reject", "claim={claimB}|reason=No", "Rejected.")]
    [TestCase("admin lowpriority list", "", LowPriorityCommandsHandler.NoneOnIt)]
    [TestCase("admin lowpriority set", "player=Staffer|games=0", "Not on low priority.")]
    [TestCase("admin lateleague end", "match=id:999|winner=1", LateLeagueStaffCommandsHandler.NoSuchMatch)]
    [TestCase("admin lateleague cancel", "match=#999|requeue=true", LateLeagueStaffCommandsHandler.NoSuchMatch)]
    [TestCase("admin lateleague swap", "match=999|player=Staffer|other=Staffer", LateLeagueStaffCommandsHandler.NoSuchMatch)]
    [TestCase("admin lateleague queue-add", "player=Staffer", "Added to the queue.")]
    [TestCase("admin lateleague queue-remove", "player=Staffer", "They are not in the queue.")]
    [TestCase("admin lateleague queue-clear", "", LateLeagueStaffCommandsHandler.QueueWasEmpty)]
    [TestCase("admin strike give", "player=Staffer|reason=No show|until_lifted=true", "Strike given, banned from the queue until lifted.")]
    [TestCase("admin strike give", "player=Staffer|reason=No show|hours=2|days=1", LateLeagueStaffCommandsHandler.OneBanOnly)]
    [TestCase("admin strike lift", "player=Staffer", LateLeagueStaffCommandsHandler.NoBansInForce)]
    [TestCase("admin strike list", "player=Staffer", LateLeagueStaffCommandsHandler.NoStrikes)]
    [TestCase("admin rating adjust", "player=Staffer|change=10|reason=Corrected", "MMR 1000 -> 1010 (+10). Wins, losses and streaks are unchanged.")]
    [TestCase("reschedule suggest", "match={match}", "I have no time to suggest for that match: its season has no timeslots left, or it's missing a team.")]
    [TestCase("reschedule pending", "", "Pending reschedules")]
    [TestCase("reschedule decide", "request=999|approve=true|notes=Fine", "Reschedule request not found")]
    [TestCase("reschedule request", "match={match}|reason=Away|new_time=2026-11-20 20:00", "Your reschedule request is in, for <t:1795204800>. A commissioner will decide it.")]
    [TestCase("trade offer", "player=Nobody|for=Nobody", TradeCommandsHandler.NoSuchPlayer)]
    [TestCase("trade mine", "", "Your open trades")]
    [TestCase("trade list", "season=Winter", "Trades")]
    [TestCase("trade pending", "", "Trades to decide")]
    [TestCase("trade answer", "trade=999|accept=true", "!" + GrifballWebApp.Application.Trades.TradeService.NoSuchTrade)]
    [TestCase("trade withdraw", "trade=999", "!" + GrifballWebApp.Application.Trades.TradeService.NoSuchTrade)]
    [TestCase("trade decide", "trade=999|approve=true", "!" + GrifballWebApp.Application.Trades.TradeService.NoSuchTrade)]
    [TestCase("queue join", "", "You are already in the Late League queue!")]
    [TestCase("queue leave", "", "You are not in the Late League queue.")]
    [TestCase("queue status", "", "1 player is in the Late League queue.\nYou are in the queue.")]
    [TestCase("me region", "region=Europe", "Your region is set.")]
    [TestCase("me claim", "gamertag=OldTag", "No past records use that gamertag")]
    [TestCase("me claims", "", "Your gamertag claims")]
    [TestCase("me logins", "", "Your sign-ins")]
    [TestCase("signup", "season=Winter|team_name=Grifs|will_captain=true|draft_help=false",
        "You have signed up for Winter. Set the times you can play on [the signup form](https://grif.test/login?followUp=/season/{season}/signupForm).")]
    [TestCase("availability show", "season=Winter", "Winter availability")]
    [TestCase("leaderboard top", "", "All-time Rings")]
    [TestCase("leaderboard rank", "player=Staffer", "Staffer: all-time ranks")]
    [TestCase("lateleague seasons", "", "Late League seasons")]
    [TestCase("lateleague season", "season=nonsense", BrowseCommandsHandler.NoSuchLateLeagueSeason)]
    [TestCase("lateleague event", "", LateLeagueEventCommandsHandler.NoEventsYet)]
    [TestCase("lateleague event", "event=nonsense", LateLeagueEventCommandsHandler.NoSuchEvent)]
    [TestCase("events", "", "Upcoming events")]
    [TestCase("search", "query=winter", "Search: winter")]
    [TestCase("season list", "", "Seasons")]
    [TestCase("season info", "season=Winter", "Winter")]
    [TestCase("season standings", "season=Winter", "Winter standings")]
    [TestCase("season schedule", "season=Winter", "Winter schedule")]
    [TestCase("season stats", "season=Winter", "Winter: top Goals")]
    [TestCase("season grades", "season=Winter", "Winter player grades")]
    [TestCase("season signups", "season=Winter", "Winter signups: 0")]
    [TestCase("season bracket", "season=Winter", "Winter bracket")]
    [TestCase("season draft", "season=Winter", "Winter draft")]
    [TestCase("season rules", "season=Winter", "Winter rules")]
    [TestCase("admin rules publish", "season=Winter", "!This season has no rules yet: write them first.")]
    [TestCase("admin rules unpublish", "season=Winter", "!This season has no rules yet: write them first.")]
    [TestCase("player profile", "player=Staffer", "Staffer")]
    [TestCase("player stats", "player=Staffer", "Staffer stats")]
    [TestCase("player commendations", "player=Staffer", "Staffer commendations")]
    [TestCase("player history", "player=Staffer", "Staffer deployment history")]
    [TestCase("player vods", "player=Staffer", "Staffer VODs")]
    [TestCase("team info", "team=Grifs", "Grifs")]
    [TestCase("team roster", "team=Grifs", "Grifs roster")]
    [TestCase("team history", "team=Grifs", "Grifs history")]
    [TestCase("team matches", "team=Grifs", "Grifs matches")]
    [TestCase("team vods", "team=Grifs", "Grifs VODs")]
    [TestCase("match info", "match={match}", "Grifs vs Rivals")]
    [TestCase("match game", "match_id=not-a-guid", MatchCommandsHandler.NoSuchGame)]
    [TestCase("matches", "", "The site has no games saved for Staffer.")]
    [TestCase("help", "", "Commands")]
    public async Task ACommand_ReachesItsHandlerMethod_WithItsOptions(string path, string options, string expected)
    {
        await Seed();
        var services = Services();
        var interaction = new SlashCommandInteraction(DiscordInteractionJson.SubCommand(path, CallerDiscordID, OptionsOf(options)), null, SendResponse, Rest());

        var result = await SlashCommands.ExecuteAsync(new ApplicationCommandContext(interaction, null!), services);

        AssertReplied(result, expected);
    }

    private static string VerifyPrompt => new DiscordVerifyPrompt(new GrifballWebApp.Application.UrlService("https://grif.test")).Message;

    [Test]
    public async Task Verify_PointsTheCallerToTheSite_WithoutTakingAGamertag()
    {
        var interaction = new SlashCommandInteraction(DiscordInteractionJson.SubCommand("verify", CallerDiscordID, OptionsOf("")), null, SendResponse, Rest());

        var result = await SlashCommands.ExecuteAsync(new ApplicationCommandContext(interaction, null!), Services());

        AssertReplied(result, VerifyPrompt);
    }

    [Test]
    public async Task TheVerifyGamertagButton_PointsTheCallerToTheSite()
    {
        var interaction = new ButtonInteraction(DiscordInteractionJson.Button("set_gamertag", CallerDiscordID), null, SendResponse, Rest());

        var result = await ButtonModules.ExecuteAsync(new ButtonInteractionContext(interaction, null!), Services());

        AssertReplied(result, VerifyPrompt);
    }

    [TestCase("join_queue", "You are already in the Late League queue!")]
    [TestCase("leave_queue", "You are not in the Late League queue.")]
    [TestCase("tradeaccept:999", "!" + GrifballWebApp.Application.Trades.TradeService.NoSuchTrade)]
    [TestCase("tradedecline:999", "!" + GrifballWebApp.Application.Trades.TradeService.NoSuchTrade)]
    [TestCase("tradewithdraw:999", "!" + GrifballWebApp.Application.Trades.TradeService.NoSuchTrade)]
    [TestCase("tradeapprove:999", "!" + GrifballWebApp.Application.Trades.TradeService.NoSuchTrade)]
    [TestCase("tradereject:999", TradeCommandsHandler.NoTradeWaiting)]
    [TestCase("voteforwinner:999:Home", "Match does not exist or it is no longer active")]
    [TestCase("draftbid:{season}:{caller}", "The bidding on this player is over.")]
    [TestCase("signup:{season}", "You have signed up for the season. Remember you can do more things like set your availability [here](https://grif.test/login?followUp=/season/{season}/signupForm)")]
    public async Task AButton_ReachesItsHandlerMethod_WithItsArguments(string customId, string expected)
    {
        await Seed();
        var services = Services();
        var interaction = new ButtonInteraction(DiscordInteractionJson.Button(Fill(customId), CallerDiscordID), null, SendResponse, Rest());

        var result = await ButtonModules.ExecuteAsync(new ButtonInteractionContext(interaction, null!), services);

        AssertReplied(result, expected);
    }

    /// <summary>A trade offered to the team the caller captains (or offered by it), accepted already when staff are to decide it: each
    /// button, pressed through its module, ends it its own way.</summary>
    [TestCase("tradeaccept", false, false, TradeStatus.Accepted)]
    [TestCase("tradedecline", false, false, TradeStatus.Declined)]
    [TestCase("tradewithdraw", true, false, TradeStatus.Withdrawn)]
    [TestCase("tradeapprove", null, true, TradeStatus.Approved)]
    public async Task ATradeButton_DoesWhatItSays(string button, bool? callersOffer, bool accepted, TradeStatus expected)
    {
        var id = await SeedTrade(callersOffer, accepted);
        var interaction = new ButtonInteraction(DiscordInteractionJson.Button($"{button}:{id}", CallerDiscordID), null, SendResponse, Rest());

        var result = await ButtonModules.ExecuteAsync(new ButtonInteractionContext(interaction, null!), Services());

        await AssertTradeEnded(result, id, expected);
    }

    /// <summary>The captain's commands by a trade's number, on a trade that is there.</summary>
    [TestCase("trade answer", "accept=true", false, TradeStatus.Accepted)]
    [TestCase("trade answer", "accept=false", false, TradeStatus.Declined)]
    [TestCase("trade withdraw", "", true, TradeStatus.Withdrawn)]
    public async Task ATradeCommand_DoesWhatItSays(string path, string options, bool callersOffer, TradeStatus expected)
    {
        var id = await SeedTrade(callersOffer, accepted: false);
        var given = options.Length > 0 ? $"trade={id}|{options}" : $"trade={id}";
        var interaction = new SlashCommandInteraction(DiscordInteractionJson.SubCommand(path, CallerDiscordID, OptionsOf(given)), null, SendResponse, Rest());

        var result = await SlashCommands.ExecuteAsync(new ApplicationCommandContext(interaction, null!), Services());

        await AssertTradeEnded(result, id, expected);
    }

    private async Task AssertTradeEnded(IExecutionResult result, int tradeID, TradeStatus expected)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.Not.InstanceOf<IFailResult>(), (result as IFailResult)?.Message);
            Assert.That(await Db.Trades.AsNoTracking().Where(t => t.TradeID == tradeID).Select(t => t.Status).SingleAsync(), Is.EqualTo(expected));
        }
    }

    /// <summary>A trade the caller's team was offered, or offered (<paramref name="callersOffer"/>), or between two others' (null); its ID.</summary>
    private async Task<int> SeedTrade(bool? callersOffer, bool accepted)
    {
        await Seed();
        // The season has started, so its trades are open
        var season = await Db.Seasons.SingleAsync();
        season.ScheduleSeeded(Now.AddDays(-30), Now.AddDays(-20), Now.AddDays(-10), Now.AddDays(-5), Now.AddDays(60));
        await Db.SaveChangesAsync();
        var caller = int.Parse(_seeded["{caller}"], System.Globalization.CultureInfo.InvariantCulture);
        async Task<LeagueTeam> TeamOf(string name, int captain, ulong player)
        {
            var team = LeagueTeam.Drafted(season.SeasonID, name, captain, 1);
            team.Draft((await AddUser(player, $"Player{player}")).Id);
            Db.Teams.Add(team);
            await Db.SaveChangesAsync();
            team.SetCaptain(captain);
            await Db.SaveChangesAsync();
            return team;
        }
        var someone = (await AddUser(8001, "Someone")).Id;
        var theirs = await TeamOf("Theirs", someone, 8002);
        var other = await TeamOf("Other", callersOffer is null ? (await AddUser(8003, "Else")).Id : caller, 8004);
        var (from, to) = callersOffer is true ? (other, theirs) : (theirs, other);
        var when = new TradeSeason(season, RostersOpen: true, ReachedPlayoffs: false, Now);
        var trade = Trade.Offer(when, from, from.Picks.Single().UserID, to, to.Picks.Single().UserID, from.Captain.UserID).Trade!;
        if (accepted)
            trade.Answer(true, to.Captain.UserID, when);
        Db.Trades.Add(trade);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        return trade.TradeID;
    }

    [TestCase("votetokick:999", "This match does not exist")]
    [TestCase("draftbid:{season}:0", "The bidding on this player is over.")]
    [TestCase("draftpick:{season}:{caller}:0", "Hey <@909090>, This player has not signed up")]
    public async Task AStringMenu_ReachesItsHandlerMethod_WithItsArguments(string customId, string expected)
    {
        await Seed();
        var services = Services();
        var interaction = new StringMenuInteraction(DiscordInteractionJson.StringMenu(Fill(customId), CallerDiscordID, NotSignedUp), null, SendResponse, Rest());

        var result = await StringMenuModules.ExecuteAsync(new StringMenuInteractionContext(interaction, null!), services);

        AssertReplied(result, expected);
    }

    [Test]
    public async Task TheBidForm_ReachesItsHandlerMethod_WithWhatWasTyped()
    {
        await Seed();
        var services = Services();
        var interaction = new ModalInteraction(DiscordInteractionJson.Modal(Fill("draftbid:{season}:{caller}"), BidDraftCommandsHandler.AmountInput, "120", CallerDiscordID), null, SendResponse, Rest());

        var result = await ModalModules.ExecuteAsync(new ModalInteractionContext(interaction, null!), services);

        AssertReplied(result, "!This season isn't drafted by bids");
    }

    [TestCase("Profile")]
    [TestCase("Pull games")]
    public async Task AUserCommand_ReachesItsHandlerMethod_WithTheClickedUser(string name)
    {
        await Seed();
        var services = Services();
        var interaction = new UserCommandInteraction(DiscordInteractionJson.UserCommand(name, 7, CallerDiscordID), null, SendResponse, Rest());

        var result = await UserCommandModules.ExecuteAsync(new UserCommandContext(interaction, null!), services);

        AssertReplied(result, PlayerCommandsHandler.NoLinkedAccount);
    }

    [Test]
    public async Task TheSetGamertagUserCommand_OpensItsModal_ForTheClickedUser()
    {
        await Seed();
        var services = Services();
        var interaction = new UserCommandInteraction(DiscordInteractionJson.UserCommand("Set gamertag", 7, CallerDiscordID), null, SendResponse, Rest());

        var result = await UserCommandModules.ExecuteAsync(new UserCommandContext(interaction, null!), services);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.Not.InstanceOf<IFailResult>(), (result as IFailResult)?.Message);
            Assert.That(_callbacks.Single().Type, Is.EqualTo(InteractionCallbackType.Modal));
        }
    }

    [Test]
    public async Task TheSetGamertagForModal_SetsTheClickedUsersGamertag()
    {
        await Seed();
        var services = Services();
        var interaction = new ModalInteraction(DiscordInteractionJson.Modal($"set_gamertag_for:{CallerDiscordID}:clicked", "gamertag", "NewTag", CallerDiscordID), null, SendResponse, Rest());

        var result = await ModalModules.ExecuteAsync(new ModalInteractionContext(interaction, null!), services);

        AssertReplied(result, "Set: <@909090> has the gamertag NewTag.");
        await _discordSetter.Received(1).SetGamertagForDiscordUser(CallerDiscordID, "clicked", "NewTag", Arg.Any<CancellationToken>());
    }
}
