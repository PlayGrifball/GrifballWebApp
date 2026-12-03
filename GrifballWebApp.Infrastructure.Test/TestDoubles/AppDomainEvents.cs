using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.DomainEvents;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Infrastructure.Outbox;
using GrifballWebApp.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The domain events' interceptor as the app wires it for a context: the Infrastructure's before-commit handlers (the
/// draft's and Late League's Discord posts, queued on the context's outbox in the change's transaction) with the context
/// it is added to, and no live updates. A test makes its context with it:
/// <c>GrifballContext context = null!; context = ...(AppDomainEvents.Interceptor(() => context));</c>
/// </summary>
internal static class AppDomainEvents
{
    /// <param name="currentUser">The user the staff audit log (StaffActionLog) takes the change to be made by: none by default, so it writes nothing.</param>
    public static DomainEventsInterceptor Interceptor(Func<GrifballContext> context, GrifballWebApp.Domain.Shared.ICurrentUserService? currentUser = null)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => context());
        services.AddScoped<IApplicationDbContext>(_ => context());
        services.AddScoped<IOutbox>(_ => new ContextOutbox(context()));
        services.AddScoped<IDatabaseLocks>(_ => new ContextDatabaseLocks(context()));
        services.AddScoped<TeamService>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(currentUser ?? new NoCurrentUser());
        services.AddScoped<GrifballWebApp.Infrastructure.Audit.StaffActionLog>();
        services.AddDomainEvents(typeof(InfrastructureServiceCollectionExtensions).Assembly);
        var provider = services.BuildServiceProvider();
        return new DomainEventsInterceptor(new NoDomainEventHandlers(), provider.GetRequiredService<IBeforeCommitDispatcher>(), provider);
    }
}

/// <summary>No one is signed in: a job's or the queue's change, which the staff audit log writes nothing for.</summary>
internal sealed class NoCurrentUser : GrifballWebApp.Domain.Shared.ICurrentUserService
{
    public void SetCurrentUserIdFromClaims(System.Security.Claims.ClaimsPrincipal? user) { }
    public void SetCurrentUserId(int userId) { }
    public int? GetCurrentUserId() => null;
    public bool IsAccessToken => false;
}
