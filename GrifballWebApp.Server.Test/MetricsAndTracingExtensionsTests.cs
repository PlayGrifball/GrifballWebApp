using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using GrifballWebApp.Application.Chat;
using GrifballWebApp.Infrastructure.Redis;
using GrifballWebApp.Server.Telemetry;
using GrifballWebApp.Server.Voice;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using OpenTelemetry.Exporter;
using OpenTelemetry.Instrumentation.StackExchangeRedis;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using StackExchange.Redis;
using static GrifballWebApp.Server.Test.MetricsAndTracingExtensionsTestData;

namespace GrifballWebApp.Server.Test;

[TestFixture]
public class MetricsAndTracingExtensionsTests
{
    private static readonly string[] EfCoreAndHealthChecks = ["Microsoft.EntityFrameworkCore", "Microsoft.Extensions.Diagnostics.HealthChecks"];

    [Test]
    public void Providers_BuildWithoutAnOtlpEndpoint() => AssertProvidersBuild(null, null, false);

    [TestCase(OtlpWireProtocol.Grpc, OtlpExportProtocol.Grpc)]
    [TestCase(OtlpWireProtocol.HttpProtobuf, OtlpExportProtocol.HttpProtobuf)]
    public void ConfigureExporter_SetsEndpointAndProtocol(OtlpWireProtocol protocol, OtlpExportProtocol expected)
    {
        var exporter = new OtlpExporterOptions();
        var endpoint = new Uri("http://collector:4317");

        MetricsAndTracingExtensions.ConfigureExporter(exporter, endpoint, protocol);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exporter.Endpoint, Is.EqualTo(endpoint));
            Assert.That(exporter.Protocol, Is.EqualTo(expected));
        }
    }

    [Test]
    public async Task Redis_IsTraced_OnTheAppsConnection_OnceItIsMade()
    {
        var multiplexer = Substitute.For<IConnectionMultiplexer>();
        await using var redis = new AppRedis(_ => Task.FromResult(multiplexer));
        using var provider = Build(new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = null }, services => services.AddSingleton(redis));

        Assert.That(provider.GetService<TracerProvider>(), Is.Not.Null);
        multiplexer.DidNotReceiveWithAnyArgs().RegisterProfiler(default!);

        await redis.ConnectAsync();

        multiplexer.ReceivedWithAnyArgs(1).RegisterProfiler(default!);
    }

    [Test]
    public void Tracing_BuildsWithoutRedis()
    {
        using var provider = Build(new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = null });

        Assert.That(provider.GetService<TracerProvider>(), Is.Not.Null);
    }

    /// <summary>Every Halo call's pacer EVAL adds timing events (CreationToEnqueued, EnqueuedToSent, SentToResponse) to
    /// its Redis span; turned off so each span carries only its own attributes.</summary>
    [Test]
    public void RedisInstrumentation_DoesNotEnrichSpansWithTimingEvents()
    {
        using var provider = Build(new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = null });

        var options = provider.GetRequiredService<IOptions<StackExchangeRedisInstrumentationOptions>>().Value;

        Assert.That(options.EnrichActivityWithTimingEvents, Is.False);
    }

    [Test]
    public void SignalRServerSource_IsAspNetCores()
    {
        Assert.That(MetricsAndTracingExtensions.SignalRServerSource, Is.EqualTo("Microsoft.AspNetCore.SignalR.Server"));
    }

    [Test]
    public void TheChatsAndTheDiscordBotsSpans_AreTraced()
    {
        using var provider = Build(new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = null });
        Assert.That(provider.GetService<TracerProvider>(), Is.Not.Null);
        using var chat = new System.Diagnostics.ActivitySource(ChatModel.SourceName);
        using var discord = new System.Diagnostics.ActivitySource(MessageCreateHandler.ActivitySourceName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(chat.HasListeners(), Is.True);
            Assert.That(discord.HasListeners(), Is.True);
        }
    }

    [Test]
    public void TheVoiceBotsSpans_AreTraced_AndItsMetersExported()
    {
        using var provider = Build(new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = null });
        Assert.That(provider.GetService<TracerProvider>(), Is.Not.Null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(VoiceTelemetry.Source.HasListeners(), Is.True);
            Assert.That(MetricsAndTracingExtensions.AdditionalMeters, Does.Contain(VoiceTelemetry.SourceName));
        }
    }

    /// <summary>The chat's model calls: gen_ai.client.token.usage, gen_ai.client.operation.duration and the stream's chunk times.</summary>
    /// <summary>
    /// HybridCache publishes its counters only as EventCounters; the EventCounters instrumentation exports them as
    /// metrics (ec.Microsoft-Extensions-HybridCache.*), once a refresh (a second) has passed.
    /// </summary>
    [Test]
    public async Task HybridCachesCounters_AreExportedAsMetrics()
    {
        var prefix = $"ec.{MetricsAndTracingExtensions.HybridCacheEventSource}.";
        var published = new ConcurrentBag<string>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, _) =>
        {
            if (instrument.Name.StartsWith(prefix, StringComparison.Ordinal))
                published.Add(instrument.Name);
        };
        listener.Start();
        using var provider = Build(new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = null }, services => services.AddHybridCache());
        _ = provider.GetRequiredService<MeterProvider>();

        await provider.GetRequiredService<HybridCache>().GetOrCreateAsync("k", _ => ValueTask.FromResult(1));
        for (var tries = 0; tries < 100 && !published.Contains(prefix + "total-local-cache-misses"); tries++)
            await Task.Delay(100);

        Assert.That(published, Does.Contain(prefix + "total-local-cache-misses"));
    }

    [Test]
    public void AdditionalMeters_IncludeTheChats()
    {
        Assert.That(MetricsAndTracingExtensions.AdditionalMeters, Does.Contain(ChatModel.SourceName));
    }

    [Test]
    public void AdditionalMeters_IncludeEfCoreAndHealthChecks()
    {
        Assert.That(MetricsAndTracingExtensions.AdditionalMeters, Is.SupersetOf(EfCoreAndHealthChecks));
    }
}

/// <summary>MetricsAndTracingExtensionsTests' helpers, shared with its integration tests.</summary>
internal static class MetricsAndTracingExtensionsTestData
{
    internal static ServiceProvider Build(Dictionary<string, string?> values, Action<IServiceCollection>? more = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns("Production");
        environment.ApplicationName.Returns("GrifballWebApp.Server");

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(environment);
        services.AddSingleton<IConfiguration>(configuration);
        more?.Invoke(services);
        services.AddMetricsAndTracing(TelemetryOptions.FromConfiguration(configuration, environment), configuration);
        return services.BuildServiceProvider();
    }

    /// <summary>The meter and tracer providers build for this configuration (an endpoint here is exported to when they are
    /// disposed: GrifballWebApp.Integration.Test's MetricsAndTracingExportTests).</summary>
    internal static void AssertProvidersBuild(string? endpoint, string? protocol, bool console)
    {
        using var provider = Build(new()
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = endpoint,
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = protocol,
            ["OTEL_METRIC_EXPORT_INTERVAL"] = "1000",
            ["OTLP_CONSOLE_EXPORTER_ENABLED"] = console ? "true" : null,
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.GetService<MeterProvider>(), Is.Not.Null);
            Assert.That(provider.GetService<TracerProvider>(), Is.Not.Null);
        }
    }
}
