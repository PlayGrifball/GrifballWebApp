using Microsoft.Extensions.DependencyInjection.Extensions;
using GrifballWebApp.Application.Availability;
using GrifballWebApp.Application.Brackets;
using GrifballWebApp.Application.Calendar;
using GrifballWebApp.Application.Championships;
using GrifballWebApp.Application.Chat;
using GrifballWebApp.Application.DomainEvents;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Grades;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Historical.Vods;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Application.Leaderboards;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Application.MatchPlanner;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Reschedule;
using GrifballWebApp.Application.Scheduler;
using GrifballWebApp.Application.Search;
using GrifballWebApp.Application.SeasonMatchPage;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.StatFlags;
using GrifballWebApp.Application.TeamPage;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.TeamStandings;
using GrifballWebApp.Application.UserManagement;

namespace GrifballWebApp.Application;

public static class ApplicationServiceCollectionExtensions
{
    /// <summary>
    /// The use cases and their settings. Their ports (the database, the outbox, the Halo client, the draft channel, the
    /// locks, the chat model, the queue's watchers) are the other layers' to register.
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        // The clock the services read (and the agents' get_current_time), unless a host or test set one first
        services.TryAddSingleton(TimeProvider.System);
        services.AddTransient<UrlService>();
        // The chat the Discord bot and the site share (its model is Infrastructure's IChatClientFactory)
        services.AddTransient<GrifChat>();
        // Its model, traced once for the process (a wrapper makes its own ActivitySource and Meter), what people wrote left out
        // unless Chat:Telemetry:SensitiveData is true (anything else is off, with a warning)
        services.AddSingleton(provider =>
        {
            var loggers = provider.GetRequiredService<ILoggerFactory>();
            var sensitiveData = ChatModel.SensitiveDataFrom(configuration, loggers.CreateLogger<ChatModel>());
            return new ChatModel(provider.GetRequiredService<IChatClientFactory>(), loggers, sensitiveData);
        });
        // Every host's askers, counted once per process
        services.AddSingleton(_ => new ChatLimits(configuration.GetValue(ChatLimits.MaxRepliesKey, 1),
            configuration.GetValue(ChatLimits.MonthlyLimitKey, ChatLimits.DefaultMonthlyLimit)));
        // What the chat keeps of a user: their chosen model and their monthly spend
        services.AddTransient<ChatAccounts>();
        // Scheduling: the seasons' rules and the teams' availability (the roster's, or the captain's own)
        services.AddTransient<GrifballWebApp.Application.Scheduling.SeasonSchedulingRulesService>();
        // A season's rules text: written by staff, read by everyone once published
        services.AddTransient<GrifballWebApp.Application.Rules.SeasonRulesService>();
        services.AddTransient<GrifballWebApp.Application.Scheduling.TeamAvailabilityService>();
        services.AddTransient<GrifballWebApp.Application.Scheduling.SchedulingService>();
        // The draft helper: the pool with careers, timeslots and region, and suggested picks
        services.AddTransient<GrifballWebApp.Application.Draft.DraftHelperService>();
        services.AddTransient<GrifballWebApp.Application.Draft.BidDraftService>();
        // Who the voice chat may hear (the Discord bot's /voice)
        services.AddTransient<GrifballWebApp.Application.Voice.VoiceConsents>();
        // Its changes waiting for an answer: in memory unless Infrastructure's Redis (scaled out) is registered
        services.TryAddSingleton<IChatWaiting, MemoryChatWaiting>();
        // Its forms waiting for their answers (offer_form): the same
        services.TryAddSingleton<IChatForms, MemoryChatForms>();
        services.AddTransient<IQueueRepository, QueueRepository>();
        // Joining and leaving, from Discord or the site; the pages hear of it from the spot's domain events
        services.AddTransient<QueueMembership>();

