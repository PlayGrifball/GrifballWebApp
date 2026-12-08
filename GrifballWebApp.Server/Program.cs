using DiscordInterface.Generated;
using GrifballWebApp.Server.Profile;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Application.Notifications;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Historical;
using GrifballWebApp.Infrastructure.DatabaseBackup;
using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Infrastructure.Spartan;
using GrifballWebApp.Infrastructure.Preview;
using GrifballWebApp.Infrastructure.Redis;
using GrifballWebApp.Server.Chat;
using GrifballWebApp.Server.Commands;
using GrifballWebApp.Server.DatabaseBackup;
using GrifballWebApp.Server.Hosting;
using GrifballWebApp.Server.Identity;
using GrifballWebApp.Server.Live;
using GrifballWebApp.Server.Matchmaking;
using GrifballWebApp.Server.Mcp;
using GrifballWebApp.Server.Preview;
using GrifballWebApp.Server.SignalR;
using GrifballWebApp.Server.Signups;
using GrifballWebApp.Server.Teams;
using GrifballWebApp.Server.Telemetry;
using GrifballWebApp.Server.Telemetry.Browser;
using GrifballWebApp.Server.Telemetry.Query;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using NetCord.Hosting.Gateway;
using NetCord.Hosting.Rest;
using NetCord.Hosting.Services;
using NetCord.Hosting.Services.ApplicationCommands;
using NetCord.Hosting.Services.ComponentInteractions;
using Serilog;
using TypedSignalR.Client.DevTools;
using System.Security.Cryptography.X509Certificates;

namespace GrifballWebApp.Server;

public class Program
{
    public static async Task<int> Main(string[] args)
    {
        Log.Logger = LoggingExtensions.CreateBootstrapLogger();

        Log.Logger.ForContext<Program>().Information("Starting up");

        try
        {
            await Run(args);
            return 0;
        }
        // HostAbortedException: EF tooling stopping the host on purpose after reading its services.
        catch (Exception ex) when (ex is not HostAbortedException)
        {
            Log.Logger.ForContext<Program>().Fatal(ex, "Fatal error");
            return 1;
        }
        finally
        {
            await Log.CloseAndFlushAsync();
        }
    }

    public static async Task Run(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        var previewMode = PreviewMode.IsEnabled(builder.Configuration);
        // A preview turns Discord off unless its preview slot gives it a bot token; then Discord runs as normal.
        var discordOff = PreviewMode.DisablesDiscord(builder.Configuration);
        if (discordOff)
            Log.Logger.ForContext<Program>().Warning(PreviewMode.StartupMessage);
        else if (previewMode)
            Log.Logger.ForContext<Program>().Warning(PreviewMode.DiscordStartupMessage);

        // App:Role: all (the default) runs everything; scaled out, api processes serve the site, workers run the jobs
        // and the background services, and one discord process runs the Discord gateway and what must run once.
        var role = AppRole.FromConfiguration(builder.Configuration);
        if (role.Kind is not AppRoleKind.All)
            Log.Logger.ForContext<Program>().Information("Role: {Role}", role.Kind);

        var telemetry = TelemetryOptions.FromConfiguration(builder.Configuration, builder.Environment, GitInfo.CommitShortHash);
        builder.AddSerilogLogging(telemetry);
        // Gateway (the default, previews included) or Direct; logged so the active mode is in the startup logs.
        var haloSettings = HaloInfiniteSettings.FromConfiguration(builder.Configuration);
        Log.Logger.ForContext<Program>().Information("{HaloInfinite}", haloSettings);
        // Several pods (App:Role api or worker) need the gateway: in Direct mode the tokens are files in one pod's working directory.
        role.EnsureSupports(haloSettings);

        await AddWebHostAsync(builder, telemetry, role, discordOff,
            // A preview in Direct mode has no Microsoft app or tokens to probe with; in Gateway mode it probes the gateway.
            haloHealthCheck: !(previewMode && haloSettings.Mode == HaloInfiniteMode.Direct));
        builder.Services.AddGrifballDatabase();
        AddIdentity(builder.Services);
        AddDiscord(builder, role, discordOff);
        builder.Services.AddApplication(builder.Configuration);
        builder.Services.AddInfrastructure(builder.Configuration, discordOff, HistoricalServiceCollectionExtensions.AddHistoricalJobs);
        builder.Services.AddHistoricalImport(builder.Configuration);
        AddDiscordHandlers(builder.Services);

        // Encrypted with DataProtection:Certificate when it's set (DataProtectionAtRest), so backups can't sign anyone in.
        var keyCertificate = DataProtectionAtRest.Certificate(builder.Configuration);
        builder.Services.AddDataProtection().PersistKeysToDbContext<GrifballContext>().ProtectKeysWith(keyCertificate);
        AddAuthentication(builder, discordOff);

        var retryDelayCalculator = new RetryDelayCalculator();
        builder.Services.AddSingleton<IRetryDelayCalculator>(retryDelayCalculator);

        // IHaloInfiniteClient: the Halo gateway (default) or the app's own sign-in (HaloInfinite:Mode Direct).
        builder.AddHaloInfinite(haloSettings, retryDelayCalculator);

        builder.Services.AddSpartanRender(builder.Configuration);
        builder.Services.AddSpartanModelCompression();

        // Last: drops the hosted services this role doesn't run (the workers' and the discord process's).
        builder.Services.ApplyAppRole(role);

        var app = builder.Build();

        await PrepareDatabaseAsync(app, keyCertificate);
        MapEndpoints(app, role, discordOff);

        await app.RunAsync();
    }

