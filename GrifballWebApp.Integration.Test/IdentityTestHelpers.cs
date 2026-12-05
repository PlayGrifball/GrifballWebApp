using GrifballWebApp.Infrastructure;
using GrifballWebApp.Domain.Players;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace GrifballWebApp.Integration.Test;

internal static class IdentityTestHelpers
{
    /// <summary>The real takeover of a placeholder, on the real stores.</summary>
    public static GrifballWebApp.Server.Identity.IPlaceholderTakeover NewTakeover(GrifballWebApp.Infrastructure.GrifballContext context,
        Microsoft.AspNetCore.Identity.UserManager<GrifballWebApp.Domain.Players.User> userManager)
        => new GrifballWebApp.Server.Identity.PlaceholderTakeover(userManager, context,
            new GrifballWebApp.Application.Profile.UserMergeService(context, NSubstitute.Substitute.For<GrifballWebApp.Domain.Shared.ICurrentUserService>()),
            new GrifballWebApp.Application.Historical.GamertagMatching(context), TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<GrifballWebApp.Server.Identity.PlaceholderTakeover>.Instance);

    /// <summary>A real UserManager over the test database, as the app registers it (EF Core stores on GrifballContext).</summary>
    internal static UserManager<User> NewUserManager(GrifballContext context)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(context);
        services.AddIdentityCore<User>()
            .AddRoles<Role>()
            .AddEntityFrameworkStores<GrifballContext>();
        return services.BuildServiceProvider().GetRequiredService<UserManager<User>>();
    }
}
