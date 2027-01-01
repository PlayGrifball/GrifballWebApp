using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.DomainEvents;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Historical.Vods;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.DatabaseBackup;
using GrifballWebApp.Infrastructure.Events;
using GrifballWebApp.Infrastructure.Excel;
using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Infrastructure.Historical;
using GrifballWebApp.Infrastructure.Jobs;
using GrifballWebApp.Application.Jobs;
using GrifballWebApp.Application.Scheduler;
using GrifballWebApp.Infrastructure.Matchmaking;
using GrifballWebApp.Infrastructure.Chat;
using GrifballWebApp.Infrastructure.Outbox;
using GrifballWebApp.Infrastructure.Preview;
using GrifballWebApp.Application.SeasonMatchPage;
using GrifballWebApp.Application.XboxAccounts;
using GrifballWebApp.Infrastructure.SeasonMatchPage;
using GrifballWebApp.Infrastructure.Scheduler;
using GrifballWebApp.Infrastructure.Services;
using GrifballWebApp.Infrastructure.Spartan;
using GrifballWebApp.Infrastructure.Teams;
using GrifballWebApp.Infrastructure.UserManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace GrifballWebApp.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// The database: the context (its saves audited and the outbox signaled), its factory, and the use cases' view of it
    /// (<see cref="IApplicationDbContext"/>, the scope's context).
    /// </summary>
    public static IServiceCollection AddGrifballDatabase(this IServiceCollection services)
    {
        // The audit interceptor's user: the request's, else the ambient one (a job's, a Discord interaction's)
        services.AddHttpContextAccessor();
        services.AddSingleton<IAmbientCurrentUser, AmbientCurrentUser>();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<AuditInterceptor>();
        // A change to a user's sign-in or roles ends their live sessions: the web host's, else none
        services.TryAddSingleton<IUserSessions, NoUserSessions>();
        services.AddScoped<UserSessionsInterceptor>();
        // The aggregates' domain events, to their handlers: in the change's transaction before it commits, and after (none
        // registered: nothing happens)
        services.TryAddSingleton<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddSingleton<IBeforeCommitDispatcher, BeforeCommitDispatcher>();
        services.AddScoped<DomainEventsInterceptor>();

        services.AddDbContext<GrifballContext>((provider, options) =>
        {
            options.UseGrifballDatabase(provider.GetRequiredService<IConfiguration>())
                .AddInterceptors(provider.GetRequiredService<AuditInterceptor>(),
                    provider.GetRequiredService<OutboxSignalInterceptor>(),
                    provider.GetRequiredService<UserSessionsInterceptor>(),
                    provider.GetRequiredService<DomainEventsInterceptor>());
        });

        // Its own IDbContextFactory<GrifballContext>: the default one conflicts with the scoped context
        services.AddDbContextFactory<GrifballContext, GrifballContextFactory>();
        services.AddScoped<IApplicationDbContext>(provider => provider.GetRequiredService<GrifballContext>());
        return services;
    }

    /// <summary>
    /// Discord's side of the app that isn't its gateway: its settings (validated; a preview without a bot gets a stand-in
    /// client and Discord off), the draft's on-deck messages, the matchmaking queue, and the outbox that sends what the
    /// use cases queue (OutboxDispatcher, which skips it all while Discord is off).
    /// </summary>
    public static IServiceCollection AddDiscordInfrastructure(this IServiceCollection services, IConfiguration configuration, bool discordOff)
    {
        if (discordOff)
            services.AddPreviewDiscord(configuration);
        else
            services.AddValidatedDiscordOptions(configuration);

        services.AddTransient<DiscordOnDeckMessages>();
        services.AddTransient<QueueService>();
        services.AddDiscordOutbox(configuration);
        services.AddMatchmakingOutboxHandlers();
        services.AddTransient<EventsService>();
        return services;
    }

    /// <summary>
    /// <see cref="DiscordOptions"/> from the Discord section, checked at startup: the bot's sign-in and its draft channel
    /// are required.
    /// </summary>
    public static IServiceCollection AddValidatedDiscordOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DiscordOptions>()
            .Bind(configuration.GetSection("Discord"))
            .Validate(options =>
            {
                var errors = new List<string>();
                if (string.IsNullOrWhiteSpace(options.ClientId))
                    errors.Add("ClientId is required");
                if (string.IsNullOrWhiteSpace(options.ClientSecret))
                    errors.Add("ClientSecret is required");

                if (string.IsNullOrWhiteSpace(options.Token))
                    errors.Add("Token is required");
                if (options.DraftChannel is 0)
                    errors.Add("DraftChannel is required");

                if (errors.Count > 0)
                    throw new ArgumentException(string.Join(", ", errors));

                return true;
            })
            .ValidateOnStart();
        return services;
    }

    /// <summary>
    /// The adapters behind the use cases' ports (the Halo client's pulls, the draft channel, the database locks, the chat
    /// model), the XUID lookups, the jobs (Quartz: the recurring ones, the ones a page starts, and the scheduler), the sheet
    /// export and the database backups.
    /// </summary>
    /// <param name="discordOff">Discord is off (a preview without a bot): its jobs are turned off.</param>
    /// <param name="moreJobs">The jobs of the projects above (GrifballWebApp.Historical's), registered with these.</param>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, bool discordOff, Action<RecurringJobs>? moreJobs = null)
    {
        services.AddTransient<IDataPullService, DataPullService>();
        // The VODs' feeds (VodService)
        services.AddOptions<YouTubeOptions>().Bind(configuration.GetSection("YouTube"));
        services.AddHttpClient<YouTubeClient>(client =>
        {
            client.Timeout = TimeSpan.FromMinutes(1);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("GrifballWebApp/1.0 (VODs)");
        });
        services.AddOptions<XuidLookupOptions>().Bind(configuration.GetSection("XuidLookup"));
        services.AddTransient<XuidLookupService>();
        services.AddSingleton<XuidLookupSignal>();
        // Renames of stored Xbox accounts, asked of Halo (GamertagRefreshJob, and a sysadmin's check of one)
        services.AddOptions<GamertagRefreshOptions>().Bind(configuration.GetSection("GamertagRefresh"));
        services.AddTransient<GamertagRefreshService>();
        services.AddHostedService<XuidLookupWorker>();
        // The gamer pictures and Halo emblems kept for every Xbox account (XboxImageSource, run by the two jobs below)
        services.AddOptions<XboxImagesOptions>().Bind(configuration.GetSection("XboxImages"));
        services.AddHttpClient<IXboxImageDownloader, XboxImageDownloader>(XboxImageDownloader.Configure);
        services.AddSingleton<XboxImageThrottle>();
        services.AddTransient<XboxImageSource>();
        // What every Xbox account that played Halo Infinite has equipped (XboxArmorSource, run by the armor job below)
        services.AddOptions<XboxArmorOptions>().Bind(configuration.GetSection("XboxArmor"));
        services.AddSingleton<XboxArmorThrottle>();
        services.AddTransient<XboxArmorSource>();
        // The Spartans users asked for, rendered by the Spartan render service (SpartanRenderSource, run by the job below)
        services.AddOptions<SpartanRenderOptions>().Bind(configuration.GetSection("SpartanRender"));
        services.AddTransient<SpartanArmorMapper>();
        services.AddTransient<SpartanRenderSource>();
        services.AddTransient<SpartanPictureStore>();
        // League matches' theater films from Halo, kept and decoded into replays (MatchFilmSource, run by the job below): the
        // chunks come from Halo's film storage, and the decoder is a file in the image (film-replay)
        services.AddOptions<MatchFilmsOptions>().Bind(configuration.GetSection("MatchFilms"));
        services.AddHttpClient<IFilmChunkDownloader, FilmChunkDownloader>(FilmChunkDownloader.Configure);
        services.AddSingleton<IFilmDecoder, ProcessFilmDecoder>();
        services.AddSingleton<CourtWaits>();
        services.AddTransient<MatchFilmSource>();
        // The courts' 3D models, asked of the render service's court export (the same service, address and key as the
        // Spartans'). One that has no such export yet answers 404, which is "nothing to ask now"
        services.AddHttpClient<ICourtRenderer, HttpCourtRenderer>(client => HttpCourtRenderer.Configure(client, configuration));
        services.AddTransient<MapFiles>();
        services.AddTransient<MapCourtModelSource>();
        services.AddSingleton<Application.CourtModels.ICourtModelRecipe, CourtModelRecipe>();
        services.AddTransient<MapInfoSource>();
        services.AddTransient<ModeInfoSource>();
        services.AddScoped<Application.MatchDetails.ICourtModelFiles, CourtModelFiles>();
        services.AddScoped<Application.Spartan.ISpartanFiles, SpartanFiles>();
        services.AddScoped<Application.Spartan.ISpartanPictures, SpartanPictureStore>();
        // The game's own Spartan clips for the theater view, from the same render service
        // (kept in the database by SpartanClipsSource, run by the job below, and served from there)
        services.AddOptions<SpartanClipsOptions>().Bind(configuration.GetSection("SpartanClips"));
        services.AddHttpClient<ISpartanAnimations, HttpSpartanAnimations>(client => HttpCourtRenderer.Configure(client, configuration));
        services.AddTransient<SpartanClipsSource>();
        services.AddScoped<Application.MatchDetails.ISpartanClipFiles, SpartanClipFiles>();
        services.AddSingleton<Application.MatchDetails.ISpartanClipsNudge, SpartanClipsNudge>();
        // Whole matches as Blender files, made at the same render service from what the site keeps of them (MatchBlendJob, queued from a
        // match's page). Sending one, or its file, takes minutes
        services.AddHttpClient<IMatchBlendRenderer, HttpMatchBlendRenderer>(client =>
        {
            HttpCourtRenderer.Configure(client, configuration);
            client.Timeout = TimeSpan.FromMinutes(15);
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5) });
        services.AddTransient<IMatchBlendTar, MatchBlendTar>();
        services.AddScoped<Application.MatchDetails.IMatchBlends, MatchBlends>();
        // The names and pictures of Halo's armor and coatings, for the Spartan editor (HaloItemSource, run by the item job below)
        services.AddOptions<HaloItemOptions>().Bind(configuration.GetSection("HaloItems"));
        services.AddSingleton<HaloItemState>();
        services.AddTransient<HaloItemSource>();
        // A season match's pull from Halo, queued from its page and the agents' tools
        services.AddTransient<ISeasonMatchPulls, SeasonMatchPulls>();
        // An Xbox account's pull from Halo, queued from its page
        services.AddTransient<IXboxAccountPulls, XboxAccountPulls>();
        // The jobs page's controls and the scheduler's runs, for the agents' staff tools
        services.AddTransient<IJobControl, JobControl>();
        services.AddTransient<IScheduleRecommendationRuns, GrifballWebApp.Infrastructure.Scheduler.ScheduleRecommendationRuns>();
        // Quartz.NET: the recurring jobs (their schedules, kept in the database, and the Jobs page) and the scheduler that runs them
        services.AddJobs(configuration, jobs =>
        {
            jobs.Add<XboxPlaceholderJob>(XboxPlaceholderJob.Definition);
            jobs.Add<GamertagRefreshJob>(GamertagRefreshJob.Definition);
            jobs.Add<XboxGamerPictureJob>(XboxGamerPictureJob.Definition);
            jobs.Add<XboxEmblemJob>(XboxEmblemJob.Definition);
            jobs.Add<XboxArmorJob>(XboxArmorJob.Definition);
            jobs.Add<SpartanRenderJob>(SpartanRenderJob.Definition);
            jobs.Add<HaloItemJob>(HaloItemJob.Definition);
            // Run from the Jobs page only: it deletes users
            jobs.Add<XboxPlaceholderCleanupJob>(XboxPlaceholderCleanupJob.Definition);
            jobs.Add<ActiveSeasonPullJob>(ActiveSeasonPullJob.Definition);
            jobs.Add<MatchVariantBackfillJob>(MatchVariantBackfillJob.Definition);
            jobs.Add<MatchFilmJob>(MatchFilmJob.Definition);
            jobs.Add<SpartanClipsJob>(SpartanClipsJob.Definition);
            jobs.Add<PasswordResetLinkCleanupJob>(PasswordResetLinkCleanupJob.Definition);
            jobs.Add<GrifballWebApp.Infrastructure.Blog.BlogImageCleanupJob>(GrifballWebApp.Infrastructure.Blog.BlogImageCleanupJob.Definition);
            jobs.Add<GrifballWebApp.Infrastructure.Teams.DraftBidsJob>(GrifballWebApp.Infrastructure.Teams.DraftBidsJob.Definition);
            // Discord's: off while Discord is (a preview without a bot)
            jobs.Add<MatchmakingQueueJob>(MatchmakingQueueJob.Definition(enabled: !discordOff));
            jobs.Add<SeasonEventsJob>(SeasonEventsJob.Definition(enabled: !discordOff));
            jobs.Add<LateLeagueEventAnnouncementJob>(LateLeagueEventAnnouncementJob.Definition(enabled: !discordOff));
            jobs.Add<GrifballWebApp.Infrastructure.Events.AwardVotingJob>(GrifballWebApp.Infrastructure.Events.AwardVotingJob.Definition);
            // Started from a page, with an input (OnDemandJobs)
            jobs.AddOnDemand<SeasonMatchPullJob>("season-match-pull", SeasonMatchPullJob.Description);
            jobs.AddOnDemand<XboxAccountPullJob>("xbox-account-pull", XboxAccountPullJob.Description);
            jobs.AddOnDemand<MatchBlendJob>("match-blend", MatchBlendJob.Description);
            jobs.AddOnDemand<ScheduleRecommendationJob>("schedule-recommendation", ScheduleRecommendationJob.Description);
            jobs.AddOnDemand<DatabaseBackupJob>("database-backup", DatabaseBackupJob.Description);
            jobs.AddOnDemand<DatabaseExportJob>("database-export", DatabaseExportJob.Description);
            // Queued as a worker starts (ScratchScaleDown), with an on-demand scratch server only
            ScratchStopJobRegistration.AddScratchStop(jobs, configuration);
            moreJobs?.Invoke(jobs);
        });

        // The Discord posts of the draft and of Late League's matches: their domain events' handlers, queued on the outbox in the
        // change's own transaction (DraftDiscordPosts, LateLeagueDiscordPosts)
        services.AddDomainEvents(typeof(InfrastructureServiceCollectionExtensions).Assembly);
        // The staff audit log: what the before-commit handlers of GrifballWebApp.Infrastructure.Audit write, once a commit
        services.AddScoped<GrifballWebApp.Infrastructure.Jobs.JobScope>();
        services.AddScoped<GrifballWebApp.Infrastructure.Audit.StaffActionLog>();
        services.AddTransient<IDatabaseLocks, ContextDatabaseLocks>();
        services.AddTransient<ExcelService>();
        // The tabs' gids the historical import links a row's cells with: through the export's service account, where its key is set
        if (GoogleSheetTabs.KeyPath(configuration) is { } googleKey)
            services.AddSingleton<IGoogleSheetTabs>(_ => new GoogleSheetTabs(GoogleSheetTabs.ServiceFor(googleKey)));
        services.AddDatabaseBackups(configuration);
        services.AddTransient<GetsertXboxUserService>();
        // A preview's smoke players get made-up gamertags; everything else is looked up on Halo
        if (PreviewMode.IsEnabled(configuration))
            services.AddTransient<IGetsertXboxUserService, PreviewSmokeXboxUsers>();
        else
            services.AddTransient<IGetsertXboxUserService, GetsertXboxUserService>();
        // The chats' models (GrifChat): Ollama's and Claude's, one factory for both (ChatClients). Another provider is another
        // ChatProvider there, not another IChatClientFactory here: a second registration would replace it
        services.AddChatModels(configuration);
        // The voice chat's speech (Speech:Url): none, no voice
        services.AddChatSpeech(configuration);
        return services;
    }

    /// <summary>
    /// The Database Backup page's backup and export: run as jobs (BackupJobs); the made file stays on the pod that made it,
    /// and an API pod fetches it from there (DatabaseBackup:NodeUrl, set by the chart on a worker, recorded with the run).
    /// </summary>
    private static void AddDatabaseBackups(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<DatabaseBackupService>();
        services.AddSingleton<BackupFiles>();
        services.AddTransient<BackupRuns>();
        services.AddTransient<BackupDownloads>();
        // No overall timeout (a backup can be large, and streams for as long as it takes), but a worker that's gone is
        // given up on quickly.
        services.AddHttpClient(BackupDownloads.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5) });
        // The scratch server started on demand (the chart's backupScratch.mode onDemand), and stopped at startup: by a job
        // queued then (ScratchStopJob), in the backups' execution group, so never under a backup on another worker.
        if (configuration["DatabaseBackup:Scratch:Deployment"] is { Length: > 0 } scratchDeployment)
        {
            services.AddSingleton<IScratchScaler>(provider => KubernetesScratchScaler.InCluster(
                scratchDeployment, provider.GetRequiredService<ILogger<KubernetesScratchScaler>>()));
            services.AddHostedService<ScratchScaleDown>();
        }
    }
}