    /// <summary>The web host's own services: telemetry, health, forwarded headers, errors, SignalR, MVC and Swagger.</summary>
    private static async Task AddWebHostAsync(WebApplicationBuilder builder, TelemetryOptions telemetry, AppRole role, bool discordOff, bool haloHealthCheck)
    {
        builder.Services.AddMetricsAndTracing(telemetry, builder.Configuration);
        // The Telemetry page: the same telemetry read back from Loki, Prometheus and Tempo (TelemetryQuery:*)
        builder.Services.AddTelemetryQuery(builder.Configuration, telemetry.ServiceName);
        // The browser's telemetry (ClientTelemetry:*): its spans and logs on to the collector, its Web Vitals as
        // metrics; rate-limited per client while signed out
        builder.Services.AddClientTelemetry(builder.Configuration, telemetry);
        builder.Services.AddAppHealthChecks(builder.Configuration, discord: !discordOff && role.RunsDiscord, haloInfinite: haloHealthCheck, spartanRender: true);
        (await builder.Services.ConfigureAppForwardedHeadersAsync(builder.Configuration)).LogTo(Log.Logger);

        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
        // Every ProblemDetails response through IProblemDetailsService (the access token rules, #549) gets a trace ID too,
        // as GlobalExceptionHandler's own already do.
        builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            context.ProblemDetails.Extensions["traceId"] = System.Diagnostics.Activity.Current?.Id ?? context.HttpContext.TraceIdentifier);

        builder.Services.AddSignalR(options =>
        {
            // First: every call and connection checked against the database's user, a refusal no fault to the error log
            options.AddFilter<HubSessionFilter>();
            options.AddFilter<ExceptionLogHubFilter>();
            options.AddFilter<UserContextHubFilter>();
        })
        // The chat's question comes with its conversation, past the default 32 KB a message
        .AddHubOptions<ChatHub>(options => options.MaximumReceiveMessageSize = ChatHub.MaximumReceiveMessageSize)
        // Scaled out (ConnectionStrings:Redis): every process's hub messages reach every API pod's browsers.
        .AddAppBackplane(builder.Configuration);
        // The hubs' users as they are now, and their connections ended on every pod when their sign-in or roles change
        // (HubSessions.cs). IUserSessions once, here, for every role: a worker's save tells the API pods too. AddGrifballDatabase
        // only adds its own (none) when nothing has (TryAdd), and runs after this.
        builder.Services.AddScoped<HubUser>();
        builder.Services.AddScoped<HubSessionValidator>();
        builder.Services.AddSingleton<HubConnections>();
        builder.Services.AddSingleton<GrifballWebApp.Application.Identity.IUserSessions, HubUserSessions>();
        // Where the hubs are: the API role's processes alone hold connections to end
        if (role.ServesApi)
        {
            builder.Services.AddHostedService<HubUserSessionsListener>();
            builder.Services.AddHostedService<HubSessionSweep>();
        }

