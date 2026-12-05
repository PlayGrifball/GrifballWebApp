using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GrifballWebApp.Application.Test;

/// <summary>MainAccountService when the connection goes as it fails: the failure it reports is the one that made it roll back.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
internal sealed class MainAccountServiceUnitTests : ApplicationDbContextTests
{
    private bool _rollbackFails;

    protected override IReadOnlyList<IInterceptor> Interceptors => [new FailingRollbacks(() => _rollbackFails)];

    [Test]
    public async Task SetMain_AFailure_WhenTheRollbackFailsToo_IsStillTheOneReported()
    {
        var xbox = XboxUser.FromXbox(200, "Two");
        var user = User.Seed(userName: "alice");
        Context.XboxUsers.Add(xbox);
        Context.Users.AddRange(user, User.ImportPlaceholder("historical:Two", "Two", 200, signInTaken: true));
        await Context.SaveChangesAsync();
        Context.UserLogins.Add(new UserLogin { UserId = user.Id, LoginProvider = "Xbox", ProviderKey = "200" });
        await Context.SaveChangesAsync();
        var xboxUsers = Substitute.For<IGetsertXboxUserService>();
        xboxUsers.GetsertXboxUserByXuid(200, Arg.Any<CancellationToken>()).Returns(xbox);
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(default, default, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("boom"));
        _rollbackFails = true;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new MainAccountService(Context, xboxUsers, merges, new GamertagMatching(Context)).SetMain(user.Id, "Xbox", "200"));

        _rollbackFails = false;
        Assert.That(error!.Message, Is.EqualTo("boom"));
    }
}
