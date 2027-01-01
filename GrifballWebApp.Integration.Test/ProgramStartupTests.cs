using DiscordInterface.Generated;
using GrifballWebApp.Infrastructure.DatabaseBackup;
using GrifballWebApp.Server.Excel;
using GrifballWebApp.Server.Hosting;
using GrifballWebApp.Server.Matchmaking;
using GrifballWebApp.Server.Preview;
using GrifballWebApp.Server.Teams;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NetCord.Gateway;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using NetCord.Services.ComponentInteractions;
using NSubstitute;
using Surprenant.Grunt.Core;
using Surprenant.Grunt.Core.Storage;
using Surprenant.Grunt.Gateway.Client;
using System.Net;
using System.Net.Http.Json;
using ServerProgram = GrifballWebApp.Server.Program;
using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Application.Notifications;
using GrifballWebApp.Infrastructure.Events;
using GrifballWebApp.Infrastructure.Jobs;
using GrifballWebApp.Infrastructure.Matchmaking;
using GrifballWebApp.Infrastructure.Outbox;
using GrifballWebApp.Infrastructure.Preview;
using GrifballWebApp.Historical.Worker;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// Runs the real <see cref="ServerProgram"/> startup (service registration, migrations, middleware, endpoint mapping)
/// against the shared test database server (SQL Server or PostgreSQL, <see cref="TestDatabase.Provider"/>), once in preview mode and once in normal mode.
/// Non-parallelizable because Program.Main swaps the static Serilog logger.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ProgramStartupTests
{
    // Shaped like a bot token (base64 snowflake . timestamp . hmac) so NetCord can parse it; never sent anywhere.
    private const string DummyBotToken = "MTIzNDU2Nzg5MDEyMzQ1Njc4.GAAAAA.dummy-token-that-is-never-sent-anywhere";

    private static readonly string[] DiscordModuleNames =
    [
        "GrifballWebApp.Server.Commands.AdminCommands",
        "GrifballWebApp.Server.Commands.DraftCommands",
        "GrifballWebApp.Server.Commands.DraftBidButtonInteractions",
        "GrifballWebApp.Server.Commands.DraftBidModalInteractions",
        "GrifballWebApp.Server.Commands.DraftCaptainAutocomplete",
        "GrifballWebApp.Server.Commands.DraftPlayerAutocomplete",
        "GrifballWebApp.Server.Commands.VoiceCommands",
        "GrifballWebApp.Server.Commands.VoteCommands",
        "GrifballWebApp.Server.Commands.AdminCommands+Awards",
        "GrifballWebApp.Server.Commands.AdminCommands+Bracket",
        "GrifballWebApp.Server.Commands.AdminCommands+Claims",
        "GrifballWebApp.Server.Commands.AdminCommands+Draft",
        "GrifballWebApp.Server.Commands.AdminCommands+Halo",
        "GrifballWebApp.Server.Commands.AdminCommands+Jobs",
        "GrifballWebApp.Server.Commands.AdminCommands+Signup",
        "GrifballWebApp.Server.Commands.AdminCommands+LateLeague",
        "GrifballWebApp.Server.Commands.AdminCommands+LowPriority",
        "GrifballWebApp.Server.Commands.AdminCommands+Match",
        "GrifballWebApp.Server.Commands.AdminCommands+Rating",
        "GrifballWebApp.Server.Commands.AdminCommands+Roster",
        "GrifballWebApp.Server.Commands.AdminCommands+Rules",
        "GrifballWebApp.Server.Commands.AdminCommands+Schedule",
        "GrifballWebApp.Server.Commands.AdminCommands+Season",
        "GrifballWebApp.Server.Commands.AdminCommands+Strike",
        "GrifballWebApp.Server.Commands.AdminButtonInteractions",
        "GrifballWebApp.Server.Commands.AdminModalInteractions",
        "GrifballWebApp.Server.Commands.CommandViewButtonInteractions",
        "GrifballWebApp.Server.Commands.CommandViewStringMenuInteractions",
        "GrifballWebApp.Server.Commands.AvailabilityCommands",
        "GrifballWebApp.Server.Commands.AwardCandidateAutocomplete",
        "GrifballWebApp.Server.Commands.BrowseCommands",
        "GrifballWebApp.Server.Commands.HelpCommands",
        "GrifballWebApp.Server.Commands.LateLeagueCommands",
        "GrifballWebApp.Server.Commands.LateLeagueEventAutocomplete",
        "GrifballWebApp.Server.Commands.LeaderboardCommands",
        "GrifballWebApp.Server.Commands.MatchCommands",
        "GrifballWebApp.Server.Commands.MatchModalInteractions",
        "GrifballWebApp.Server.Commands.MeCommands",
        "GrifballWebApp.Server.Commands.PlayerAutocomplete",
        "GrifballWebApp.Server.Commands.PlayerCommands",
        "GrifballWebApp.Server.Commands.QueueCommands",
        "GrifballWebApp.Server.Commands.RegionAutocomplete",
        "GrifballWebApp.Server.Commands.RegionModalInteractions",
        "GrifballWebApp.Server.Commands.RescheduleMatchAutocomplete",
        "GrifballWebApp.Server.Commands.RescheduleModalInteractions",
        "GrifballWebApp.Server.Commands.RescheduleCommands",
        "GrifballWebApp.Server.Commands.RescheduleTimeAutocomplete",
        "GrifballWebApp.Server.Commands.TradeCommands",
        "GrifballWebApp.Server.Commands.TradeButtonInteractions",
        "GrifballWebApp.Server.Commands.TradeModalInteractions",
        "GrifballWebApp.Server.Commands.OwnTradePlayerAutocomplete",
        "GrifballWebApp.Server.Commands.OtherTradePlayerAutocomplete",
        "GrifballWebApp.Server.Commands.SeasonAutocomplete",
        "GrifballWebApp.Server.Commands.SeasonCommands",
        "GrifballWebApp.Server.Commands.SeasonMatchAutocomplete",
        "GrifballWebApp.Server.Commands.SignupCommands",
        "GrifballWebApp.Server.Commands.StaffSeasonAutocomplete",
        "GrifballWebApp.Server.Commands.StaffSeasonMatchAutocomplete",
        "GrifballWebApp.Server.Commands.StaffLateLeagueMatchAutocomplete",
        "GrifballWebApp.Server.Commands.TeamAutocomplete",
        "GrifballWebApp.Server.Commands.TeamCommands",
        "GrifballWebApp.Server.Commands.UserCommandModals",
        "GrifballWebApp.Server.Commands.UserCommands",
        "GrifballWebApp.Server.ChatConfirmButtonInteractions",
        "GrifballWebApp.Server.ChatFormButtonInteractions",
        "GrifballWebApp.Server.ChatFormModalInteractions",
        "GrifballWebApp.Server.DiscordCommands",
        "GrifballWebApp.Server.GamertagAutocomplete",
        "GrifballWebApp.Server.Matchmaking.ButtonInteractions",
        "GrifballWebApp.Server.Matchmaking.StringMenuInteractions",
        "GrifballWebApp.Server.Signups.ButtonInteractions",
        "GrifballWebApp.Server.Signups.ModalInteractions",
        "GrifballWebApp.Server.Teams.StringMenuInteractions",
    ];


    private string _connectionString = null!;

    [SetUp]
    public void SetUp()
    {
        // Program.cs creates it (CreateDatabase).
        _connectionString = TestDatabase.ConnectionString(SetUpFixture.DatabaseContainer, $"StartupDb_{Guid.NewGuid():N}");
    }

    [TearDown]
    public async Task TearDown()
    {
        // The startup that fails stops before creating it.
        await TestDatabase.DropDatabase(_connectionString, ifExists: true);
    }

    private sealed class StartupFactory(Dictionary<string, string?> settings, bool removeDiscordHostedServices,
        Action<IServiceCollection>? configureServices = null)
        : WebApplicationFactory<ServerProgram>
    {
        /// <summary>Every IHostedService registration Program.cs made, captured before any are removed.</summary>
        public List<ServiceDescriptor> HostedServices { get; } = [];

        /// <summary>Whether Program.cs registered NetCord's <see cref="GatewayClient"/>.</summary>
        public bool GatewayClientRegistered { get; private set; }

        /// <summary>
        /// Not Development (WebApplicationFactory's default), where the host also loads the server's user secrets, so a
        /// developer's own settings (Preview, Discord, Halo, Google keys) would reach these tests.
        /// </summary>
        public const string EnvironmentName = "Testing";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(EnvironmentName);
            // Development's container checks, kept outside it: a registration that cannot be built fails startup.
            builder.UseDefaultServiceProvider(options =>
            {
                options.ValidateScopes = true;
                options.ValidateOnBuild = true;
            });

            // UseSetting values reach WebApplication.CreateBuilder as command-line args, so Program.cs sees them
            // before it reads Preview:Enabled.
            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);

            builder.ConfigureTestServices(services =>
            {
                HostedServices.AddRange(services.Where(d => d.ServiceType == typeof(IHostedService)));
                GatewayClientRegistered = services.Any(d => d.ServiceType == typeof(GatewayClient));

                if (removeDiscordHostedServices)
                {
                    // Keep the registrations Program.cs made but never start anything that talks to Discord.
                    foreach (var descriptor in services.Where(IsDiscordOrBackgroundService).ToList())
                        services.Remove(descriptor);
                }

                configureServices?.Invoke(services);
            });
        }
    }

    private static Type? ImplementationOf(ServiceDescriptor descriptor)
        => descriptor.ImplementationType
           ?? descriptor.ImplementationInstance?.GetType()
           ?? descriptor.ImplementationFactory?.Method.DeclaringType;

    private static bool IsNetCord(ServiceDescriptor descriptor)
        => ImplementationOf(descriptor)?.Assembly.GetName().Name?.StartsWith("NetCord") is true;

    private static bool IsDiscordOrBackgroundService(ServiceDescriptor descriptor)
        => descriptor.ServiceType == typeof(IHostedService)
           && (IsNetCord(descriptor)
               // The scheduler (and its seeder): it would run the recurring jobs, Discord's among them
               || ImplementationOf(descriptor) == typeof(Quartz.QuartzHostedService)
               || ImplementationOf(descriptor) == typeof(RecurringJobSeeder));

    /// <summary>Whether the matchmaking and season announcement jobs are on (have a trigger, in the worker).</summary>
    private static (bool Matchmaking, bool Events) DiscordJobsEnabled(IServiceProvider services)
    {
        var jobs = services.GetRequiredService<RecurringJobs>();
        return (jobs.Find(MatchmakingQueueJob.Key)!.Enabled, jobs.Find(SeasonEventsJob.Key)!.Enabled);
    }

    private Dictionary<string, string?> CommonSettings() => new()
    {
        ["Database:Provider"] = TestDatabase.Provider.ToString(),
        ["ConnectionStrings:GrifballWebApp"] = _connectionString,
        ["ApplyMigrations"] = "true",
        ["CreateDatabase"] = "true",
    };

    /// <summary>Normal mode, with Discord configured but never contacted (DisableGlobally, hosted services removed).</summary>
    private Dictionary<string, string?> NormalModeSettings()
    {
        var settings = CommonSettings();
        settings["Discord:ClientId"] = "123456789012345678";
        settings["Discord:ClientSecret"] = "dummy-client-secret";
        settings["Discord:Token"] = DummyBotToken;
        settings["Discord:DraftChannel"] = "1";
        // QueueService (UpdateDisplayHandler's) refuses to be built without it.
        settings["Discord:QueueChannel"] = "2";
        settings["Discord:DisableGlobally"] = "true";
        return settings;
    }

    /// <summary>Every concrete notification handler in the server, with the handler interface it implements.</summary>
    private static List<(Type Handler, Type Service)> NotificationHandlers()
        => typeof(ServerProgram).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false, IsGenericTypeDefinition: false })
            .SelectMany(t => t.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(INotificationHandler<>))
                .Select(i => (t, i)))
            .ToList();

    private static void AssertControllersResolve(IServiceProvider services)
    {
        var feature = new ControllerFeature();
        services.GetRequiredService<ApplicationPartManager>().PopulateFeature(feature);
        Assert.That(feature.Controllers, Is.Not.Empty);

        using var scope = services.CreateScope();
        using (Assert.EnterMultipleScope())
        {
            foreach (var controller in feature.Controllers.Select(c => c.AsType()))
            {
                if (controller == typeof(ExcelController))
                {
                    // ExcelService loads a Google service-account key file in its constructor; no test (or preview)
                    // environment has one, so this controller fails per request rather than at startup.
                    Assert.That(() => ActivatorUtilities.CreateInstance(scope.ServiceProvider, controller),
                        Throws.Exception.With.Message.EqualTo("Missing GoogleSheets:Key"));
                    continue;
                }

                Assert.DoesNotThrow(() => ActivatorUtilities.CreateInstance(scope.ServiceProvider, controller),
                    $"{controller.FullName} could not be constructed from the container");
            }
        }
    }

    private const string SmokePassword = "Smoke-Test-Password-1";

    private static async Task AssertLogin(HttpClient client, string userName, HttpStatusCode expected)
    {
        using var response = await client.PostAsJsonAsync("/identity/login", new { Username = userName, Password = SmokePassword });
        Assert.That(response.StatusCode, Is.EqualTo(expected), $"login as {userName}");
    }

    private static async Task AssertOk(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"GET {path}");
    }

    [Test]
    public async Task PreviewMode_Should_StartWithoutDiscordHaloOrGoogleConfig()
    {
        var settings = CommonSettings();
        settings[PreviewMode.ConfigurationKey] = "true";
        settings[PreviewSmokeUsers.PasswordKey] = SmokePassword;

        await using var factory = new StartupFactory(settings, removeDiscordHostedServices: false);
        using var client = factory.CreateClient();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(factory.GatewayClientRegistered, Is.False, "Discord gateway must not be registered in preview mode");
            Assert.That(factory.HostedServices.Where(IsNetCord), Is.Empty, "NetCord hosted services must not be registered in preview mode");
            Assert.That(DiscordJobsEnabled(factory.Services), Is.EqualTo((false, false)), "The Discord jobs are off");
            Assert.That(factory.Services.GetServices<IHostedService>().Select(s => s.GetType().Assembly.GetName().Name),
                Has.None.StartsWith("NetCord"));
        }

        var options = factory.Services.GetRequiredService<IOptions<GrifballWebApp.Application.Discord.DiscordOptions>>().Value;
        Assert.That(options.DisableGlobally, Is.True);

        var schemes = await factory.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();
        Assert.That(schemes.Select(s => s.Name), Has.None.EqualTo("Discord"));

        AssertControllersResolve(factory.Services);

        var discord = factory.Services.GetRequiredService<IDiscordRestClient>();
        var ex = await Assert.ThrowsAsync<PreviewDiscordDisabledException>(()
            => discord.SendMessageAsync(1234, new MessageProperties { Content = "hello" }));
        Assert.That(ex!.Message, Does.StartWith("Discord is disabled in preview mode"));

        await AssertOk(client, "/CommitHash");
        await AssertOk(client, "/CommitDate");
        await AssertOk(client, "/events");
        await AssertOk(client, "/seasons");

        // The smoke-test accounts were made at startup and can sign in.
        foreach (var userName in PreviewSmokeUsers.UserNames)
            await AssertLogin(client, userName, HttpStatusCode.OK);
    }

    [Test]
    public async Task NormalMode_Should_RegisterDiscordGatewayOAuthAndBackgroundServices()
    {
        var settings = CommonSettings();
        settings["Discord:ClientId"] = "123456789012345678";
        settings["Discord:ClientSecret"] = "dummy-client-secret";
        settings["Discord:Token"] = DummyBotToken;
        settings["Discord:DraftChannel"] = "1";
        settings["Discord:DisableGlobally"] = "true";
        // Ignored outside preview mode.
        settings[PreviewSmokeUsers.PasswordKey] = SmokePassword;

        await using var factory = new StartupFactory(settings, removeDiscordHostedServices: true);
        using var client = factory.CreateClient();

        var hostedTypes = factory.HostedServices.Select(ImplementationOf).ToList();
        await TestContext.Out.WriteLineAsync("Hosted services: " + string.Join(", ", hostedTypes.Select(t => t?.FullName)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(factory.GatewayClientRegistered, Is.True, "Discord gateway must be registered in normal mode");
            Assert.That(factory.HostedServices.Where(IsNetCord), Is.Not.Empty, "NetCord hosted services must be registered in normal mode");
            Assert.That(hostedTypes, Does.Contain(typeof(Quartz.QuartzHostedService)));
            Assert.That(DiscordJobsEnabled(factory.Services), Is.EqualTo((true, true)), "The Discord jobs are on");
            Assert.That(hostedTypes, Does.Contain(typeof(OutboxDispatcher)));
            // They were removed before start, so nothing connected to Discord.
            Assert.That(factory.Services.GetServices<IHostedService>().Select(s => s.GetType().Assembly.GetName().Name),
                Has.None.StartsWith("NetCord"));
        }

        var options = factory.Services.GetRequiredService<IOptions<GrifballWebApp.Application.Discord.DiscordOptions>>().Value;
        var jsonFiles = ((IConfigurationRoot)factory.Services.GetRequiredService<IConfiguration>()).Providers
            .OfType<JsonConfigurationProvider>().Select(p => p.Source.Path);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.Token, Is.EqualTo(DummyBotToken));
            // Outside Development, so the host never loaded the developer's user secrets.
            Assert.That(factory.Services.GetRequiredService<IHostEnvironment>().EnvironmentName, Is.EqualTo(StartupFactory.EnvironmentName));
            Assert.That(jsonFiles, Has.None.EqualTo("secrets.json"));
        }

        var schemes = await factory.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();
        Assert.That(schemes.Select(s => s.Name), Does.Contain("Discord"));

        // Normal mode gets its RestClient from the gateway registration, not the preview stand-in.
        var rest = factory.Services.GetRequiredService<RestClient>();
        Assert.That(rest.Token, Is.Not.Null);

        // Halo Infinite goes through the gateway by default, and nothing of the app's own sign-in is registered.
        using (Assert.EnterMultipleScope())
        {
            Assert.That(factory.Services.GetRequiredService<HaloInfiniteSettings>().Mode, Is.EqualTo(HaloInfiniteMode.Gateway));
            Assert.That(factory.Services.GetRequiredService<IHaloInfiniteClient>(), Is.TypeOf<HaloGatewayClient>());
            Assert.That(factory.Services.GetService<IHaloInfiniteClientFactory>(), Is.Null);
            Assert.That(factory.Services.GetService<IAccountAuthorization>(), Is.Null);
            Assert.That(factory.Services.GetRequiredService<HaloInfiniteHealthCheck>().ViaGateway, Is.True);
            Assert.That(factory.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.Select(r => r.Name),
                Does.Contain("halo_infinite"));
        }

        AssertControllersResolve(factory.Services);

        await AssertOk(client, "/CommitHash");
        await AssertOk(client, "/events");
        await AssertLogin(client, PreviewSmokeUsers.UserNames[0], HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task NormalMode_DiscordCallback_Should_SeeTheForwardedSchemeAndHost()
    {
        // Behind the frontend: the backend is reached over http from the cluster, the visitor came over https.
        // The callback builds its redirect_uri from the request, so it must see https like the sign-in did.
        var settings = CommonSettings();
        settings["Discord:ClientId"] = "123456789012345678";
        settings["Discord:ClientSecret"] = "dummy-client-secret";
        settings["Discord:Token"] = DummyBotToken;
        settings["Discord:DraftChannel"] = "1";
        settings["Discord:DisableGlobally"] = "true";
        settings["ForwardedHeaders:ForwardedForHeaderName"] = "X-Real-IP";
        settings["ForwardedHeaders:KnownIPNetworks:0"] = "10.42.0.0/16";

        string? seen = null;
        await using var factory = new StartupFactory(settings, removeDiscordHostedServices: true, services =>
        {
            // The test server has no client address: give it the frontend pod's, a known proxy.
            services.AddSingleton<IStartupFilter>(new FromAddress(IPAddress.Parse("10.42.3.239")));
            // The bogus state fails the callback; note what the handler saw instead of throwing.
            services.PostConfigure<AspNet.Security.OAuth.Discord.DiscordAuthenticationOptions>("Discord", options =>
                options.Events.OnRemoteFailure = context =>
                {
                    seen = $"{context.Request.Scheme}://{context.Request.Host}";
                    context.HandleResponse();
                    return Task.CompletedTask;
                });
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var request = new HttpRequestMessage(HttpMethod.Get, "/signin-discord?code=some-code&state=not-a-state");
        request.Headers.Add("X-Forwarded-Proto", "https");
        request.Headers.Add("X-Forwarded-Host", "grifball.example");
        request.Headers.Add("X-Real-IP", "203.0.113.9");
        using var response = await client.SendAsync(request);

        Assert.That(seen, Is.EqualTo("https://grifball.example"));
    }

    private sealed class FromAddress(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    [Test]
    public async Task NormalMode_Should_RegisterEveryNotificationHandler()
    {
        // Program.cs registers the handlers by scanning its assembly (AddNotifications); every other test replaces
        // IPublisher with a substitute, so this is what checks they are all found and can be built from the container.
        await using var factory = new StartupFactory(NormalModeSettings(), removeDiscordHostedServices: true);
        using var client = factory.CreateClient();

        var handlers = NotificationHandlers();
        Assert.That(handlers.Select(h => h.Handler), Does.Contain(typeof(UpdateDisplayHandler)));

        using var scope = factory.Services.CreateScope();
        using (Assert.EnterMultipleScope())
        {
            foreach (var (handler, service) in handlers)
            {
                var resolved = scope.ServiceProvider.GetServices(service).Select(h => h!.GetType());
                Assert.That(resolved, Does.Contain(handler),
                    $"{handler.Name} is not registered for {service.GenericTypeArguments[0].Name}");
            }
        }
    }

    /// <summary>Every NetCord module and autocomplete provider in the server, which NetCord builds per interaction from the container.</summary>
    private static List<Type> DiscordModules()
        => typeof(ServerProgram).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false, IsGenericTypeDefinition: false })
            .Where(t => IsSubclassOfGeneric(t, typeof(ComponentInteractionModule<>))
                || IsSubclassOfGeneric(t, typeof(ApplicationCommandModule<>))
                || t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAutocompleteProvider<>)))
            .ToList();

    private static bool IsSubclassOfGeneric(Type type, Type genericBase)
    {
        for (var t = type.BaseType; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == genericBase)
                return true;
        return false;
    }

    [Test]
    public async Task NormalMode_Should_ConstructEveryDiscordModule()
    {
        // NetCord builds each module from the interaction's DI scope, so a dependency that isn't registered only fails when
        // someone uses the command or clicks the button. The unit tests build the handlers by hand and can't catch it.
        var settings = NormalModeSettings();
        // UrlService (the signup button's) refuses to be built without it.
        settings["BaseUrl"] = "https://grif.test";
        await using var factory = new StartupFactory(settings, removeDiscordHostedServices: true);
        using var client = factory.CreateClient();

        var modules = DiscordModules();
        Assert.That(modules.Select(m => m.FullName), Is.EquivalentTo(DiscordModuleNames));

        using var scope = factory.Services.CreateScope();
        using (Assert.EnterMultipleScope())
        {
            foreach (var module in modules)
                Assert.DoesNotThrow(() => ActivatorUtilities.CreateInstance(scope.ServiceProvider, module),
                    $"{module.FullName} could not be constructed from the container");
        }
    }

    [Test]
    public async Task NormalMode_Should_AuditScopedAndFactoryContexts_WithOneInterceptorEach()
    {
        // The scoped context gets its AuditInterceptor from DI, the factory's contexts from GrifballContextFactory: neither may get both
        await using var factory = new StartupFactory(NormalModeSettings(), removeDiscordHostedServices: true);
        using var client = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        var scoped = scope.ServiceProvider.GetRequiredService<GrifballWebApp.Infrastructure.GrifballContext>();
        using var fromFactory = factory.Services.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<GrifballWebApp.Infrastructure.GrifballContext>>().CreateDbContext();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(scoped.Interceptors().OfType<GrifballWebApp.Domain.Shared.AuditInterceptor>().Count(), Is.EqualTo(1));
            Assert.That(fromFactory.Interceptors().OfType<GrifballWebApp.Domain.Shared.AuditInterceptor>().Count(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task PreviewModeWithBotToken_Should_RunDiscordAsInNormalMode()
    {
        // A preview holding a preview slot: that slot's bot and server, Halo Infinite through the gateway, still no Google.
        var settings = CommonSettings();
        settings[PreviewMode.ConfigurationKey] = "true";
        settings["Discord:ClientId"] = "123456789012345678";
        settings["Discord:ClientSecret"] = "dummy-client-secret";
        settings["Discord:Token"] = DummyBotToken;
        settings["Discord:DraftChannel"] = "1";
        settings["Discord:DisableGlobally"] = "false";

        await using var factory = new StartupFactory(settings, removeDiscordHostedServices: true);
        using var client = factory.CreateClient();

        var hostedTypes = factory.HostedServices.Select(ImplementationOf).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(factory.GatewayClientRegistered, Is.True, "Discord gateway must be registered in a preview with a bot token");
            Assert.That(factory.HostedServices.Where(IsNetCord), Is.Not.Empty);
            Assert.That(hostedTypes, Does.Contain(typeof(Quartz.QuartzHostedService)));
            Assert.That(DiscordJobsEnabled(factory.Services), Is.EqualTo((true, true)), "The Discord jobs are on");
        }

        // Not the preview stand-in: options are validated as in normal mode and DisableGlobally isn't forced.
        var options = factory.Services.GetRequiredService<IOptions<GrifballWebApp.Application.Discord.DiscordOptions>>().Value;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.DisableGlobally, Is.False);
            Assert.That(factory.Services.GetRequiredService<RestClient>().Token, Is.Not.Null);
        }

        var schemes = await factory.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();
        Assert.That(schemes.Select(s => s.Name), Does.Contain("Discord"));

        var checks = factory.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.Select(r => r.Name);
        // Previews run in Gateway mode like every environment, so the Halo check is on.
        Assert.That(checks, Does.Contain("discord").And.Contain("halo_infinite"));

        AssertControllersResolve(factory.Services);

        await AssertOk(client, "/CommitHash");
        await AssertOk(client, "/events");
    }

    [Test]
    public async Task DirectMode_Should_SignInToHaloItself()
    {
        // HaloInfinite:Mode Direct: the app's own Microsoft app and tokens, as before the gateway.
        var settings = NormalModeSettings();
        settings[HaloInfiniteSettings.ModeKey] = "direct";

        await using var factory = new StartupFactory(settings, removeDiscordHostedServices: true);
        using var client = factory.CreateClient();

        var services = factory.Services;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(services.GetRequiredService<HaloInfiniteSettings>().Mode, Is.EqualTo(HaloInfiniteMode.Direct));
            // Every call goes through the factory, which signs in and proxies it.
            Assert.That(services.GetRequiredService<IHaloInfiniteClient>(), Is.SameAs(services.GetRequiredService<IHaloInfiniteClientFactory>()));
            Assert.That(services.GetRequiredService<IHaloInfiniteClientFactory>(), Is.TypeOf<HaloInfiniteClientFactory>());
            Assert.That(services.GetService<IAccountAuthorization>(), Is.Not.Null);
            Assert.That(services.GetService<HaloGatewayClient>(), Is.Null);
            Assert.That(services.GetRequiredService<HaloInfiniteHealthCheck>().ViaGateway, Is.False);
            Assert.That(services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.Select(r => r.Name),
                Does.Contain("halo_infinite"));
        }

        AssertControllersResolve(services);
        await AssertOk(client, "/CommitHash");
    }

    [TestCase("false", "true", "ApplyMigrations is false")]
    [TestCase("true", "false", "CreateDatabase is false")]
    public async Task Startup_Should_Fail_When_TheDatabaseIsMissing_AndCreatingItIsntAllowed(string applyMigrations, string createDatabase, string message)
    {
        var settings = CommonSettings();
        settings["ApplyMigrations"] = applyMigrations;
        settings["CreateDatabase"] = createDatabase;
        var args = settings.Select(kv => $"--{kv.Key}={kv.Value}").Append("--urls=http://127.0.0.1:0").ToArray();

        // The database (SetUp's name) was never made: startup refuses rather than making it
        var ex = await Assert.ThrowsAsync<Exception>(() => ServerProgram.Run(args));
        Assert.That(ex!.Message, Does.Contain(message));
    }

    [Test]
    public async Task Startup_Should_Fail_When_HaloModeIsUnknown()
    {
        var args = CommonSettings()
            .Append(new KeyValuePair<string, string?>(HaloInfiniteSettings.ModeKey, "Sideways"))
            .Select(kv => $"--{kv.Key}={kv.Value}")
            .Append("--urls=http://127.0.0.1:0")
            .ToArray();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => ServerProgram.Run(args));
        Assert.That(ex!.Message, Does.Contain(HaloInfiniteSettings.ModeKey).And.Contain("Sideways"));
    }

    [Test]
    public async Task PreviewModeWithBotToken_Should_FailStartup_When_DiscordSettingsAreMissing()
    {
        // A bot token turns Discord on in a preview, so the rest of the Discord settings are required as in normal mode.
        var settings = CommonSettings();
        settings[PreviewMode.ConfigurationKey] = "true";
        settings["Discord:Token"] = DummyBotToken;
        var args = settings
            .Select(kv => $"--{kv.Key}={kv.Value}")
            .Append("--urls=http://127.0.0.1:0")
            .ToArray();

        var ex = await Assert.ThrowsAsync<ArgumentException>(() => ServerProgram.Run(args));
        Assert.That(ex!.Message, Is.EqualTo("ClientId is required, ClientSecret is required, DraftChannel is required"));
    }

    [Test]
    public async Task NormalMode_Should_FailStartup_When_DiscordSettingsAreMissing()
    {
        // Preview off and only a bot token (NetCord needs one to build the gateway client): DiscordOptions validation
        // must stop the host before it starts serving.
        var settings = CommonSettings();
        settings["Discord:Token"] = DummyBotToken;
        var args = settings
            .Select(kv => $"--{kv.Key}={kv.Value}")
            .Append("--urls=http://127.0.0.1:0")
            .ToArray();

        var ex = await Assert.ThrowsAsync<ArgumentException>(() => ServerProgram.Run(args));
        Assert.That(ex!.Message, Is.EqualTo("ClientId is required, ClientSecret is required, DraftChannel is required"));
    }

    [Test]
    public async Task ApiRole_Should_ServeTheApiAndHub_WithoutTheGatewayOrBackgroundServices()
    {
        var settings = NormalModeSettings();
        settings[AppRole.ConfigurationKey] = "api";
        // Scaled out, with the backplane (nothing listens there: it connects in the background).
        settings["ConnectionStrings:Redis"] = "127.0.0.1:9";
        // The scratch server started on demand: registered, never started here (it needs the pod's ServiceAccount).
        settings[ScratchStopJobRegistration.DeploymentKey] = "grif-backup-scratch";

        // Nothing removed: the API role must not start anything that talks to Discord on its own.
        // Its in-cluster scaler reads the pod's ServiceAccount, which a test has none of: a stand-in for the controllers,
        // once it's recorded whether Program.cs registered one.
        var scratchScalerRegistered = false;
        await using var factory = new StartupFactory(settings, removeDiscordHostedServices: false, services =>
        {
            scratchScalerRegistered = services.Any(d => d.ServiceType == typeof(IScratchScaler));
            services.AddSingleton(Substitute.For<IScratchScaler>());
        });
        using var client = factory.CreateClient();

        var hostedTypes = factory.HostedServices.Select(ImplementationOf).ToList();
        await TestContext.Out.WriteLineAsync("Hosted services: " + string.Join(", ", hostedTypes.Select(t => t?.FullName)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(factory.Services.GetRequiredService<AppRole>().Kind, Is.EqualTo(AppRoleKind.Api));
            Assert.That(scratchScalerRegistered, Is.True, "Program.cs registers the scratch scaler");
            Assert.That(hostedTypes, Does.Contain(typeof(ScratchScaleDown)));
            Assert.That(hostedTypes, Does.Contain(typeof(GrifballWebApp.Server.SignalR.HubSessionSweep)).And.Contain(typeof(GrifballWebApp.Server.SignalR.HubUserSessionsListener)), "the hubs' pods");
            Assert.That(factory.Services.GetServices<GrifballWebApp.Application.Identity.IUserSessions>().Count(), Is.EqualTo(1), "registered once");
            Assert.That(factory.GatewayClientRegistered, Is.False, "No Discord gateway in the API role");
            using var scope = factory.Services.CreateScope();
            Assert.That(scope.ServiceProvider.GetRequiredService<GrifballWebApp.Application.Tools.ISlashCommandCatalog>(), Is.TypeOf<GrifballWebApp.Application.Tools.NoSlashCommands>());
            Assert.That(scope.ServiceProvider.GetRequiredService<GrifballWebApp.Application.Profile.IDiscordGamertagSetter>(), Is.TypeOf<DiscordSetGamertag>(), "It needs no gateway, so every role has the real one");
            Assert.That(factory.HostedServices.Where(IsNetCord), Is.Empty);
            foreach (var workerOnly in AppRole.WorkerHostedServices)
                Assert.That(hostedTypes, Does.Not.Contain(workerOnly));
            Assert.That(factory.Services.GetRequiredService<HubLifetimeManager<GrifballWebApp.Server.Live.LiveHub>>(),
                Is.InstanceOf<Microsoft.AspNetCore.SignalR.StackExchangeRedis.RedisHubLifetimeManager<GrifballWebApp.Server.Live.LiveHub>>());
            Assert.That(factory.Services.GetRequiredService<Microsoft.Extensions.Caching.Distributed.IDistributedCache>(),
                Is.InstanceOf<Microsoft.Extensions.Caching.StackExchangeRedis.RedisCache>(), "The leaderboards are cached in Redis, shared by every pod");
        }

        // It still sends Discord messages, with the bot's token, and signs people in with Discord.
        Assert.That(factory.Services.GetRequiredService<RestClient>().Token, Is.Not.Null);
        var schemes = await factory.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();
        Assert.That(schemes.Select(s => s.Name), Does.Contain("Discord"));
        var checks = factory.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.Select(r => r.Name);
        Assert.That(checks, Does.Not.Contain("discord").And.Contain("halo_infinite"));

        AssertControllersResolve(factory.Services);
        await AssertOk(client, "/CommitHash");
        await AssertOk(client, "/seasons");
        await AssertOk(client, "/health/live");
        using var hub = await client.PostAsync("/" + GrifballWebApp.Server.Live.LiveHub.Path + "/negotiate?negotiateVersion=1", null);
        Assert.That(hub.StatusCode, Is.EqualTo(HttpStatusCode.OK), "The hub is mapped");
        // The site's chat: open signed out too, its questions coming with their conversation
        using var chat = await client.PostAsync("/" + GrifballWebApp.Server.Chat.ChatHub.Path + "/negotiate?negotiateVersion=1", null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(chat.StatusCode, Is.EqualTo(HttpStatusCode.OK), "The chat's hub is mapped, for anyone");
            Assert.That(factory.Services.GetRequiredService<IOptions<HubOptions<GrifballWebApp.Server.Chat.ChatHub>>>().Value.MaximumReceiveMessageSize,
                Is.EqualTo(GrifballWebApp.Server.Chat.ChatHub.MaximumReceiveMessageSize));
            Assert.That(factory.Services.GetRequiredService<GrifballWebApp.Application.Identity.IUserSessions>(), Is.TypeOf<GrifballWebApp.Server.SignalR.HubUserSessions>(), "a change to a user ends their hub connections");
        }

        // Swagger outside Development, its "Try it out" calling the API under /api
        await AssertOk(client, "/swagger/index.html");
        using var openApi = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.That(openApi.StatusCode, Is.EqualTo(HttpStatusCode.OK), "The OpenAPI document is served");
        using var document = System.Text.Json.JsonDocument.Parse(await openApi.Content.ReadAsStringAsync());
        using (Assert.EnterMultipleScope())
        {
            // servers[0] is the request's own URL (the test client's base address), then OpenApi:Servers (appsettings.json).
            var servers = document.RootElement.GetProperty("servers").EnumerateArray().Select(s => s.GetProperty("url").GetString()).ToList();
            Assert.That(servers[0], Is.EqualTo("http://localhost/api"));
            Assert.That(servers, Does.Contain("https://grifball.xyz/api").And.Contain("https://grif-staging.grifball.xyz/api"));
            Assert.That(document.RootElement.GetProperty("paths").TryGetProperty("/seasons", out _), Is.True, "The controllers' routes");
            // The actions' XML doc <summary> (GenerateDocumentationFile, IncludeXmlComments) flows into the document.
            var seasonsGet = document.RootElement.GetProperty("paths").GetProperty("/seasons").GetProperty("get");
            Assert.That(seasonsGet.TryGetProperty("summary", out var summary) && !string.IsNullOrWhiteSpace(summary.GetString()), Is.True, "GET /seasons has a summary");
            // A DTO's <summary> (the Application's XML doc file) too, for the client generated from the document
            var name = document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("QuickSearchPlayerDto").GetProperty("properties").GetProperty("name");
            Assert.That(name.TryGetProperty("description", out var description) && !string.IsNullOrWhiteSpace(description.GetString()), Is.True, "QuickSearchPlayerDto.name has a description");
        }
    }

    /// <summary>
    /// The document asks for the Bearer token on operations that require sign-in only. A requirement naming a scheme the
    /// document doesn't define (the names are case-sensitive) is written as {}, and Swagger UI doesn't send the token.
    /// </summary>
    [Test]
    public async Task OpenApiDocument_Should_RequireTheBearerToken_OnlyWhereSignInIsRequired()
    {
        await using var factory = new StartupFactory(NormalModeSettings(), removeDiscordHostedServices: true);
        using var client = factory.CreateClient();

        using var document = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync("/swagger/v1/swagger.json"));
        var root = document.RootElement;
        var paths = root.GetProperty("paths");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(root.TryGetProperty("security", out _), Is.False, "No requirement on everything");
            Assert.That(paths.GetProperty("/identity/login").GetProperty("post").TryGetProperty("security", out _), Is.False, "[AllowAnonymous]");
            var required = paths.GetProperty("/identity/access-tokens").GetProperty("get").GetProperty("security")
                .EnumerateArray().SelectMany(r => r.EnumerateObject()).Select(p => p.Name);
            Assert.That(required.Single(), Is.EqualTo("Bearer"), "[Authorize] on the controller");
            Assert.That(root.GetProperty("components").GetProperty("securitySchemes").TryGetProperty("Bearer", out _), Is.True);
        }
    }

    /// <summary>
    /// The OpenAPI document equals the one the client is generated from (grifballwebapp.client/openapi.json), so a change
    /// to the API changes the client in the same PR. Its "servers" become the relative "/api" (OpenApiSnapshot.Normalize).
    /// To update the file, run this test with GRIF_UPDATE_OPENAPI=1, or take openapi.json from the failed run's test
    /// results, then regenerate the client (npm run generate:api).
    /// </summary>
    [Test]
    public async Task OpenApiDocument_Should_EqualTheOneTheClientIsGeneratedFrom()
    {
        await using var factory = new StartupFactory(NormalModeSettings(), removeDiscordHostedServices: true);
        using var client = factory.CreateClient();

        var served = OpenApiSnapshot.Normalize(await client.GetStringAsync("/swagger/v1/swagger.json"));
        var path = OpenApiSnapshot.CommittedPath();

        if (Environment.GetEnvironmentVariable("GRIF_UPDATE_OPENAPI") == "1")
            await File.WriteAllTextAsync(path, served);

        var committed = File.Exists(path) ? (await File.ReadAllTextAsync(path)).ReplaceLineEndings("\n") : "";
        if (committed != served)
        {
            var actual = Path.Combine(TestContext.CurrentContext.WorkDirectory, "openapi.json");
            await File.WriteAllTextAsync(actual, served);
            TestContext.AddTestAttachment(actual, "The document the server serves");
        }
        Assert.That(committed, Is.EqualTo(served),
            "grifballwebapp.client/openapi.json is not the document the server serves: update it and regenerate the client (this test's summary)");
    }

    [Test]
    public async Task WorkerRole_Should_RunTheBackgroundServices_WithoutTheGateway_AndAnswerOnlyHealth()
    {
        var settings = NormalModeSettings();
        settings[AppRole.ConfigurationKey] = "Worker";

        // Nothing removed but the scheduler: several workers may run, so none may log in to Discord on its own.
        await using var factory = new StartupFactory(settings, removeDiscordHostedServices: true);
        using var client = factory.CreateClient();

        var hostedTypes = factory.HostedServices.Select(ImplementationOf).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(factory.Services.GetRequiredService<AppRole>().Kind, Is.EqualTo(AppRoleKind.Worker));
            Assert.That(factory.GatewayClientRegistered, Is.False, "The Discord gateway is grif-discord's");
            Assert.That(factory.HostedServices.Where(IsNetCord), Is.Empty);
            foreach (var workerOnly in AppRole.WorkerHostedServices)
                Assert.That(hostedTypes, Does.Contain(workerOnly));
            Assert.That(hostedTypes, Does.Not.Contain(typeof(GrifballWebApp.Infrastructure.Historical.XuidLookupWorker)), "One per deployment: grif-discord's");
            // No hubs here: no connections to sweep or end, but its saves still end the API pods' (one IUserSessions)
            Assert.That(hostedTypes, Does.Not.Contain(typeof(GrifballWebApp.Server.SignalR.HubSessionSweep)).And.Not.Contain(typeof(GrifballWebApp.Server.SignalR.HubUserSessionsListener)));
            Assert.That(factory.Services.GetServices<GrifballWebApp.Application.Identity.IUserSessions>().Select(s => s.GetType()), Is.EqualTo(new[] { typeof(GrifballWebApp.Server.SignalR.HubUserSessions) }));
            // No ConnectionStrings:Redis: no backplane.
            Assert.That(factory.Services.GetRequiredService<HubLifetimeManager<GrifballWebApp.Server.Live.LiveHub>>(),
                Is.InstanceOf<DefaultHubLifetimeManager<GrifballWebApp.Server.Live.LiveHub>>());
            Assert.That(factory.Services.GetRequiredService<Microsoft.Extensions.Caching.Distributed.IDistributedCache>(),
                Is.InstanceOf<Microsoft.Extensions.Caching.Distributed.MemoryDistributedCache>(), "No Redis: the process's memory");
        }

        // Its jobs and outbox send Discord messages over REST, with the bot's token.
        Assert.That(factory.Services.GetRequiredService<RestClient>().Token, Is.Not.Null);
        var checks = factory.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.Select(r => r.Name);
        Assert.That(checks, Does.Not.Contain("discord"));

        await AssertOk(client, "/health/live");
        foreach (var path in new[] { "/CommitHash", "/seasons", "/swagger/v1/swagger.json" })
        {
            using var response = await client.GetAsync(path);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), $"GET {path}: no public API on the worker");
        }
        using var hub = await client.PostAsync("/" + GrifballWebApp.Server.Live.LiveHub.Path + "/negotiate?negotiateVersion=1", null);
        Assert.That(hub.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "No hub endpoint on the worker");
    }

    [Test]
    public async Task DiscordRole_Should_RunTheGatewayAndTheSingletons_NotTheJobs_AndAnswerOnlyHealth()
    {
        var settings = NormalModeSettings();
        settings[AppRole.ConfigurationKey] = "discord";

        Type? catalogImplementation = null;
        await using var factory = new StartupFactory(settings, removeDiscordHostedServices: true, services =>
            catalogImplementation = services.Last(d => d.ServiceType == typeof(GrifballWebApp.Application.Tools.ISlashCommandCatalog)).ImplementationType);
        using var client = factory.CreateClient();

        var hostedTypes = factory.HostedServices.Select(ImplementationOf).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(factory.Services.GetRequiredService<AppRole>().Kind, Is.EqualTo(AppRoleKind.Discord));
            Assert.That(factory.GatewayClientRegistered, Is.True);
            Assert.That(factory.HostedServices.Where(IsNetCord), Is.Not.Empty);
            foreach (var singleton in AppRole.DiscordHostedServices)
                Assert.That(hostedTypes, Does.Contain(singleton));
            Assert.That(hostedTypes, Does.Not.Contain(typeof(Quartz.QuartzHostedService)), "The jobs are the workers'");
            Assert.That(hostedTypes, Does.Not.Contain(typeof(RecurringJobSeeder)));
            Assert.That(hostedTypes, Does.Not.Contain(typeof(GrifballWebApp.Historical.Worker.HistoricalImportWorker)));
            Assert.That(catalogImplementation, Is.EqualTo(typeof(GrifballWebApp.Server.Commands.DiscordSlashCommandCatalog)), "The bot knows its commands");
        }

        var checks = factory.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.Select(r => r.Name);
        Assert.That(checks, Does.Contain("discord"));

        await AssertOk(client, "/health/live");
        foreach (var path in new[] { "/CommitHash", "/seasons", "/internal/backups/abc" })
        {
            using var response = await client.GetAsync(path);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), $"GET {path}: no API, and no backups, on grif-discord");
        }
    }

    [Test]
    public async Task UnknownRole_Should_FailStartup()
    {
        var settings = NormalModeSettings();
        settings[AppRole.ConfigurationKey] = "both";
        var args = settings
            .Select(kv => $"--{kv.Key}={kv.Value}")
            .Append("--urls=http://127.0.0.1:0")
            .ToArray();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => ServerProgram.Run(args));
        Assert.That(ex!.Message, Is.EqualTo("App:Role must be all, api, worker or discord, not 'both'"));
    }

    [TestCase("api")]
    [TestCase("worker")]
    [TestCase("discord")]
    public async Task SplitRole_InDirectMode_Should_FailStartup(string role)
    {
        // Several pods need the Halo gateway: in Direct mode the tokens are files in one pod's working directory.
        var settings = NormalModeSettings();
        settings[AppRole.ConfigurationKey] = role;
        settings[HaloInfiniteSettings.ModeKey] = "Direct";
        var args = settings
            .Select(kv => $"--{kv.Key}={kv.Value}")
            .Append("--urls=http://127.0.0.1:0")
            .ToArray();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => ServerProgram.Run(args));
        Assert.That(ex!.Message, Does.StartWith($"App:Role '{role}' runs the backend as several pods, which needs HaloInfinite:Mode Gateway"));
    }
}