        // The pages are told what changed once it is committed (the domain events' LiveUpdatesHandler), from every role: its
        // messages reach every API pod's browsers through the backplane. Who is on the site is the API role's, where the tabs
        // are: each pod's own, with every other's through Redis when scaled out. LiveOptions (LiveDelivery's tuning) is only
        // ever read on the API role, but validated for every role, so a bad setting fails every process at startup alike.
        builder.Services.AddValidatedLiveOptions(builder.Configuration);
        builder.Services.AddSingleton<LiveUpdates>();
        builder.Services.AddSingleton<GrifballWebApp.Application.Live.ILiveUpdates>(provider => provider.GetRequiredService<LiveUpdates>());
        builder.Services.AddHostedService(provider => provider.GetRequiredService<LiveUpdates>());
        if (role.ServesApi)
        {
            // Where the pages' connections are: what each watches, the changes to them (with the data of the topics many
            // watch, built once here), the other processes' changes through Redis when scaled out
            builder.Services.AddSingleton<LiveWatchers>();
            builder.Services.AddSingleton<LiveDelivery>();
            builder.Services.AddHostedService<LiveRelayListener>();
            builder.Services.AddScoped<PresencePages>();
            builder.Services.AddSingleton<IPresenceStore>(provider => provider.GetService<AppRedis>() is { } redis
                ? ActivatorUtilities.CreateInstance<RedisPresenceStore>(provider, redis)
                : new MemoryPresenceStore());
            builder.Services.AddSingleton<PresenceTracker>();
            builder.Services.AddHostedService(provider => provider.GetRequiredService<PresenceTracker>());
        }

        // Cookie sessions must send the antiforgery token with every change (CookieAntiforgeryFilter).
        builder.Services.AddAntiforgery(BrowserAuth.ConfigureAntiforgery);
        builder.Services.AddMemoryCache();
        // HybridCache, what the app caches through (the leaderboards, the Spartan catalog and armor); scaled out
        // (ConnectionStrings:Redis), Redis behind it, so every API pod shows the same
        builder.Services.AddAppDistributedCache(builder.Configuration);
        builder.Services.AddControllers(options =>
            {
                options.Filters.Add<CookieAntiforgeryFilter>();
                // A season not announced yet is staff's alone (#435)
                options.Filters.Add<GrifballWebApp.Server.Seasons.SeasonVisibilityFilter>();
                // Managing tokens, the account's password/email/logins, merges and deleting it stay browser only (#549)
                options.Filters.Add<DenyAccessTokenFilter>();
            })
            .AddJsonOptions(options => ApiJson.Configure(options.JsonSerializerOptions));

