using Microsoft.Extensions.DependencyInjection.Extensions;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Infrastructure.Events;
using GrifballWebApp.Infrastructure.Reschedule;
using GrifballWebApp.Infrastructure.Blog;
using GrifballWebApp.Infrastructure.Signups;
using GrifballWebApp.Infrastructure.Matchmaking;
using GrifballWebApp.Infrastructure.Teams;
using GrifballWebApp.Infrastructure.Trades;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GrifballWebApp.Infrastructure.Outbox;

public static class OutboxServiceCollectionExtensions
{
    /// <summary>
    /// The outbox (<see cref="IOutbox"/>, scoped with its context) and its dispatcher. The dispatcher runs in preview
    /// without Discord too, skipping what is queued. <see cref="OutboxSignalInterceptor"/> still has to be added to the
    /// context's interceptors.
    /// </summary>
    public static IServiceCollection AddDiscordOutbox(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OutboxOptions>().Bind(configuration.GetSection("Outbox"));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<OutboxSignal>();
        services.AddScoped<OutboxSignalInterceptor>();
        services.AddScoped<IOutbox, ContextOutbox>();
        services.AddSingleton<OutboxProcessor>();
        services.AddHostedService<OutboxDispatcher>();
        // Matchmaking's are added by AddDiscordInfrastructure (AddMatchmakingOutboxHandlers).
        services.AddRescheduleOutboxHandlers();
        services.AddTradeOutboxHandlers();
        services.AddEventsOutboxHandlers();
        services.AddDraftOutboxHandlers();
        services.AddBlogOutboxHandlers();
        services.AddSignupOutboxHandlers();
        services.AddLateLeagueEventOutboxHandlers();
        return services;
    }

    public static IServiceCollection AddOutboxHandler<THandler>(this IServiceCollection services)
        where THandler : class, IOutboxHandler
    {
        services.AddScoped<IOutboxHandler, THandler>();
        return services;
    }
}
