using DiscordInterfaces;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Brackets;
using GrifballWebApp.Application.Championships;
using GrifballWebApp.Application.Commissioner;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.MatchPlanner;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Reschedule;
using GrifballWebApp.Application.Scheduler;
using GrifballWebApp.Application.SeasonMatchPage;
using GrifballWebApp.Application.StatFlags;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Infrastructure.Jobs;
using GrifballWebApp.Infrastructure.Scheduler;
using GrifballWebApp.Infrastructure.SeasonMatchPage;
using GrifballWebApp.Server.Commands;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Quartz;
using Quartz.Extensibility;
using HaloMatch = GrifballWebApp.Domain.Halo.Match;
using User = GrifballWebApp.Domain.Players.User;

namespace GrifballWebApp.Server.Test;

/// <summary>
/// AdminCommandsHandler's actions done, past the staff gate AdminCommandsHandlerUnitTests covers: on a temp-file SQLite
/// GrifballContext with the real services, Quartz in memory for the runs it queues (<see cref="InMemoryQuartz"/>), and a
/// substituted scheduler for the Jobs page's actions (as JobsService's own unit tests do).
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class AdminCommandsHandlerActionsUnitTests : SqliteGrifballContextFixture
{
    private static readonly JobKey Cleanup = new("cleanup", "Maintenance");

    private readonly ISchedulerFactory _schedulers = Substitute.For<ISchedulerFactory>();
    private readonly IScheduler _scheduler = Substitute.For<IScheduler>();
    private InMemoryQuartz? _quartz;

    [TearDown]
    public async Task TearDownQuartz()
    {
        if (_quartz is not null)
            await _quartz.DisposeAsync();
    }

    /// <summary>The handler; with <paramref name="queues"/>, its on-demand runs on an in-memory Quartz (only the tests that queue
    /// or read a run need one).</summary>
    private async Task<AdminCommandsHandler> Handler(bool queues = false)
    {
        if (queues)
            _quartz = await InMemoryQuartz.Create();
        _schedulers.GetScheduler(Arg.Any<CancellationToken>()).Returns(_scheduler);
        _scheduler.SchedulerName.Returns("admin-test");
        _scheduler.QueryJobs(Arg.Any<JobQuery>(), Arg.Any<CancellationToken>()).Returns(new PagedResult<JobHeader>([new JobHeader(Cleanup, "Cleans up", "Cleanup", true, false, false, false)], false));
        _scheduler.QueryFireInstances(Arg.Any<FireInstanceQuery>(), Arg.Any<CancellationToken>()).Returns(new PagedResult<FireInstance>([], false));
        _scheduler.GetTrigger(Arg.Any<TriggerKey>(), Arg.Any<CancellationToken>()).Returns((ITrigger?)null);
        _scheduler.QueryClusterNodes(Arg.Any<CancellationToken>()).Returns(new List<ClusterNode>());
        var history = Substitute.For<IExecutionHistoryStore>();
        history.QueryJobRunStatuses(Arg.Any<JobRunStatusQuery>(), Arg.Any<CancellationToken>()).Returns(new PagedResult<JobRunStatus>([], false));
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));
        return new AdminCommandsHandler(
            new DiscordCaller(Db), new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db)),
            new RescheduleService(Db, Substitute.For<IOutbox>()),
            new CommissionerDashboardService(new RescheduleService(Db, Substitute.For<IOutbox>()), new EventOrganizerService(Db), new StaffStatFlagService(Db), new GrifballWebApp.Application.Commissioner.SeasonDashboardService(Db), new GrifballWebApp.Application.Audit.StaffActionService(Db), new GrifballWebApp.Application.Trades.TradeService(Db, Substitute.For<GrifballWebApp.Application.Database.IDatabaseLocks>())),
            new SeasonMatchService(Db, Substitute.For<IDataPullService>(), Substitute.For<IBracketService>(), new ChampionshipService(Db)),
            new MatchPlannerService(Db),
            Substitute.For<IBracketService>(),
            null!,
            new ScheduleRecommendations(Db, time),
            _quartz is null ? null! : new ScheduleRecommendationRuns(_quartz.OnDemand),
            new JobsService(_schedulers, history, new RecurringJobs(), time),
            new GamertagClaimService(Db, Substitute.For<IUserMergeService>(), null, time),
            Substitute.For<IDataPullService>(),
            Urls(),
            new GrifballWebApp.Application.Signups.SignupsService(Db, time, null, Substitute.For<GrifballWebApp.Application.Outbox.IOutbox>()));
    }

    private async Task<(CommandContextRecorder Discord, User Caller)> Caller(params string[] roles)
    {
        var user = await AddUser(discordUserId: 42, gamertag: "Staffer", roles: roles);
        return (new CommandContextRecorder(discordUserId: 42), user);
    }

    private async Task<SeasonMatch> AMatch(DateTime? scheduledTime = null)
    {
        var season = await AddSeason("Winter");
        var home = await AddTeam(season, "Home");
        var away = await AddTeam(season, "Away");
        var match = SeasonMatch.Seed(season.SeasonID, home.TeamID, away.TeamID, bestOf: 3, scheduledTime: scheduledTime);
        Db.SeasonMatches.Add(match);
        await Db.SaveChangesAsync();
        return match;
    }

    /// <summary>A match between teams captained by HomeCaptain and AwayCaptain, as the draft makes them.</summary>
    private async Task<SeasonMatch> ACaptainedMatch(DateTime? scheduledTime = null)
    {
        var season = await AddSeason("Winter");
        var homeCaptain = await AddUser(discordUserId: 51, gamertag: "HomeCaptain");
        var awayCaptain = await AddUser(discordUserId: 52, gamertag: "AwayCaptain");
        var home = Team.Drafted(season.SeasonID, "Home", homeCaptain.Id, 1);
        var away = Team.Drafted(season.SeasonID, "Away", awayCaptain.Id, 2);
        Db.Teams.AddRange(home, away);
        await Db.SaveChangesAsync();
        home.SetCaptain(homeCaptain.Id);
        away.SetCaptain(awayCaptain.Id);
        var match = SeasonMatch.Seed(season.SeasonID, home.TeamID, away.TeamID, bestOf: 3, scheduledTime: scheduledTime);
        Db.SeasonMatches.Add(match);
        await Db.SaveChangesAsync();
        return match;
    }

    private async Task<SeasonMatch> ReadBack(int seasonMatchID)
    {
        Db.ChangeTracker.Clear();
        return await Db.SeasonMatches.AsNoTracking().SingleAsync(x => x.SeasonMatchID == seasonMatchID);
    }

    [Test]
    public async Task Overdue_ListsAMatchPastItsTime_ByItsCaptains_WithItsLink()
    {
        var match = await ACaptainedMatch(new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var (discord, _) = await Caller(DiscordCaller.Roles.Commissioner);

        await (await Handler()).Overdue(discord.Context);

        Assert.That(discord.Embed().Description, Does.StartWith($"[HomeCaptain vs AwayCaptain](https://grif.test/seasonmatch/{match.SeasonMatchID}) · ").And.EndWith(" hours overdue"));
    }

    [Test]
    public async Task Overdue_AMatchOfTeamsWithoutCaptains_IsListedAsUnknownVsUnknown()
    {
        var match = await AMatch(new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var (discord, _) = await Caller(DiscordCaller.Roles.Commissioner);

        await (await Handler()).Overdue(discord.Context);

        Assert.That(discord.Embed().Description, Does.StartWith($"[UNKNOWN vs UNKNOWN](https://grif.test/seasonmatch/{match.SeasonMatchID}) · ").And.EndWith(" hours overdue"));
    }

    [Test]
    public async Task Dashboard_ShowsTheSeason_WhatWaits_AndWhatItStillNeeds()
    {
        var match = await AMatch(new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var (discord, caller) = await Caller(DiscordCaller.Roles.Commissioner);
        Db.MatchReschedules.Add(MatchReschedule.Request(match.SeasonMatchID, match.ScheduledTime, null, "Away all week", caller.Id, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
        await Db.SaveChangesAsync();

        await (await Handler()).Dashboard(discord.Context);

        var season = match.SeasonID;
        var fields = discord.Embed().Fields!.ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(discord.Embed().Description, Is.EqualTo("**Winter** · Ended\n0 signups · 2 teams · 0 of 1 matches played"));
            Assert.That(fields[0].Value, Does.StartWith($"**Urgent** · [1 match over 3 days overdue](https://grif.test/commissioner-dashboard?seasonID={season}&list=overdue)"));
            Assert.That(fields[0].Value, Does.Contain("[1 reschedule to decide]"));
            Assert.That(fields[1].Value, Does.StartWith($"[Every match has a result](https://grif.test/season/{season}?tab=schedule) · 1 without a result"));
        }
    }

    [Test]
    public async Task Dashboard_ListsAnOptionalItem_ApartFromWhatIsStillToDo()
    {
        var now = DateTime.UtcNow;
        var season = Season.Seed(seasonName: "Open").WithDates(signupsOpen: now.AddDays(-5), signupsClose: now.AddDays(5), draftStart: now.AddDays(8),
            seasonStart: now.AddDays(12), seasonEnd: now.AddDays(60));
        Db.Seasons.Add(season);
        await Db.SaveChangesAsync();
        var (discord, _) = await Caller(DiscordCaller.Roles.Commissioner);

        await (await Handler()).Dashboard(discord.Context, "id:" + season.SeasonID);

        var fields = discord.Embed().Fields!.ToList();
        var todo = fields.Single(f => f.Name == "Still to do").Value;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(todo, Does.Not.Contain("Rules published"));
            Assert.That(fields.Single(f => f.Name == "Optional").Value, Does.Contain($"[Rules published](https://grif.test/seasonRulesEdit/{season.SeasonID})"));
        }
    }

    [Test]
    public async Task Dashboard_SaysSo_WhenThereIsNoSuchSeason()
    {
        var (discord, _) = await Caller(DiscordCaller.Roles.Commissioner);

        await (await Handler()).Dashboard(discord.Context, "id:999");

        Assert.That(discord.Content(), Is.EqualTo(CommandLookups.NoSuchSeason));
    }

    [Test]
    public async Task PendingReschedules_ListsARequest_ByItsCaptains_WithWhoAskedAndWhy()
    {
        var match = await ACaptainedMatch();
        var (discord, caller) = await Caller(DiscordCaller.Roles.Commissioner);
        var request = MatchReschedule.Request(match.SeasonMatchID, null, null, "Away all week", caller.Id, new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc));
        Db.MatchReschedules.Add(request);
        await Db.SaveChangesAsync();

        await (await Handler()).PendingReschedules(discord.Context);

        Assert.That(discord.Embed().Description, Is.EqualTo(
            $"**#{request.MatchRescheduleID}** [HomeCaptain vs AwayCaptain](https://grif.test/seasonmatch/{match.SeasonMatchID}) · no time given · by Staffer: Away all week"));
    }

    [TestCase(true, "Approved.", RescheduleStatus.Approved)]
    [TestCase(false, "Rejected.", RescheduleStatus.Rejected)]
    public async Task DecideReschedule_DecidesTheRequest_AsTheCaller(bool approve, string reply, RescheduleStatus status)
    {
        var match = await AMatch();
        var (discord, caller) = await Caller(DiscordCaller.Roles.Commissioner);
        var request = MatchReschedule.Request(match.SeasonMatchID, null, null, "Away all week", caller.Id, new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc));
        Db.MatchReschedules.Add(request);
        await Db.SaveChangesAsync();

        await (await Handler()).DecideReschedule(discord.Context, request.MatchRescheduleID, approve, "Fine by me");

        Db.ChangeTracker.Clear();
        var decided = await Db.MatchReschedules.SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(discord.Content(), Is.EqualTo(reply));
            Assert.That((decided.Status, decided.ApprovedByUserID), Is.EqualTo((status, (int?)caller.Id)));
        }
    }

    [Test]
    public async Task DecideReschedule_AnUnknownRequest_RepliesWhy()
    {
        var (discord, _) = await Caller(DiscordCaller.Roles.Commissioner);

        await (await Handler()).DecideReschedule(discord.Context, 999, true, null);

        Assert.That(discord.Content(), Is.EqualTo("Reschedule request not found"));
    }

    [TestCase(ForfeitSide.Home, SeasonMatchResult.Forfeit, SeasonMatchResult.Won)]
    [TestCase(ForfeitSide.Away, SeasonMatchResult.Won, SeasonMatchResult.Forfeit)]
    [TestCase(ForfeitSide.Both, SeasonMatchResult.Forfeit, SeasonMatchResult.Forfeit)]
    public async Task Forfeit_DecidesTheMatch_ForTheSideNamed(ForfeitSide side, SeasonMatchResult home, SeasonMatchResult away)
    {
        var match = await AMatch();
        var (discord, _) = await Caller(DiscordCaller.Roles.Commissioner);

        await (await Handler()).Forfeit(discord.Context, match.SeasonMatchID.ToString(), side);

        var decided = await ReadBack(match.SeasonMatchID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(discord.Content(), Is.EqualTo($"Forfeited ({side.ToString().ToLowerInvariant()})."));
            Assert.That((decided.HomeTeamResult, decided.AwayTeamResult), Is.EqualTo(((SeasonMatchResult?)home, (SeasonMatchResult?)away)));
        }
    }

    [Test]
    public async Task UndoResult_ReopensAForfeitedMatch()
    {
        var match = await AMatch();
        var (discord, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var handler = await Handler();
        await handler.Forfeit(new CommandContextRecorder(discordUserId: 42).Context, match.SeasonMatchID.ToString(), ForfeitSide.Home);

        await handler.UndoResult(discord.Context, match.SeasonMatchID.ToString());

        var reopened = await ReadBack(match.SeasonMatchID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(discord.Content(), Is.EqualTo("The result is undone."));
            Assert.That((reopened.HomeTeamResult, reopened.AwayTeamResult), Is.EqualTo(((SeasonMatchResult?)null, (SeasonMatchResult?)null)));
        }
    }

    [TestCase("not-a-guid")]
    [TestCase("00000000-0000-0000-0000-000000000000")]
    public async Task ReportGame_AGameIDThatIsNoGame_RepliesNoSuchGame(string gameID)
    {
        var match = await AMatch();
        var (discord, _) = await Caller(DiscordCaller.Roles.Commissioner);

        await (await Handler()).ReportGame(discord.Context, match.SeasonMatchID.ToString(), gameID, null);

        Assert.That(discord.Content(), Is.EqualTo(MatchCommandsHandler.NoSuchGame));
    }

    [Test]
    public async Task ReportGame_AGameNobodyWon_IsRefusedByTheService_ForThePipelineToReply()
    {
        var match = await AMatch();
        var (discord, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var gameID = Guid.Parse("4b1e7c5e-0d7e-4a8e-9a4f-2f6d8e1c3b77");
        var game = HaloMatch.Seed(gameID);
        game.AddTeam(0, 3, GrifballWebApp.Domain.Halo.Outcomes.Tie);
        Db.Matches.Add(game);
        await Db.SaveChangesAsync();
        var handler = await Handler();

        var refusal = await Assert.ThrowsAsync<SeasonMatchActionNotAllowedException>(() => handler.ReportGame(discord.Context, match.SeasonMatchID.ToString(), gameID.ToString(), null));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal!.Message, Is.EqualTo("There must be a winner for the match you are reporting"));
            Assert.That(discord.Edits, Is.Empty, "Nothing replied: the pipeline replies with the refusal");
        }
    }

    [Test]
    public async Task SetTime_SchedulesTheMatch()
    {
        var match = await AMatch();
        var (discord, _) = await Caller(DiscordCaller.Roles.Commissioner);

        await (await Handler()).SetTime(discord.Context, match.SeasonMatchID.ToString(), "2026-11-20 20:00");

        var scheduled = await ReadBack(match.SeasonMatchID);
        var when = new DateTime(2026, 11, 20, 20, 0, 0, DateTimeKind.Utc);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(discord.Content(), Is.EqualTo($"The match is set for <t:{new DateTimeOffset(when).ToUnixTimeSeconds()}>."));
            Assert.That(scheduled.ScheduledTime, Is.EqualTo(when));
        }
    }

    [Test]
    public async Task ScheduleRun_QueuesTheRecommendation_AndScheduleShowSaysSo()
    {
        var season = await AddSeason("Winter");
        var (discord, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var shown = new CommandContextRecorder(discordUserId: 42);
        var handler = await Handler(queues: true);

        await handler.ScheduleRun(discord.Context, "Winter");
        await handler.ScheduleShow(shown.Context, "Winter");

        var trigger = OnDemandJobs.TriggerKeyOf<ScheduleRecommendationJob>(ScheduleRecommendationJob.RunName(season.SeasonID));
        var embed = shown.Embed();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(discord.Content(), Is.EqualTo("The recommendation is queued. See it with /admin schedule show."));
            Assert.That(await _quartz!.Scheduler.GetTriggerState(trigger), Is.EqualTo(TriggerState.Normal));
            Assert.That((embed.Title, embed.Url), Is.EqualTo(("Schedule (queued)", $"https://grif.test/season/{season.SeasonID}")));
            Assert.That(embed.Description, Is.EqualTo("No recommendation yet: /admin schedule run works one out.\n\nNo matches."));
        }
    }

    [Test]
    public async Task Jobs_ListsEveryJob_WithItsState()
    {
        var (discord, _) = await Caller(DiscordCaller.Roles.Sysadmin);

        await (await Handler()).Jobs(discord.Context);

        Assert.That(discord.Embed().Description, Is.EqualTo("`Maintenance/cleanup` · Off"));
    }

    [Test]
    public async Task Job_RunsItNow_AsTheCaller()
    {
        var (discord, caller) = await Caller(DiscordCaller.Roles.Sysadmin);
        var handler = await Handler();
        _scheduler.Exists(Cleanup, Arg.Any<CancellationToken>()).Returns(true);

        await handler.Job(discord.Context, " Maintenance/cleanup ", pause: null);

        Assert.That(discord.Content(), Is.EqualTo(AdminCommandsHandler.Done));
        await _scheduler.Received(1).TriggerJob(Cleanup, Arg.Is<JobDataMap>(x => (string?)x[JobUser.DataKey] == caller.Id.ToString()), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Job_Pauses_ByTheCaller()
    {
        var (discord, _) = await Caller(DiscordCaller.Roles.Sysadmin);
        var handler = await Handler();
        _scheduler.Exists(Cleanup, Arg.Any<CancellationToken>()).Returns(true);

        await handler.Job(discord.Context, "Maintenance/cleanup", pause: true);

        Assert.That(discord.Content(), Is.EqualTo(AdminCommandsHandler.Done));
        await _scheduler.Received(1).PauseJobWith(Cleanup, Arg.Is<PauseDetails>(x => x.RequestedBy == "Staffer" && x.Reason == JobsService.PausedReason), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Job_ThatDoesNotExist_RepliesSo()
    {
        var (discord, _) = await Caller(DiscordCaller.Roles.Sysadmin);
        var handler = await Handler();
        _scheduler.Exists(Cleanup, Arg.Any<CancellationToken>()).Returns(false);

        await handler.Job(discord.Context, "Maintenance/cleanup", pause: false);

        Assert.That(discord.Content(), Is.EqualTo("There is no such job."));
    }

    [Test]
    public async Task DecideClaim_Rejects_WithTheReason()
    {
        var claimant = await AddUser(discordUserId: 2, gamertag: "Claimant");
        var claim = GamertagClaim.ClaimedByUser(claimantUserID: claimant.Id, gamertag: "Grifter1", normalizedGamertag: "GRIFTER1");
        Db.Set<GamertagClaim>().Add(claim);
        await Db.SaveChangesAsync();
        var (discord, _) = await Caller(DiscordCaller.Roles.Sysadmin);

        await (await Handler()).DecideClaim(discord.Context, claim.GamertagClaimID, approve: false, "Not yours");

        Db.ChangeTracker.Clear();
        var decided = await Db.Set<GamertagClaim>().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(discord.Content(), Is.EqualTo("Rejected."));
            Assert.That((decided.Status, decided.RejectionReason), Is.EqualTo((GamertagClaimStatus.Rejected, (string?)"Not yours")));
        }
    }

    [Test]
    public async Task DecideClaim_ApprovingARejectedClaim_IsRefusedByTheService()
    {
        var claimant = await AddUser(discordUserId: 2, gamertag: "Claimant");
        var claim = GamertagClaim.ClaimedByUser(claimantUserID: claimant.Id, gamertag: "Grifter1", normalizedGamertag: "GRIFTER1");
        Db.Set<GamertagClaim>().Add(claim);
        await Db.SaveChangesAsync();
        var (discord, _) = await Caller(DiscordCaller.Roles.Sysadmin);
        var handler = await Handler();
        await handler.DecideClaim(new CommandContextRecorder(discordUserId: 42).Context, claim.GamertagClaimID, approve: false, "Not theirs");

        var refusal = await Assert.ThrowsAsync<GamertagClaimException>(() => handler.DecideClaim(discord.Context, claim.GamertagClaimID, approve: true, null));

        Assert.That(refusal!.Message, Is.EqualTo($"Claim {claim.GamertagClaimID} was already rejected"));
    }

    [Test]
    public async Task ScheduleShow_ListsTheLatestRecommendation_SoonestFirst_AndWhetherItIsApplied()
    {
        var match = await AMatch();
        var second = SeasonMatch.Seed(match.SeasonID, match.AwayTeamID, match.HomeTeamID);
        Db.SeasonMatches.Add(second);
        await Db.SaveChangesAsync();
        var sooner = new DateTime(2026, 11, 20, 20, 0, 0, DateTimeKind.Utc);
        var later = sooner.AddDays(7);
        var recommendation = ScheduleRecommendation.Propose(match.SeasonID, "commish", 0.9, 10,
            [new ProposedMatchTime(second.SeasonMatchID, later, false, true, true), new ProposedMatchTime(match.SeasonMatchID, sooner, false, true, true)]);
        Db.ScheduleRecommendations.Add(recommendation);
        await Db.SaveChangesAsync();
        var (discord, _) = await Caller(DiscordCaller.Roles.Commissioner);

        await (await Handler(queues: true)).ScheduleShow(discord.Context, "Winter");

        Assert.That(discord.Embed().Description, Is.EqualTo(
            $"Recommendation #{recommendation.ScheduleRecommendationID}, not applied\n\n" +
            $"<t:{new DateTimeOffset(sooner).ToUnixTimeSeconds()}> · Home vs Away\n<t:{new DateTimeOffset(later).ToUnixTimeSeconds()}> · Away vs Home"));
    }

    /// <summary>What modal <paramref name="modal"/>'s text input <paramref name="input"/> starts with.</summary>
    private static string? Typed(NetCord.Rest.ModalProperties modal, string input)
        => modal.Components.OfType<NetCord.Rest.LabelProperties>().Select(l => l.Component).OfType<NetCord.Rest.TextInputProperties>().Single(t => t.CustomId == input).Value;

    [Test]
    public async Task TheMatchModals_OpenForTheMatch_WithItsTimeAndTheReplacedGameFilledIn()
    {
        var (time, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var report = new CommandContextRecorder(discordUserId: 42);
        var season = await AddSeason("Winter");
        var match = SeasonMatch.Seed(season.SeasonID, (await AddTeam(season, "Home")).TeamID, (await AddTeam(season, "Away")).TeamID,
            scheduledTime: new DateTime(2030, 1, 2, 20, 0, 0, DateTimeKind.Utc));
        Db.SeasonMatches.Add(match);
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SetTime(time.Context, match.SeasonMatchID.ToString(), null);
        await handler.ReportGame(report.Context, match.SeasonMatchID.ToString(), null, 2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(time.Modal().CustomId, Is.EqualTo(GrifballWebApp.Infrastructure.Discord.DiscordModalsContants.MatchTimeWithParams(match.SeasonMatchID)));
            Assert.That(Typed(time.Modal(), AdminCommandsHandler.TimeInput), Is.EqualTo("2030-01-02 20:00"), "the time it has now, to change");
            Assert.That(report.Modal().CustomId, Is.EqualTo(GrifballWebApp.Infrastructure.Discord.DiscordModalsContants.MatchReportWithParams(match.SeasonMatchID)));
            Assert.That(Typed(report.Modal(), AdminCommandsHandler.ReplacesInput), Is.EqualTo("2"), "as typed with the command");
            Assert.That(Typed(report.Modal(), AdminCommandsHandler.GameIdInput), Is.Null);
        }
    }

    [Test]
    public async Task TheMatchModals_ForAMatchWithNoTime_AndNoGameReplaced_StartEmpty()
    {
        var (time, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var report = new CommandContextRecorder(discordUserId: 42);
        var season = await AddSeason("Spring");
        var match = await AddSeasonMatch(season, await AddTeam(season, "Home"), await AddTeam(season, "Away"));
        var handler = await Handler();

        await handler.SetTime(time.Context, match.SeasonMatchID.ToString(), null);
        await handler.ReportGame(report.Context, match.SeasonMatchID.ToString(), null, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Typed(time.Modal(), AdminCommandsHandler.TimeInput), Is.Null, "not scheduled yet");
            Assert.That(Typed(report.Modal(), AdminCommandsHandler.ReplacesInput), Is.Null);
        }
    }

    [Test]
    public async Task TheModals_AreRefusedToOthers_AndToAnUnknownMatch_BeforeOneOpens()
    {
        var (player, _) = await Caller(DiscordCaller.Roles.Player);
        var rejecting = new CommandContextRecorder(discordUserId: 42);
        await AddUser(43, "Commish", DiscordCaller.Roles.Commissioner);
        var unknown = new CommandContextRecorder(discordUserId: 43);
        var handler = await Handler();

        await handler.SetTime(player.Context, "1", null);
        await handler.DecideClaim(rejecting.Context, 5, approve: false, null);
        await handler.ReportGame(unknown.Context, "424242", null, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(player.Message().Content, Is.EqualTo(DiscordCaller.MissingRole(DiscordCaller.Roles.Staff)));
            Assert.That(rejecting.Message().Content, Is.EqualTo(DiscordCaller.MissingRole(DiscordCaller.Roles.SysadminOnly)));
            Assert.That(unknown.Message().Content, Is.EqualTo(CommandLookups.NoSuchMatch));
        }
    }

    [Test]
    public async Task RejectingAClaimWithNoReason_OpensItsModal_ForAPendingClaim_AndNotForAnyOther()
    {
        var claimant = await AddUser(discordUserId: 2, gamertag: "Claimant");
        var claim = GamertagClaim.ClaimedByUser(claimantUserID: claimant.Id, gamertag: "Grifter1", normalizedGamertag: "GRIFTER1");
        Db.Set<GamertagClaim>().Add(claim);
        await Db.SaveChangesAsync();
        var (sysadmin, _) = await Caller(DiscordCaller.Roles.Sysadmin);
        var none = new CommandContextRecorder(discordUserId: 42);
        var handler = await Handler();

        await handler.DecideClaim(sysadmin.Context, claim.GamertagClaimID, approve: false, null);
        await handler.DecideClaim(none.Context, 424242, approve: false, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sysadmin.Modal().CustomId, Is.EqualTo(GrifballWebApp.Infrastructure.Discord.DiscordModalsContants.ClaimRejectWithParams(claim.GamertagClaimID)));
            Assert.That(none.Message().Content, Is.EqualTo(AdminCommandsHandler.NoClaimPending));
        }
    }

    private static GrifballWebApp.Server.Test.CommandContextRecorder Another(ulong discordUserId) => new(discordUserId);

    [Test]
    public async Task SignupAdd_OpensTheSignupFormForThePlayer_AndRefusesAPlayerAlreadySignedUp()
    {
        var (staff, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var again = Another(42);
        var season = await AddSeason("Winter");
        var late = await AddUser(60, "LatePlayer");
        var signed = await AddUser(61, "SignedPlayer");
        Db.Set<SeasonSignup>().Add(SeasonSignup.Seed(season.SeasonID, signed.Id, teamName: "Mine", willCaptain: true));
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SignupAdd(staff.Context, season.SeasonID.ToString(), "LatePlayer");
        await handler.SignupAdd(again.Context, season.SeasonID.ToString(), "SignedPlayer");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(staff.Modal().CustomId, Is.EqualTo(GrifballWebApp.Infrastructure.Discord.DiscordModalsContants.StaffSignupWithParams(
                GrifballWebApp.Infrastructure.Discord.DiscordModalsContants.StaffSignupAdd, season.SeasonID, late.Id)));
            Assert.That(staff.Modal().Title, Is.EqualTo("Add signup: LatePlayer, Winter"));
            Assert.That(Typed(staff.Modal(), GrifballWebApp.Server.Signups.SignupButtonHandler.TeamNameInput), Is.Null);
            Assert.That(again.Message().Content, Does.Contain("already signed up"));
        }
    }

    [Test]
    public async Task SignupEdit_OpensTheFormFilledIn_AndRefusesAPlayerWithNoSignup()
    {
        var (staff, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var none = Another(42);
        var season = await AddSeason("Winter");
        var signed = await AddUser(61, "SignedPlayer");
        await AddUser(62, "NoSignup");
        Db.Set<SeasonSignup>().Add(SeasonSignup.Seed(season.SeasonID, signed.Id, teamName: "Mine", willCaptain: true));
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SignupEdit(staff.Context, season.SeasonID.ToString(), "SignedPlayer");
        await handler.SignupEdit(none.Context, season.SeasonID.ToString(), "NoSignup");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(staff.Modal().CustomId, Is.EqualTo(GrifballWebApp.Infrastructure.Discord.DiscordModalsContants.StaffSignupWithParams(
                GrifballWebApp.Infrastructure.Discord.DiscordModalsContants.StaffSignupEdit, season.SeasonID, signed.Id)));
            Assert.That(Typed(staff.Modal(), GrifballWebApp.Server.Signups.SignupButtonHandler.TeamNameInput), Is.EqualTo("Mine"));
            Assert.That(none.Message().Content, Does.Contain("no signup"));
        }
    }

    [Test]
    public async Task SignupAddAndEdit_AreRefusedToOthers_AndForAnUnknownPlayerOrSeason_BeforeTheFormOpens()
    {
        var (player, _) = await Caller(DiscordCaller.Roles.Player);
        var season = await AddSeason("Winter");
        await AddUser(43, "Commish", DiscordCaller.Roles.Commissioner);
        var noPlayer = Another(43);
        var noSeason = Another(43);
        var handler = await Handler();

        await handler.SignupAdd(player.Context, season.SeasonID.ToString(), "Commish");
        await handler.SignupAdd(noPlayer.Context, season.SeasonID.ToString(), "Nobody");
        await handler.SignupEdit(noSeason.Context, "99999", "Commish");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(player.Message().Content, Is.EqualTo(DiscordCaller.MissingRole(DiscordCaller.Roles.Staff)));
            Assert.That(noPlayer.Message().Content, Is.EqualTo(AdminCommandsHandler.NoSuchPlayer));
            Assert.That(noSeason.Message().Content, Is.EqualTo(CommandLookups.NoSuchSeason));
        }
    }

    [Test]
    public async Task SignupWithdraw_RemovesTheSignup_ButNotOfAPlayerOnATeam()
    {
        var (staff, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var refused = Another(42);
        var season = await AddSeason("Winter");
        var free = await AddUser(60, "FreePlayer");
        var rostered = await AddUser(61, "RosteredPlayer");
        Db.Set<SeasonSignup>().AddRange(SeasonSignup.Seed(season.SeasonID, free.Id), SeasonSignup.Seed(season.SeasonID, rostered.Id));
        var team = Team.Seed("Home", season.SeasonID);
        team.AddPlayer(rostered.Id);
        Db.Teams.Add(team);
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SignupWithdraw(staff.Context, season.SeasonID.ToString(), "FreePlayer", canSignUpAgain: true);
        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => handler.SignupWithdraw(refused.Context, season.SeasonID.ToString(), "RosteredPlayer", canSignUpAgain: true));

        var left = await Db.SeasonSignups.AsNoTracking().Select(s => s.UserID).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(staff.Content(), Does.StartWith("FreePlayer's signup for Winter is withdrawn."));
            Assert.That(ex!.Message, Does.Contain("take them off the roster first"));
            Assert.That(left, Is.EqualTo(new List<int> { rostered.Id }));
        }
    }

    [Test]
    public async Task SignupWithdraw_ByDefaultBarsThePlayerWithTheReason_AndAllowLiftsIt()
    {
        var (staff, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var allowing = Another(42);
        var season = await AddSeason("Winter");
        var player = await AddUser(60, "FreePlayer");
        Db.Set<SeasonSignup>().Add(SeasonSignup.Seed(season.SeasonID, player.Id));
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SignupWithdraw(staff.Context, season.SeasonID.ToString(), "FreePlayer", reason: "No show to two games");
        var barred = await Db.SignupWithdrawals.AsNoTracking().ToListAsync();
        await handler.SignupAllow(allowing.Context, season.SeasonID.ToString(), "FreePlayer");
        var lifted = await Db.SignupWithdrawals.AsNoTracking().ToListAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(staff.Content(), Does.Contain("can't sign up again this season"));
            Assert.That(barred.Select(b => (b.UserID, b.Reason)), Is.EqualTo(new[] { (player.Id, (string?)"No show to two games") }));
            Assert.That(allowing.Content(), Does.StartWith("FreePlayer can sign up for Winter again."));
            Assert.That(lifted, Is.Empty);
        }
    }

    [Test]
    public async Task SignupWithdrawAndAllow_AreRefusedToOthers_AndForAnUnknownPlayer()
    {
        var (player, _) = await Caller(DiscordCaller.Roles.Player);
        var season = await AddSeason("Winter");
        await AddUser(43, "Commish", DiscordCaller.Roles.Commissioner);
        var withdrawNobody = Another(43);
        var allowNobody = Another(43);
        var allowByPlayer = Another(42);
        var handler = await Handler();

        await handler.SignupWithdraw(player.Context, season.SeasonID.ToString(), "Commish");
        await handler.SignupWithdraw(withdrawNobody.Context, season.SeasonID.ToString(), "Nobody");
        await handler.SignupAllow(allowNobody.Context, season.SeasonID.ToString(), "Nobody");
        await handler.SignupAllow(allowByPlayer.Context, season.SeasonID.ToString(), "Commish");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(player.Content(), Is.EqualTo(DiscordCaller.MissingRole(DiscordCaller.Roles.Staff)));
            Assert.That(withdrawNobody.Content(), Is.EqualTo(AdminCommandsHandler.NoSuchPlayer));
            Assert.That(allowNobody.Content(), Is.EqualTo(AdminCommandsHandler.NoSuchPlayer));
            Assert.That(allowByPlayer.Content(), Is.EqualTo(DiscordCaller.MissingRole(DiscordCaller.Roles.Staff)));
        }
    }

    [Test]
    public async Task SignupAdd_FitsALongPlayerAndSeasonNameInTheModalTitle()
    {
        var (staff, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var season = await AddSeason("The Very Long Winter Championship League 2027");
        await AddUser(60, "AnExtremelyLongGamertagIndeed");
        var handler = await Handler();

        await handler.SignupAdd(staff.Context, season.SeasonID.ToString(), "AnExtremelyLongGamertagIndeed");

        var title = staff.Modal().Title;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(title, Has.Length.LessThanOrEqualTo(45));
            Assert.That(title, Does.StartWith("Add signup: An").And.Contain("…").And.EndWith("2027"));
        }
    }

    [Test]
    public async Task SignupAddAndEdit_ForAnArchiveSeason_AreRefusedBeforeTheFormOpens()
    {
        var (add, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var edit = Another(42);
        var archived = Season.Seed(seasonName: "Old League", historicalSourceID: "wb/Stats", historicalSourceUrl: "https://sheets/wb");
        Db.Seasons.Add(archived);
        await AddUser(60, "OldPlayer");
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SignupAdd(add.Context, archived.SeasonID.ToString(), "OldPlayer");
        await handler.SignupEdit(edit.Context, archived.SeasonID.ToString(), "OldPlayer");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(add.Message().Content, Is.EqualTo(GrifballWebApp.Application.Signups.SignupsService.ImportedSeason));
            Assert.That(edit.Message().Content, Is.EqualTo(GrifballWebApp.Application.Signups.SignupsService.ImportedSeason));
        }
    }

    /// <summary>A submit of the staff signup form from Discord user 42 with no answers: nothing ticked, no team name.</summary>
    private static DiscordInterfaces.IDiscordModalInteractionContext EmptySubmit()
    {
        var context = Substitute.For<DiscordInterfaces.IDiscordModalInteractionContext>();
        context.User.Id.Returns(42ul);
        context.Interaction.User.Id.Returns(42ul);
        context.Components.Returns([]);
        return context;
    }

    [Test]
    public async Task SaveSignup_Adds_ThenCorrects_AsTheFormsAnswersSay_AndRefusesOthers()
    {
        await Caller(DiscordCaller.Roles.Commissioner);
        var season = await AddSeason("Winter");
        var player = await AddUser(60, "LatePlayer");
        var handler = await Handler();
        var player42 = Substitute.For<DiscordInterfaces.IDiscordModalInteractionContext>();
        player42.User.Id.Returns(999ul);
        player42.Interaction.User.Id.Returns(999ul);
        player42.Components.Returns([]);

        await handler.SaveSignup(player42, season.SeasonID, player.Id, adding: true);
        var refused = await Db.SeasonSignups.AsNoTracking().AnyAsync();
        await handler.SaveSignup(EmptySubmit(), season.SeasonID, player.Id, adding: true);
        var added = await Db.SeasonSignups.AsNoTracking().SingleAsync();
        Db.ChangeTracker.Clear();
        await handler.SaveSignup(EmptySubmit(), season.SeasonID, player.Id, adding: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused, Is.False, "not for a caller who isn't staff");
            Assert.That((added.UserID, added.WillCaptain, added.TeamName), Is.EqualTo((player.Id, false, (string?)null)));
            Assert.That(await Db.SeasonSignups.AsNoTracking().CountAsync(), Is.EqualTo(1));
        }
    }


    private static readonly System.Text.Json.JsonSerializerOptions NumbersFromStrings = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString };

    /// <summary>
    /// A submit of the staff signup form from Discord user 42, with a team name, the choices ticked and, of the times it showed
    /// (<paramref name="shown"/>), those <paramref name="ticked"/>; the answer the handler edits into the response is read from
    /// <paramref name="rest"/>.
    /// </summary>
    private static DiscordInterfaces.IDiscordModalInteractionContext Submit(out FakeRestRequestHandler rest, int seasonID, int userID, bool adding,
        string teamName, string[] choices, int[] shown, int[] ticked)
    {
        static string Quoted(IEnumerable<string> values) => string.Join(",", values.Select(v => $"\"{v}\""));
        var timeGroup = shown.Length == 0 ? "" : $$$"""
            ,{"type":18,"id":10,"component":{"type":22,"id":20,"custom_id":"times:{{{string.Join(",", shown)}}}","values":[{{{Quoted(ticked.Select(t => t.ToString()))}}}]}}
            """;
        var modal = adding ? GrifballWebApp.Infrastructure.Discord.DiscordModalsContants.StaffSignupAdd : GrifballWebApp.Infrastructure.Discord.DiscordModalsContants.StaffSignupEdit;
        var model = DiscordInteractionJson.ModalWith($"{modal}:{seasonID}:{userID}", $$$"""
            [{"type":18,"id":1,"component":{"type":4,"id":2,"custom_id":"team_name","value":"{{{teamName}}}"}},
             {"type":18,"id":3,"component":{"type":22,"id":4,"custom_id":"choices","values":[{{{Quoted(choices)}}}]}}
             {{{timeGroup}}}]
            """, 42);
        var client = FakeRestRequestHandler.CreateClient(out rest);
        var interaction = new NetCord.ModalInteraction(model, null!, (_, _, _, _, _) => Task.FromResult<NetCord.Rest.InteractionCallbackResponse?>(null), client);
        return new NetCord.Services.ComponentInteractions.ModalInteractionContext(interaction, null!).ToDiscordContext();
    }

    private static string RepliedWith(FakeRestRequestHandler rest)
        => rest.Requests.Last(r => r.Method == HttpMethod.Patch).Json.RootElement.GetProperty("content").GetString()!;

    /// <summary>A season offering three times (Mon, Tue, Wed 20:00) and a Friday time it no longer does, as <see cref="SeasonSignup"/> options.</summary>
    private async Task<(Season Season, int[] Offered, int NoLongerOffered)> ASeasonWithTimes(string name)
    {
        var season = await AddSeason(name);
        var options = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Friday }
            .Select(day => AvailabilityOption.Seed(dayOfWeek: day, time: new TimeOnly(20, 0))).ToList();
        Db.Availability.AddRange(options);
        await Db.SaveChangesAsync();
        Db.Set<SeasonAvailability>().AddRange(options.Take(3).Select(o => SeasonAvailability.Seed(season.SeasonID, o.AvailabilityOptionID)));
        await Db.SaveChangesAsync();
        return (season, options.Take(3).Select(o => o.AvailabilityOptionID).ToArray(), options[3].AvailabilityOptionID);
    }

    [Test]
    public async Task SaveSignup_StoresWhatTheFormAnswers_ThenCorrectsIt_AndTheRepliesNameTheSeasonAndPlayer()
    {
        await Caller(DiscordCaller.Roles.Commissioner);
        var (season, offered, _) = await ASeasonWithTimes("Winter");
        var player = await AddUser(60, "LatePlayer");
        var handler = await Handler();

        await handler.SaveSignup(Submit(out var addReply, season.SeasonID, player.Id, adding: true, "Late Ones", ["captain", "draft_help"], offered, [offered[0], offered[2]]), season.SeasonID, player.Id, adding: true);
        Db.ChangeTracker.Clear();
        var added = await Db.SeasonSignups.AsNoTracking().Include(s => s.SignupAvailability).SingleAsync();
        await handler.SaveSignup(Submit(out var editReply, season.SeasonID, player.Id, adding: false, "Later Ones", [], offered, [offered[1]]), season.SeasonID, player.Id, adding: false);
        Db.ChangeTracker.Clear();
        var edited = await Db.SeasonSignups.AsNoTracking().Include(s => s.SignupAvailability).SingleAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((added.TeamName, added.WillCaptain, added.RequiresAssistanceDrafting), Is.EqualTo(((string?)"Late Ones", true, true)));
            Assert.That(added.SignupAvailability.Select(a => a.AvailabilityOptionID).Order(), Is.EqualTo(new[] { offered[0], offered[2] }.Order()));
            Assert.That((edited.TeamName, edited.WillCaptain, edited.RequiresAssistanceDrafting), Is.EqualTo(((string?)"Later Ones", false, false)));
            Assert.That(edited.SignupAvailability.Select(a => a.AvailabilityOptionID), Is.EqualTo(new[] { offered[1] }));
            Assert.That(RepliedWith(addReply), Does.StartWith("LatePlayer's signup for Winter is added."));
            Assert.That(RepliedWith(editReply), Does.StartWith("LatePlayer's signup for Winter is saved."));
        }
    }

    [Test]
    public async Task SaveSignup_AddingABlockedPlayerBack_SaysTheBlockIsLifted_AndWhyTheyWereBlocked_AsPlainText()
    {
        await Caller(DiscordCaller.Roles.Commissioner);
        var (season, offered, _) = await ASeasonWithTimes("Winter");
        var player = await AddUser(60, "LatePlayer");
        Db.SignupWithdrawals.Add(GrifballWebApp.Domain.League.SignupWithdrawal.Record(season, player.Id, DateTime.UtcNow, "No show @everyone")!);
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SaveSignup(Submit(out var reply, season.SeasonID, player.Id, adding: true, "Late Ones", [], offered, [offered[0]]), season.SeasonID, player.Id, adding: true);

        var said = RepliedWith(reply);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(said, Does.Contain("couldn't sign up again this season").And.Contain("lifted").And.Contain("No show"));
            Assert.That(said.Contains("@everyone", StringComparison.Ordinal), Is.False, "no ping from staff's own words");
            Assert.That(await Db.SignupWithdrawals.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task SaveSignup_ForASeasonWithMoreTimesThanTheFormShows_SaysSo_AndWhereToSetThem()
    {
        await Caller(DiscordCaller.Roles.Commissioner);
        var season = await AddSeason("Winter");
        var options = Enumerable.Range(0, 31).Select(i => AvailabilityOption.Seed(dayOfWeek: (DayOfWeek)(i % 7), time: new TimeOnly(i % 24, i / 24))).ToList();
        Db.Availability.AddRange(options);
        await Db.SaveChangesAsync();
        Db.Set<SeasonAvailability>().AddRange(options.Select(o => SeasonAvailability.Seed(season.SeasonID, o.AvailabilityOptionID)));
        var player = await AddUser(60, "LatePlayer");
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SaveSignup(Submit(out var reply, season.SeasonID, player.Id, adding: true, "", [], [], []), season.SeasonID, player.Id, adding: true);

        Assert.That(RepliedWith(reply), Does.Contain("more times than fit here").And.Contain($"https://grif.test/season/{season.SeasonID}/signups"));
    }

    [Test]
    public async Task SignupEdit_ShowsATimeTheSeasonNoLongerOffers_AndTheFormCanTakeItOff()
    {
        var (staff, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var (season, offered, old) = await ASeasonWithTimes("Winter");
        var player = await AddUser(60, "LatePlayer");
        Db.Set<SeasonSignup>().Add(SeasonSignup.Seed(season.SeasonID, player.Id, timeslots: [offered[0], old]));
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SignupEdit(staff.Context, season.SeasonID.ToString(), "LatePlayer");
        var labels = staff.Modal().Components.OfType<NetCord.Rest.LabelProperties>().Select(l => l.Component).OfType<NetCord.Rest.CheckboxGroupProperties>()
            .SelectMany(g => g.Options).Select(o => (o.Label, o.Default)).ToList();
        var shown = staff.Modal().Components.OfType<NetCord.Rest.LabelProperties>().Select(l => l.Component).OfType<NetCord.Rest.CheckboxGroupProperties>()
            .Select(g => g.CustomId).Single(id => id.StartsWith("times:", StringComparison.Ordinal));
        var shownIDs = shown["times:".Length..].Split(',').Select(int.Parse).ToArray();
        await handler.SaveSignup(Submit(out _, season.SeasonID, player.Id, adding: false, "", [], shownIDs, [offered[0]]), season.SeasonID, player.Id, adding: false);
        Db.ChangeTracker.Clear();
        var kept = (await Db.SeasonSignups.AsNoTracking().Include(s => s.SignupAvailability).SingleAsync()).SignupAvailability.Select(a => a.AvailabilityOptionID).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(labels, Does.Contain(("Fri 20:00 (no longer offered)", true)));
            Assert.That(kept, Is.EqualTo(new[] { offered[0] }), "unticked on purpose");
        }
    }

    [Test]
    public async Task TheSignupFormsAndReplies_NameTheSeasonAndThePlayer()
    {
        var (add, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var withdraw = Another(42);
        var season = await AddSeason("Winter");
        var late = await AddUser(60, "LatePlayer");
        var signed = await AddUser(61, "SignedPlayer");
        Db.Set<SeasonSignup>().Add(SeasonSignup.Seed(season.SeasonID, signed.Id));
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SignupAdd(add.Context, season.SeasonID.ToString(), "LatePlayer");
        await handler.SignupWithdraw(withdraw.Context, season.SeasonID.ToString(), "SignedPlayer", canSignUpAgain: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(add.Modal().Title, Does.Contain("LatePlayer").And.Contain("Winter"));
            Assert.That(add.Modal().Title, Has.Length.LessThanOrEqualTo(45));
            Assert.That(withdraw.Content(), Does.StartWith("SignedPlayer's signup for Winter is withdrawn."));
        }
    }

    [Test]
    public async Task TheSignupFormTitle_TellsTwoSeasonsOfOneNameApart_AndKeepsALongGamertag()
    {
        var (a, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var b = Another(42);
        var winter26 = await AddSeason("Winter League 2026");
        var winter27 = await AddSeason("Winter League 2027");
        await AddUser(60, "ALongGamertag01");
        var handler = await Handler();

        await handler.SignupAdd(a.Context, winter26.SeasonID.ToString(), "ALongGamertag01");
        await handler.SignupAdd(b.Context, winter27.SeasonID.ToString(), "ALongGamertag01");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(a.Modal().Title, Does.Contain("2026").And.Contain("ALongGamertag01"));
            Assert.That(b.Modal().Title, Does.Contain("2027").And.Contain("ALongGamertag01"));
            Assert.That(new[] { a.Modal().Title, b.Modal().Title }, Has.All.Length.LessThanOrEqualTo(45));
        }
            }

    [Test]
    public async Task SignupWithdraw_TheyCantSignUpAgainIsTheDefault_AndSaysSoToStaff_AndAllowLiftsIt()
    {
        var (staff, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var allow = Another(42);
        var season = await AddSeason("Winter");
        var player = await AddUser(60, "LatePlayer");
        Db.Set<SeasonSignup>().Add(SeasonSignup.Seed(season.SeasonID, player.Id));
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SignupWithdraw(staff.Context, season.SeasonID.ToString(), "LatePlayer");
        var barred = await Db.SignupWithdrawals.AsNoTracking().AnyAsync();
        await handler.SignupAllow(allow.Context, season.SeasonID.ToString(), "LatePlayer");
        var lifted = await Db.SignupWithdrawals.AsNoTracking().AnyAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(staff.Content(), Does.StartWith("LatePlayer's signup for Winter is withdrawn.").And.Contain("can't sign up again"));
            Assert.That((barred, lifted), Is.EqualTo((true, false)));
            Assert.That(allow.Content(), Does.StartWith("LatePlayer can sign up for Winter again."));
        }
    }

    [Test]
    public async Task TheSignupReplies_SayWhetherThePlayerWasTold_AndWhyNot()
    {
        await Caller(DiscordCaller.Roles.Commissioner);
        var season = await AddSeason("Winter");
        var noDiscord = GrifballWebApp.Domain.Players.User.Seed(userName: "nodisc", xboxUser: GrifballWebApp.Domain.Players.XboxUser.FromXbox(71, "NoDisc"));
        Db.Users.Add(noDiscord);
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SaveSignup(Submit(out var reply, season.SeasonID, noDiscord.Id, adding: true, "", [], [], []), season.SeasonID, noDiscord.Id, adding: true);

        Assert.That(RepliedWith(reply), Does.StartWith("NoDisc's signup for Winter is added.").And.Contain("no Discord linked"));
    }

    [Test]
    public async Task SignupWithdraw_TakesAReason_ForThePlayer_NotRepeatedInTheStaffReply()
    {
        var (staff, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var season = await AddSeason("Winter");
        var player = await AddUser(60, "LatePlayer");
        Db.Set<SeasonSignup>().Add(SeasonSignup.Seed(season.SeasonID, player.Id));
        await Db.SaveChangesAsync();
        var handler = await Handler();

        await handler.SignupWithdraw(staff.Context, season.SeasonID.ToString(), "LatePlayer", canSignUpAgain: false, reason: "No show to **two** games");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Db.SignupWithdrawals.AsNoTracking().SingleAsync()).Reason, Is.EqualTo("No show to **two** games"));
            Assert.That(staff.Content(), Does.StartWith("LatePlayer's signup for Winter is withdrawn."));
        }
    }

    [Test]
    public async Task SignupWithdraw_AReasonOverTheLimit_IsRefusedWithTheLimit()
    {
        var (staff, _) = await Caller(DiscordCaller.Roles.Commissioner);
        var season = await AddSeason("Winter");
        var player = await AddUser(60, "LatePlayer");
        Db.Set<SeasonSignup>().Add(SeasonSignup.Seed(season.SeasonID, player.Id));
        await Db.SaveChangesAsync();
        var handler = await Handler();

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => handler.SignupWithdraw(staff.Context, season.SeasonID.ToString(), "LatePlayer", canSignUpAgain: false, reason: new string('x', 301)));

        Assert.That(ex!.Message, Does.Contain("300"));
    }
}