        AddApiDescription(builder);
    }

    /// <summary>
    /// The OpenAPI document (Microsoft.AspNetCore.OpenApi, OpenAPI 3.2), which the client is generated from
    /// (grifballwebapp.client/openapi.json). Actions' and DTOs' XML doc comments reach it through the package's source
    /// generator, which adds its transformers to the AddOpenApi call here (GenerateDocumentationFile, each .csproj).
    /// </summary>
    private static void AddApiDescription(WebApplicationBuilder builder)
    {
        builder.Services.AddEndpointsApiExplorer();

        // "OpenApi:Servers" (appsettings.json): every other environment's URL, offered in the document alongside the
        // one it was requested from (OpenApiServers.Build).
        builder.Services.Configure<OpenApiServersOptions>(builder.Configuration.GetSection("OpenApi"));
        builder.Services.AddHttpContextAccessor();
        builder.Services.TryAddEnumerable(ServiceDescriptor.Transient<IApiDescriptionProvider, NullableEnumDefaultsProvider>());

        // The generator reads minimal APIs' JSON settings, not MVC's (ApiJson): enums by name, and numbers only numbers
        // (the web defaults also read them from strings, which it describes as "integer or string"). Not the date and
        // time converters: a type with a converter of its own is described as anything.
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
            options.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict;
        });

        builder.Services.AddOpenApi("v1", options =>
        {
            // Names and shapes the client is generated from: short type names and every property the API always writes
            // required (OpenApiSchemas.cs)
            options.CreateSchemaReferenceId = new SchemaReferenceIds().For;
            options.ShouldInclude = api => OpenApiInclusion.Includes("v1", api);
            options.AddSchemaTransformer<EveryPropertyRequiredFilter>();
            options.AddSchemaTransformer<NumberEnumSchemaFilter>();
            options.AddSchemaTransformer<BinaryFileSchemaFilter>();
            options.AddOperationTransformer<JsonOnlyOperationFilter>();
            options.AddOperationTransformer<ImagesAsOneMediaTypeOperationFilter>();
            options.AddOperationTransformer<JsonNamedQueryParametersFilter>();
            options.AddDocumentTransformer<HubSchemasDocumentFilter>();
            options.AddDocumentTransformer((document, context, _) =>
            {
                Describe(document, context.ApplicationServices);
                return Task.CompletedTask;
            });
        });
    }

    /// <summary>The document's title, servers and bearer security.</summary>
    private static void Describe(OpenApiDocument document, IServiceProvider services)
    {
        document.Info = new OpenApiInfo { Title = "GrifballWebApp.Server", Version = "1.0" };

        if (services.GetRequiredService<IHttpContextAccessor>().HttpContext?.Request is { } request)
        {
            var requestUrl = $"{request.Scheme}://{request.Host}{ApiLocations.PublicPrefix}";
            var configured = services.GetRequiredService<IOptions<OpenApiServersOptions>>().Value.Servers;
            document.Servers = OpenApiServers.Build(requestUrl, configured, services.GetRequiredService<IHostEnvironment>().IsDevelopment());
        }

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            In = ParameterLocation.Header,
            Description = "Please enter a valid token",
            Name = "Authorization",
            Type = SecuritySchemeType.Http,
            BearerFormat = "JWT",
            Scheme = "Bearer",
        };
        // The scheme's own name: "bearer" referred to none, so the requirement was written empty
        document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", document)] = [] }];
    }

    /// <summary>ASP.NET Core Identity on the app's users, and the browser's session cookie.</summary>
    private static void AddIdentity(IServiceCollection services)
    {
        services.AddAuthorization();

        services.AddIdentity<User, Role>(options =>
        {
            options.SignIn.RequireConfirmedAccount = false;
            options.SignIn.RequireConfirmedPhoneNumber = false;
            options.SignIn.RequireConfirmedEmail = false;
        })
        .AddDefaultTokenProviders()
        .AddSignInManager<SignInManager<User>>()
        .AddEntityFrameworkStores<GrifballContext>();

        // The browser's session: an HttpOnly, Secure, SameSite=Lax cookie (BrowserAuth).
        services.ConfigureApplicationCookie(BrowserAuth.ConfigureCookie);
        // Check sessions against the security stamp often (default 30 min), so Logout ends copies of the cookie.
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = BrowserAuth.SecurityStampValidationInterval);
    }

    /// <summary>
    /// Discord: its settings and outbox (Infrastructure), and the gateway with its
    /// commands, components and message handler on the discord process, or only its REST client elsewhere.
    /// </summary>
    private static void AddDiscord(WebApplicationBuilder builder, AppRole role, bool discordOff)
    {
        builder.Services.AddDiscordInfrastructure(builder.Configuration, discordOff);

        if (!discordOff && role.RunsDiscord)
        {
            builder.Services.AddDiscordGateway(options =>
            {
                // Guilds and GuildVoiceStates: /voice finds the caller's voice channel, and joins it
                options.Intents = NetCord.Gateway.GatewayIntents.MessageContent |
                                  NetCord.Gateway.GatewayIntents.GuildMessages |
                                  NetCord.Gateway.GatewayIntents.DirectMessages |
                                  NetCord.Gateway.GatewayIntents.Guilds |
                                  NetCord.Gateway.GatewayIntents.GuildVoiceStates;
            })
            .AddGatewayHandlers(typeof(Program).Assembly)
            // DiscordInteractionPipeline sets the audit user and handles exceptions for every command and component
            .AddApplicationCommands(options => DiscordInteractionPipeline.Use(options))
            .AddApplicationCommands<NetCord.UserCommandInteraction, NetCord.Services.ApplicationCommands.UserCommandContext>(options => DiscordInteractionPipeline.Use(options))
            .AddComponentInteractions<NetCord.ButtonInteraction, NetCord.Services.ComponentInteractions.ButtonInteractionContext>(options => DiscordInteractionPipeline.Use(options))
            .AddComponentInteractions<NetCord.StringMenuInteraction, NetCord.Services.ComponentInteractions.StringMenuInteractionContext>(options => DiscordInteractionPipeline.Use(options))
            .AddComponentInteractions<NetCord.ModalInteraction, NetCord.Services.ComponentInteractions.ModalInteractionContext>(options => DiscordInteractionPipeline.Use(options));
            // /help reads the commands from the gateway's command service: only this role has it
            builder.Services.AddTransient<HelpCommandsHandler>();
            builder.Services.AddTransient<GrifballWebApp.Application.Tools.ISlashCommandCatalog, GrifballWebApp.Server.Commands.DiscordSlashCommandCatalog>();
            // The bot's voice channels (/voice): this role runs the gateway they are joined through
            builder.Services.AddSingleton<GrifballWebApp.Server.Voice.IVoiceConnector, GrifballWebApp.Server.Voice.NetCordVoiceConnector>();
            builder.Services.AddSingleton(new GrifballWebApp.Server.Voice.VoiceOptions(TimeSpan.FromMilliseconds(builder.Configuration.GetValue("Speech:EndOfLineMilliseconds", 700)),
                builder.Configuration.GetValue("Speech:LogIgnoredTranscripts", false)));
            builder.Services.AddSingleton<GrifballWebApp.Server.Voice.VoiceSessions>();
            builder.Services.AddTransient<GrifballWebApp.Server.Voice.VoiceCommandsHandler>();
        }
        else if (!discordOff)
        {
            // The API and worker roles send Discord messages but have no gateway (the discord role's): just the REST client.
            builder.Services.AddDiscordRest();
        }

        builder.Services.AddSingleton<IDiscordRestClient, DiscordRestClient>();

        // The notifications' handlers are the web host's (the queue's Discord message)
        builder.Services.AddNotifications(typeof(Program).Assembly);
    }

    /// <summary>The Discord interactions' handlers, and the web host's own identity services.</summary>
    private static void AddDiscordHandlers(IServiceCollection services)
    {
        services.AddTransient<DiscordSetGamertag>();
        services.AddTransient<DiscordVerifyPrompt>();
        services.AddTransient<GrifballWebApp.Application.Profile.IDiscordGamertagSetter, DiscordSetGamertag>();
        services.AddTransient<MatchmakingButtonHandler>();
        services.AddTransient<MatchmakingStringMenuHandler>();
        services.AddTransient<SignupButtonHandler>();
        services.AddTransient<MessageCreateHandler>();
        services.AddTransient<ChatConfirmButtonHandler>();
        services.AddTransient<ChatFormHandler>();
        services.AddTransient<DraftStringMenuHandler>();
        services.AddTransient<DiscordCommandsHandler>();
        services.AddTransient<DiscordCaller>();
        services.AddTransient<CommandLookups>();
        services.AddTransient<PullToolsFor>();
        services.AddTransient<SeasonCommandsHandler>();
        services.AddTransient<TeamCommandsHandler>();
        services.AddTransient<PlayerCommandsHandler>();
        services.AddTransient<CommandViewHandler>();
        services.AddTransient<UserCommandsHandler>();
        services.AddTransient<MatchCommandsHandler>();
        services.AddTransient<BrowseCommandsHandler>();
        services.AddTransient<LateLeagueEventCommandsHandler>();
        services.AddTransient<PersonalCommandsHandler>();
        services.AddTransient<RescheduleSuggestions>();
        services.AddTransient<AdminCommandsHandler>();
        services.AddTransient<LowPriorityCommandsHandler>();
        services.AddTransient<LateLeagueStaffCommandsHandler>();
        services.AddTransient<IExternalLoginService, ExternalLoginService>();
        services.AddTransient<IXboxSignInService, XboxSignInService>();
        services.AddTransient<IPlaceholderTakeover, PlaceholderTakeover>();
        services.AddHttpClient<IDiscordConnectionsClient, DiscordConnectionsClient>();
    }

    /// <summary>
    /// A request is authenticated by its bearer token if it has one (scripts, the smoke suite), otherwise by the browser's
    /// cookie. Challenges and forbids go the same way: 401/403, never a redirect. The default sign-in scheme stays
    /// Identity's external cookie (Discord's round trip).
    /// </summary>
    private static void AddAuthentication(WebApplicationBuilder builder, bool discordOff)
    {
        var authentication = builder.Services.AddAuthentication(options =>
        {
            options.DefaultScheme = BrowserAuth.Scheme;
            options.DefaultAuthenticateScheme = BrowserAuth.Scheme;
            options.DefaultChallengeScheme = BrowserAuth.Scheme;
            options.DefaultForbidScheme = BrowserAuth.Scheme;
        })
        .AddPolicyScheme(BrowserAuth.Scheme, "Cookie or bearer token", options =>
        {
            options.ForwardDefaultSelector = BrowserAuth.SelectScheme;
        })
        .AddBearerToken(IdentityConstants.BearerScheme, options =>
        {
            options.BearerTokenExpiration = TimeSpan.FromMinutes(15);
            // A hub's token from its query too, where SignalR's clients send it (BrowserAuth.HubAccessToken); none: the
            // handler reads the Authorization header as always
            options.Events.OnMessageReceived = context =>
            {
                context.Token = BrowserAuth.HubAccessToken(context.HttpContext);
                return Task.CompletedTask;
            };
        });

        // "Sign in with Xbox", when the server has a Microsoft app for it
        authentication.AddXbox(builder.Configuration);

        // The MCP server, and the personal access tokens that sign its clients in (on its endpoint only)
        builder.Services.AddGrifMcp(authentication);

        if (!discordOff)
        {
            authentication.AddDiscord(options =>
            {
                options.ClientId = builder.Configuration.GetValue<string>("Discord:ClientId") ?? throw new Exception("Discord:ClientId is missing");
                options.ClientSecret = builder.Configuration.GetValue<string>("Discord:ClientSecret") ?? throw new Exception("Discord:ClientSecret is missing");
                options.SignInScheme = IdentityConstants.ExternalScheme;
                // The connections of the account, for proving a gamertag from them (ExternalLoginsController.VerifyWithDiscord): only
                // the external cookie holds them, until the round trip is finished
                options.SaveTokens = true;
            });
        }
    }

    /// <summary>
    /// The database brought up to date (when ApplyMigrations allows, and created when CreateDatabase does), the data
    /// protection keys kept in the clear dropped once there is a certificate, and the preview's smoke accounts.
    /// </summary>
    private static async Task PrepareDatabaseAsync(WebApplication app, X509Certificate2? keyCertificate)
    {
        using var scope = app.Services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

        using var context = scope.ServiceProvider.GetRequiredService<GrifballContext>();

        var exists = await context.Database.GetService<IRelationalDatabaseCreator>().ExistsAsync();
        var missingMigrations = await context.Database.GetPendingMigrationsAsync();

        if (exists is false || missingMigrations.Any())
        {
            if (exists is false)
                logger.LogWarning("Database does not exist");
            else
                logger.LogWarning("Missing migrations: {MissingMigrations}", missingMigrations);

            if (app.Services.GetRequiredService<IConfiguration>().GetValue("ApplyMigrations", false) is false)
            {
                throw new Exception("Database is missing migrations or does not exist, ApplyMigrations is false so no attempt will be made to apply migrations");
            }

            if (exists is false && app.Services.GetRequiredService<IConfiguration>().GetValue("CreateDatabase", false) is false)
            {
                throw new Exception("Database does not exist and CreateDatabase is false. Will not attempt to apply migrations");
            }

            logger.LogInformation("Applying migrations");
            await context.Database.MigrateAsync();
            logger.LogInformation("Migrations applied");
        }

        await DataProtectionAtRest.DiscardUnencryptedKeysAsync(context, keyCertificate, logger);

        // Preview mode only (it checks): the smoke suite's accounts.
        await PreviewSmokeUsers.EnsureAsync(app.Configuration, scope.ServiceProvider.GetRequiredService<UserManager<User>>(), logger);
    }

    /// <summary>The request pipeline and its endpoints: the API and hubs on the API role, health everywhere.</summary>
    private static void MapEndpoints(WebApplication app, AppRole role, bool discordOff)
    {
        // Forwarded headers first: everything after sees the real client address and scheme.
        app.UseForwardedHeaders();
        app.UseRequestTelemetry();
        // Only a Spartan's 3D model is compressed (SpartanModelCompression)
        app.UseResponseCompression();

        app.UseExceptionHandler();
        // An error answered without a body (an empty 401/403/404/405, the auth middleware's too) gets a ProblemDetails one
        app.UseStatusCodePages();

        // The API's description in every environment, wherever the API is served: callers reach it at /api/swagger.
        // The page asks for its document relative to itself, so it works under the prefix, and "Try it out" calls the
        // API through /api (or the backend itself, with no proxy in front, in development).
        if (role.ServesApi)
        {
            app.MapOpenApi("swagger/{documentName}/swagger.json");
            app.UseSwaggerUI(options =>
            {
                options.SwaggerEndpoint("v1/swagger.json", "GrifballWebApp");
                // A signed-in browser's changes need the antiforgery token, as the site's own calls do
                options.UseRequestInterceptor(SwaggerUiAntiforgery.RequestInterceptor);
            });
        }

        //app.UseHttpsRedirection();

        // Explicitly, after the forwarded headers: left out, WebApplication adds it at the start of the
        // pipeline, where the Discord callback (/signin-discord) would see the frontend's http and send
        // Discord a redirect_uri other than the https one the sign-in started with (invalid_grant).
        app.UseAuthentication();
        // A presented grif_ token that failed to authenticate: 401 everywhere, even an [AllowAnonymous] action, before
        // it could otherwise fall back to an anonymous 200 (#549)
        app.Use(AccessTokenAuthentication.RequireAValidToken);
        // A read-only access token's write: 403 saying why, before role checks give a less specific one (#549)
        app.Use(AccessTokenAuthentication.RefuseWritesFromReadOnlyTokens);
        app.UseAuthorization();
        // Per-endpoint limits ([EnableRateLimiting]): the browser's telemetry batches
        app.UseRateLimiter();

        app.MapAppHealthChecks();

        // The workers and the discord process answer their health endpoints only.
        if (role.ServesApi)
        {
            // A created or accepted answer's Location as its caller reaches it, under /api
            app.Use(ApiLocations.UsePublicPrefix);
            app.MapControllers();
            // The MCP server, for AI agents: access tokens only (GrifMcp)
            app.MapGrifMcp();

            // Hubs are not MVC, so CookieAntiforgeryFilter does not see them: refuse cookie sessions from other origins.
            app.Use(BrowserAuth.RefuseForeignHubRequests);
            // Hubs are the browser's own; an access token never opens one (#549)
            app.Use(AccessTokenAuthentication.RefuseHubConnections);

            // The site's live updates and who is on it, signed in or out (LiveHub)
            app.MapHub<LiveHub>(LiveHub.Path, options => { options.CloseOnAuthenticationExpiration = true; });
            // The site's chat, signed in or out: the Discord bot's, its replies streamed (GrifChat)
            app.MapHub<ChatHub>(ChatHub.Path, options => { options.CloseOnAuthenticationExpiration = true; });

            // The hubs' page (/signalr-dev), what /swagger is to the API: in every environment, to sysadmins only
            // (SignalRHubsPage). Its own hub connections negotiate first (ours skip it): with several API pods, as during a
            // rollout, one may land on a pod that doesn't know it; the page reconnects.
            app.Use(SignalRHubsPage.RequireSysadmin);
            app.UseSignalRHubSpecification();
            app.UseSignalRHubDevelopmentUI();

            app.MapGet("CommitHash", () => GitInfo.CommitShortHash).WithName("GetCommitHash").WithTags("Build");
            app.MapGet("CommitDate", () => GitInfo.CommitDate).WithName("GetCommitDate").WithTags("Build");
        }

        // A worker hands an API pod the backup a job made here, for a token only the app's pods can make (BackupDownloads)
        if (role.Kind == AppRoleKind.Worker)
            app.MapMethods(BackupDownloads.WorkerPath + "/{fileId}", ["GET", "HEAD"], BackupDownloadEndpoint.Serve);

        if (!discordOff && role.RunsDiscord)
        {
            app.AddModules(typeof(Program).Assembly);
        }
    }
}
