using GrifballWebApp.Server.Telemetry;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using System.Diagnostics;
using System.Net;
using System.Security.Claims;

namespace GrifballWebApp.Server.Test;

/// <summary>RequestTelemetryTests's unit tests: no database, host, file or network. Its other tests stay in
/// GrifballWebApp.Integration.Test.</summary>
[TestFixture]
[NonParallelizable] // The pipeline test points the static Log.Logger, which Serilog request logging writes to, at its sink.
public class RequestTelemetryUnitTests
{
    internal sealed class CollectingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];
        public void Emit(LogEvent logEvent)
        {
            lock (Events)
                Events.Add(logEvent);
        }
    }

    [Test]
    public void FormatTraceResponse_NoActivity_IsNull()
    {
        Assert.That(RequestTelemetryMiddleware.FormatTraceResponse(null), Is.Null);
    }

    [Test]
    public void FormatTraceResponse_HierarchicalActivity_IsNull()
    {
        using var activity = new Activity("legacy");
        activity.SetIdFormat(ActivityIdFormat.Hierarchical);
        activity.Start();
        Assert.That(RequestTelemetryMiddleware.FormatTraceResponse(activity), Is.Null);
    }

    [TestCase(false, "00")]
    [TestCase(true, "01")]
    public void FormatTraceResponse_W3C(bool recorded, string flags)
    {
        using var activity = new Activity("request");
        activity.SetIdFormat(ActivityIdFormat.W3C);
        activity.ActivityTraceFlags = recorded ? ActivityTraceFlags.Recorded : ActivityTraceFlags.None;
        activity.Start();

        Assert.That(RequestTelemetryMiddleware.FormatTraceResponse(activity),
            Is.EqualTo($"00-{activity.TraceId.ToHexString()}-{activity.SpanId.ToHexString()}-{flags}"));
    }

    [Test]
    public async Task Middleware_SetsTraceResponse_AndPushesClientIp()
    {
        using var activity = new Activity("request");
        activity.SetIdFormat(ActivityIdFormat.W3C);
        activity.Start();

        var sink = new CollectingSink();
        using var logger = new LoggerConfiguration().Enrich.FromLogContext().WriteTo.Sink(sink).CreateLogger();

        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.7");
        var called = false;
        var middleware = new RequestTelemetryMiddleware(_ =>
        {
            called = true;
            logger.Information("inside the request");
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(called, Is.True);
            Assert.That(context.Response.Headers[RequestTelemetryMiddleware.TraceResponseHeader].ToString(), Does.StartWith($"00-{activity.TraceId.ToHexString()}-"));
            Assert.That(sink.Events.Single().Properties[RequestTelemetryMiddleware.ClientIpProperty].ToString(), Is.EqualTo("\"203.0.113.7\""));
            // Serilog stamps the trace natively; this is what the OTLP sink sends as trace_id.
            Assert.That(sink.Events.Single().TraceId, Is.EqualTo(activity.TraceId));
        }
    }

    [Test]
    public async Task Middleware_WithoutActivity_SetsNoHeader()
    {
        var previous = Activity.Current;
        Activity.Current = null;
        try
        {
            var context = new DefaultHttpContext();
            await new RequestTelemetryMiddleware(_ => Task.CompletedTask).InvokeAsync(context);
            Assert.That(context.Response.Headers.ContainsKey(RequestTelemetryMiddleware.TraceResponseHeader), Is.False);
        }
        finally
        {
            Activity.Current = previous;
        }
    }

    private static ClaimsPrincipal SignedIn(string id)
        => new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Name, "a-login-name")], "Identity.Application"));

    [TestCase(false)]
    [TestCase(true)]
    public async Task Middleware_TagsTheSpanWithWhoSignedInFurtherDownThePipeline(bool fails)
    {
        using var activity = new Activity("request").Start();
        var middleware = new RequestTelemetryMiddleware(context =>
        {
            context.User = SignedIn("42");
            return fails ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask;
        });

        var run = middleware.InvokeAsync(new DefaultHttpContext());
        if (fails)
            await Assert.ThrowsAsync<InvalidOperationException>(() => run);
        else
            await run;

        Assert.That(activity.GetTagItem("user.id"), Is.EqualTo("42"));
    }

    [Test]
    public async Task Middleware_AnonymousRequest_HasNoUserTag()
    {
        using var activity = new Activity("request").Start();

        await new RequestTelemetryMiddleware(_ => Task.CompletedTask).InvokeAsync(new DefaultHttpContext());

        Assert.That(activity.GetTagItem("user.id"), Is.Null);
    }

    [Test]
    public async Task Middleware_SignedInWithoutActivity_RunsThePipeline()
    {
        var previous = Activity.Current;
        Activity.Current = null;
        try
        {
            var context = new DefaultHttpContext { User = SignedIn("42") };
            var ran = false;
            await new RequestTelemetryMiddleware(_ =>
            {
                ran = true;
                return Task.CompletedTask;
            }).InvokeAsync(context);
            Assert.That(ran, Is.True);
        }
        finally
        {
            Activity.Current = previous;
        }
    }

    [Test]
    public void UserId_APrincipalWithNoIdentity_IsNull()
    {
        Assert.That(RequestTelemetryMiddleware.UserId(new DefaultHttpContext { User = new ClaimsPrincipal() }), Is.Null);
    }

    private static LogEvent LoggedDuring(HttpContext? context, string template = "Something happened", params object[] values)
    {
        var sink = new CollectingSink();
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(context);
        using var logger = new LoggerConfiguration().Enrich.With(new RequestUserEnricher(accessor)).WriteTo.Sink(sink).CreateLogger();
        logger.Warning(template, values);
        return sink.Events.Single();
    }

    [Test]
    public void RequestUserEnricher_PutsTheSignedInUsersIdOnTheEvent_NotTheirName()
    {
        var logged = LoggedDuring(new DefaultHttpContext { User = SignedIn("42") });

        Assert.That(logged.Properties.Select(p => (p.Key, p.Value.ToString())), Is.EqualTo(new[] { ("UserId", "\"42\"") }));
    }

    [Test]
    public void RequestUserEnricher_NoRequest_OrNoOneSignedIn_AddsNothing()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(LoggedDuring(null).Properties, Is.Empty);
            Assert.That(LoggedDuring(new DefaultHttpContext()).Properties, Is.Empty);
        }
    }

    [Test]
    public void RequestUserEnricher_KeepsTheMessagesOwnUserId()
    {
        var logged = LoggedDuring(new DefaultHttpContext { User = SignedIn("42") }, "Could not link user {UserId}", 7);

        Assert.That(logged.Properties["UserId"].ToString(), Is.EqualTo("7"));
    }

    [TestCase("/api/Teams", 200, false, LogEventLevel.Information)]
    [TestCase("/health", 200, false, LogEventLevel.Verbose)]
    [TestCase("/health/ready", 503, false, LogEventLevel.Error)]
    [TestCase("/api/Teams", 500, false, LogEventLevel.Error)]
    [TestCase("/api/Teams", 200, true, LogEventLevel.Error)]
    public void GetLevel(string path, int status, bool exception, LogEventLevel expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Response.StatusCode = status;

        Assert.That(RequestTelemetryExtensions.GetLevel(context, 1.0, exception ? new InvalidOperationException() : null), Is.EqualTo(expected));
    }

    [TestCase("/healthz", LogEventLevel.Verbose)]
    [TestCase("/healthz/ready", LogEventLevel.Verbose)]
    [TestCase("/health", LogEventLevel.Information)]
    public void GetLevel_FollowsConfiguredHealthPaths(string path, LogEventLevel expected)
    {
        using var services = new ServiceCollection()
            .AddSingleton(new HealthCheckPaths("/healthz", "/healthz/live", "/healthz/ready"))
            .BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Path = path;

        Assert.That(RequestTelemetryExtensions.GetLevel(context, 1.0, null), Is.EqualTo(expected));
    }

    [Test]
    public void EnrichDiagnosticContext_AuthenticatedRequest()
    {
        var diagnostics = Substitute.For<IDiagnosticContext>();
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.7");
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("grifball.xyz");
        context.Request.Headers.UserAgent = "curl/8";
        context.SetEndpoint(new Endpoint(null, null, "TeamsController.Get"));
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")], "Bearer"));

        RequestTelemetryExtensions.EnrichDiagnosticContext(diagnostics, context);

        diagnostics.Received().Set("ClientIp", "203.0.113.7");
        diagnostics.Received().Set("RequestHost", "grifball.xyz");
        diagnostics.Received().Set("RequestScheme", "https");
        diagnostics.Received().Set("UserAgent", "curl/8");
        diagnostics.Received().Set("EndpointName", "TeamsController.Get");
        diagnostics.Received().Set("UserId", "42");
    }

    [Test]
    public void EnrichDiagnosticContext_AnonymousRequest_HasNoUserOrEndpoint()
    {
        var diagnostics = Substitute.For<IDiagnosticContext>();
        RequestTelemetryExtensions.EnrichDiagnosticContext(diagnostics, new DefaultHttpContext());

        diagnostics.DidNotReceive().Set("UserId", Arg.Any<string>());
        diagnostics.DidNotReceive().Set("EndpointName", Arg.Any<string>());
    }

    [Test]
    public void EnrichDiagnosticContext_AccessTokenRequest_IncludesTheTokensIdAndName_NeverItsSecret()
    {
        var diagnostics = Substitute.For<IDiagnosticContext>();
        var context = new DefaultHttpContext();
        // Authenticated (a real authentication type, unlike the other claims-only identities here) but with no
        // ClaimTypes.NameIdentifier: UserId is left out, not set to null or thrown over - the other branch IsAuthenticated's
        // check takes, besides an anonymous request's own (EnrichDiagnosticContext_AnonymousRequest_HasNoUserOrEndpoint).
        var identity = new ClaimsIdentity(
        [
            new Claim(GrifballWebApp.Server.Mcp.AccessTokenAuthentication.TokenIdClaimType, "token-id"),
            new Claim(GrifballWebApp.Server.Mcp.AccessTokenAuthentication.TokenNameClaimType, "Claude Code"),
        ], GrifballWebApp.Server.Mcp.AccessTokenAuthentication.SchemeName);
        context.User = new ClaimsPrincipal(identity);

        RequestTelemetryExtensions.EnrichDiagnosticContext(diagnostics, context);

        diagnostics.Received().Set("AccessTokenId", "token-id");
        diagnostics.Received().Set("AccessTokenName", "Claude Code");
        diagnostics.DidNotReceive().Set("UserId", Arg.Any<string>());
    }

    [Test]
    public void EnrichDiagnosticContext_ACookieOrPasswordSession_HasNoAccessTokenFields()
    {
        var diagnostics = Substitute.For<IDiagnosticContext>();
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")], "Identity.Application")),
        };

        RequestTelemetryExtensions.EnrichDiagnosticContext(diagnostics, context);

        diagnostics.DidNotReceive().Set("AccessTokenId", Arg.Any<string>());
        diagnostics.DidNotReceive().Set("AccessTokenName", Arg.Any<string?>());
    }
}
