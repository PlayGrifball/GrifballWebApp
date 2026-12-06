using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Test;

/// <summary>Which accounts hold their stored gamertag: not one Halo no longer resolves (its stored gamertag is stale, and may now be
/// another account's).</summary>
[TestFixture]
internal sealed class XboxUserQueriesTests : ApplicationDbContextTests
{
    private static readonly DateTime At = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private async Task Seed(params (long Xuid, string Gamertag, bool Stale)[] accounts)
    {
        foreach (var (xuid, gamertag, stale) in accounts)
        {
            Context.XboxUsers.Add(XboxUser.FromXbox(xuid, gamertag));
            if (stale)
                Context.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.First(xuid, At, resolved: false));
        }
        await Context.SaveChangesAsync();
    }

    [Test]
    public async Task NoLongerResolving_IsTheFlaggedAccountsOnly()
    {
        await Seed((1, "A", true), (2, "B", false));
        Context.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.First(2, At));
        await Context.SaveChangesAsync();

        Assert.That(await Context.NoLongerResolving().ToListAsync(), Is.EqualTo(new List<long> { 1 }));
    }

    [Test]
    public async Task HoldingTheirGamertag_LeavesOutTheFlaggedAccounts()
    {
        await Seed((1, "Same", true), (2, "Same", false), (3, "Other", true));

        var holders = await Context.XboxUsers.HoldingTheirGamertag(Context).Select(x => x.XboxUserID).ToListAsync();

        Assert.That(holders, Is.EqualTo(new List<long> { 2 }));
    }

    [Test]
    public async Task UnlessAnotherHoldsTheGamertag_LeavesOutAFlaggedAccountWhenAnUnflaggedOneHasTheGamertag()
    {
        await Seed((1, "Same", true), (2, "Same", false));

        var found = await Context.XboxUsers.Where(x => x.Gamertag == "Same").UnlessAnotherHoldsTheGamertag(Context).Select(x => x.XboxUserID).ToListAsync();

        Assert.That(found, Is.EqualTo(new List<long> { 2 }));
    }

    [Test]
    public async Task UnlessAnotherHoldsTheGamertag_KeepsAFlaggedAccountNobodyElseHas_AndEveryOtherAccount()
    {
        await Seed((1, "Lonely", true), (2, "Held", false), (3, "Held", false), (4, "Pair", true), (5, "Pair", true));

        var found = await Context.XboxUsers.UnlessAnotherHoldsTheGamertag(Context).OrderBy(x => x.XboxUserID).Select(x => x.XboxUserID).ToListAsync();

        Assert.That(found, Is.EqualTo(new List<long> { 1, 2, 3, 4, 5 }));
    }
}