        // The historical archive's players (its import is GrifballWebApp.Historical's AddHistoricalImport)
        services.AddTransient<GamertagClaimService>();
        services.AddTransient<GamertagMatching>();
        // The cleanup of placeholders that are no league players (Infrastructure's XboxPlaceholderCleanupJob)
        services.AddTransient<XboxPlaceholderCleanup>();
        // VODs: found by the refresh jobs (no scheduler of their own), shown on the pages, reviewed by sysadmins
        services.AddTransient<VodService>();
        services.AddOptions<UserClaimOptions>().Bind(configuration.GetSection("UserClaims"));
        services.AddTransient<UserGamertagClaimService>();
        services.AddTransient<DuplicateSuggestionService>();
        services.AddTransient<HistoricalProvenanceService>();

        services.AddTransient<UserMergeAuditService>();
        services.AddTransient<GrifballWebApp.Application.Audit.StaffActionService>();
        services.AddTransient<IBracketService, BracketService>();
        services.AddTransient<EventOrganizerService>();
        services.AddTransient<SignupsService>();
        services.AddTransient<SeasonStatsService>();
        services.AddTransient<MatchmakingStatsService>();
        // Late League's staff controls: low priority, strikes, MMR adjustments, and its matches and queue (each holds the queue's lock, through the IDatabaseLocks port)
        services.AddScoped<LowPriorityService>();
        services.AddTransient<LateLeagueActivityService>();
        services.AddScoped<LateLeagueStaffService>();
        services.AddScoped<PlayerStrikeService>();
        services.AddScoped<MmrAdjustmentService>();
        services.AddTransient<LateLeagueEventService>();
        services.AddTransient<LateLeagueEventAnnouncements>();
        services.AddTransient<ProfileStatsService>();
        // The leaderboards cache's generation: this process's unless Infrastructure's Redis (scaled out) is registered
        services.TryAddSingleton<ILeaderboardsGeneration, MemoryLeaderboardsGeneration>();
        services.AddTransient<LeaderboardsService>();
        services.AddTransient<TeamPageService>();
        services.AddTransient<TeamHistoryService>();
        services.AddTransient<DeploymentHistoryService>();
        services.AddTransient<ProfileCommendationsService>();
        services.AddTransient<ProfileChartsService>();
        services.AddTransient<SeasonService>();
        services.AddTransient<SeasonAwardService>();
        services.AddTransient<SeasonAwardVotingService>();
        services.AddTransient<SeasonHistoryService>();
        services.AddTransient<Commissioner.CommissionerDashboardService>();
        services.AddTransient<Commissioner.SeasonDashboardService>();
        services.AddTransient<SeasonVisibility>();
        services.AddTransient<Home.HomeEventsService>();
        // The calendar feeds of the matches (iCalendar), of what the public may see
        services.AddTransient<MatchCalendarService>();
        services.AddTransient<RegionService>();
        services.AddTransient<ProfilePictureService>();
        services.AddTransient<Spartan.SpartanService>();
        // How far the running renders have got: the render job writes it, a profile reads it
        services.AddSingleton<Spartan.SpartanRenderProgress>();
        services.AddTransient<UserThemeService>();
        services.AddTransient<QuickSearchService>();
        services.AddTransient<TeamService>();
        services.AddTransient<RosterService>();
        services.AddTransient<IUserManagementService, UserManagementService>();
        services.AddTransient<MatchPlannerService>();
        services.AddTransient<ChampionshipService>();
        services.AddTransient<SeasonMatchService>();
        services.AddValidatedStatFlagOptions(configuration);
        services.AddTransient<StatFlagService>();
        services.AddTransient<StaffStatFlagService>();
        services.AddTransient<Blog.BlogService>();
        services.AddTransient<MatchDetailsService>();
        services.AddTransient<MatchReplayService>();
        // The staff's court models page: the film job's queue, and putting a map at its front
        services.AddTransient<CourtModels.CourtModelQueueService>();
        services.AddTransient<XboxAccounts.XboxAccountService>();
        services.AddTransient<XboxAccounts.XboxImageService>();
        // The saved games, as /matches shows them and the agents' get_recent_games gives them
        services.AddTransient<Tools.HaloTools>();
        services.AddTransient<TeamStandingsService>();
        services.AddTransient<ISetGamertagService, SetGamertagService>();
        services.AddTransient<IXboxProofService, XboxProofService>();
        services.AddTransient<ISelfMergeService, SelfMergeService>();
        services.AddTransient<IMainAccountService, MainAccountService>();
        // The defaults of a host with no Discord bot: TryAdd, so the Discord host's own (added before this, in AddDiscord) stands
        Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddTransient<GrifballWebApp.Application.Tools.ISlashCommandCatalog, GrifballWebApp.Application.Tools.NoSlashCommands>(services);
        Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddTransient<IDiscordGamertagSetter, NoDiscordGamertagSetter>(services);
        services.AddTransient<GradesService>();
        services.AddTransient<ScheduleService>();
        services.AddTransient<ScheduleRecommendations>();
        // How long a schedule recommendation may run (ScheduleRecommendationJob): 2000 generations or 2 minutes by default
        services.AddOptions<ScheduleRunOptions>().Bind(configuration.GetSection("ScheduleRecommendations"));
        services.AddTransient<AvailabilityService>();
        services.AddTransient<IUserMergeService, UserMergeService>();
        services.AddScoped<IDiscordAccountLinkService, DiscordAccountLinkService>();
        services.AddTransient<RescheduleService>();
        services.AddTransient<Trades.TradeService>();
        // The domain events' handlers here (the live updates), run once their save is committed. The pages are told through
        // ILiveUpdates: the web host's hub, else nobody; who may watch what is LiveTopicAccess's call
        services.TryAddSingleton<Live.ILiveUpdates, Live.NoLiveUpdates>();
        services.AddTransient<Live.LiveTopicAccess>();
        services.AddTransient<Live.DraftDragAccess>();
        services.AddTransient<Live.LiveSnapshots>();
        services.AddDomainEvents(typeof(ApplicationServiceCollectionExtensions).Assembly);
        return services;
    }

    /// <summary>
    /// StatFlagOptions (the StatFlags section), validated at startup (fourth review): MinTeamSize and MaxAccuracy
    /// positive, MaxTeamSize at least MinTeamSize.
    /// </summary>
    public static IServiceCollection AddValidatedStatFlagOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<StatFlagOptions>()
            .Bind(configuration.GetSection("StatFlags"))
            .Validate(options =>
            {
                (bool Broken, string Message)[] checks =
                [
                    (options.MinTeamSize <= 0, "MinTeamSize must be positive"),
                    (options.MaxTeamSize < options.MinTeamSize, "MaxTeamSize must be at least MinTeamSize"),
                    (options.MaxAccuracy <= 0, "MaxAccuracy must be positive"),
                    (options.KillsOverDeathsPercent < 0, "KillsOverDeathsPercent must not be negative"),
                    (options.KillsOverDeathsSlack < 0, "KillsOverDeathsSlack must not be negative"),
                    (options.MaxDaysFromScheduled < 0, "MaxDaysFromScheduled must not be negative"),
                    (options.MaxKillsOrDeathsPerMinute <= 0, "MaxKillsOrDeathsPerMinute must be positive"),
                    (options.MaxGoalsPerMinute <= 0, "MaxGoalsPerMinute must be positive"),
                    (options.DuplicateGameWithinHours < 0, "DuplicateGameWithinHours must not be negative"),
                    (options.UnusualHistoryGames <= 0, "UnusualHistoryGames must be positive"),
                    (options.UnusualHistoryDays <= 0, "UnusualHistoryDays must be positive"),
                    (options.UnusualMinHistory <= 0 || options.UnusualMinHistory > options.UnusualHistoryGames, "UnusualMinHistory must be positive and at most UnusualHistoryGames"),
                    (options.UnusualFactor <= 1, "UnusualFactor must be above 1"),
                    (options.UnusualMinMargin < 0, "UnusualMinMargin must not be negative"),
                ];
                var errors = checks.Where(c => c.Broken).Select(c => c.Message).ToList();

                if (errors.Count > 0)
                    throw new ArgumentException(string.Join(", ", errors));

                return true;
            })
            .ValidateOnStart();
        return services;
    }
}
