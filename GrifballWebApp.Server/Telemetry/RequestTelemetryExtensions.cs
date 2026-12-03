using GrifballWebApp.Server.Mcp;
using GrifballWebApp.Server.Telemetry.Browser;
using Serilog;
using Serilog.AspNetCore;
using Serilog.Context;
using Serilog.Events;
using System.Diagnostics;
using System.Security.Claims;

namespace GrifballWebApp.Server.Telemetry;

/// <summary>
/// Per-request telemetry: a W3C <c>traceresponse</c> header, the client address on every log event, the signed-in
/// user's ID on the request's span (and on its log events, <see cref="RequestUserEnricher"/>), and one summary log
/// line per request. Must run after <c>UseForwardedHeaders</c> so the address is the
/// real client.
/// </summary>
public sealed class RequestTelemetryMiddleware
{
    public const string TraceResponseHeader = "traceresponse";
    public const string ClientIpProperty = "ClientIp";
    public const string UserIdProperty = "UserId";
    public const string UserIdTag = "user.id";

    private readonly RequestDelegate _next;

    public RequestTelemetryMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // The request's server span. Its trace id is the one Tempo has, and Serilog already stamps it
        // (and the span id) on every event as trace_id/span_id, so it is not pushed again as a property.
        var span = Activity.Current;
        if (FormatTraceResponse(span) is { } traceResponse)
            context.Response.Headers[TraceResponseHeader] = traceResponse;

        using (LogContext.PushProperty(ClientIpProperty, context.Connection.RemoteIpAddress?.ToString()))
        {
            try
            {
                await _next(context);
            }
            finally
            {
                // After the pipeline: authentication, further in, has said who it is by now
                if (UserId(context) is { } userId)
                    span?.SetTag(UserIdTag, userId);
            }
        }
    }

    /// <summary>The signed-in user's ID (never their name), null when no one is signed in.</summary>
    public static string? UserId(HttpContext context)
        => context.User.Identity?.IsAuthenticated == true ? context.User.FindFirstValue(ClaimTypes.NameIdentifier) : null;

    /// <summary><c>00-{trace-id}-{span-id}-{flags}</c>, per W3C Trace Context Level 2; null without an activity.</summary>
    public static string? FormatTraceResponse(Activity? activity)
    {
        if (activity is null || activity.IdFormat != ActivityIdFormat.W3C)
            return null;
        var flags = activity.Recorded ? "01" : "00";
        return $"00-{activity.TraceId.ToHexString()}-{activity.SpanId.ToHexString()}-{flags}";
    }
}

public static class RequestTelemetryExtensions
{
    /// <summary>The request middleware, then Serilog's one-line-per-request log.</summary>
    public static IApplicationBuilder UseRequestTelemetry(this IApplicationBuilder app)
    {
        app.UseMiddleware<RequestTelemetryMiddleware>();
        app.UseSerilogRequestLogging(ConfigureRequestLogging);
        return app;
    }

    public static void ConfigureRequestLogging(RequestLoggingOptions options)
    {
        options.GetLevel = GetLevel;
        options.EnrichDiagnosticContext = EnrichDiagnosticContext;
    }

    /// <summary>Errors for 5xx and exceptions, Verbose (dropped) for health probes and the browser's telemetry batches, Information otherwise.</summary>
    public static LogEventLevel GetLevel(HttpContext context, double elapsedMilliseconds, Exception? exception)
    {
        if (exception is not null || context.Response.StatusCode >= StatusCodes.Status500InternalServerError)
            return LogEventLevel.Error;
        if (HealthCheckExtensions.IsHealthPath(context) || ClientTelemetryExtensions.IsClientTelemetryPath(context.Request.Path))
            return LogEventLevel.Verbose;
        return LogEventLevel.Information;
    }

    public static void EnrichDiagnosticContext(IDiagnosticContext diagnostics, HttpContext context)
    {
        diagnostics.Set(RequestTelemetryMiddleware.ClientIpProperty, context.Connection.RemoteIpAddress?.ToString());
        diagnostics.Set("RequestHost", context.Request.Host.Value);
        diagnostics.Set("RequestScheme", context.Request.Scheme);
        diagnostics.Set("UserAgent", context.Request.Headers.UserAgent.ToString());

        if (context.GetEndpoint()?.DisplayName is { } endpoint)
            diagnostics.Set("EndpointName", endpoint);

        if (RequestTelemetryMiddleware.UserId(context) is { } userId)
            diagnostics.Set(RequestTelemetryMiddleware.UserIdProperty, userId);

        // A call signed in by a personal access token (AccessTokenAuthentication): its ID and name, never its secret.
        if (context.User.FindFirstValue(AccessTokenAuthentication.TokenIdClaimType) is { } tokenId)
        {
            diagnostics.Set("AccessTokenId", tokenId);
            diagnostics.Set("AccessTokenName", context.User.FindFirstValue(AccessTokenAuthentication.TokenNameClaimType));
        }
    }
}
