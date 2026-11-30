using Serilog.Core;
using Serilog.Events;

namespace GrifballWebApp.Server.Telemetry;

/// <summary>
/// Adds <c>UserId</c>, the signed-in user of the request being handled, to each log event written during it. Read as the
/// event is written, so it is there wherever in the pipeline that is. A message with a <c>UserId</c> of its own keeps it.
/// </summary>
public sealed class RequestUserEnricher(IHttpContextAccessor accessor) : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        if (accessor.HttpContext is { } context && RequestTelemetryMiddleware.UserId(context) is { } userId)
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty(RequestTelemetryMiddleware.UserIdProperty, userId));
    }
}
