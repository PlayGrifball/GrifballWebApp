using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Historical.Import;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Historical.Test;

/// <summary>PlayerResolver tying a placeholder to an account: given with its sign-in, or left untied when someone signs in with it.</summary>
[TestFixture]
internal sealed class PlayerResolverSignInTests : ApplicationDbContextTests
{
    private const long Xuid = 500;

    private async Task<User> Seed(bool someoneSignsIn, bool inHistory)
    {
        var account = XboxUser.FromXbox(Xuid, inHistory ? "Now" : "Benchy");
        if (inHistory)
            account.RecordPastGamertag("Benchy", null, null, GamertagHistorySource.Manual);
        var placeholder = User.ImportPlaceholder("historical:Benchy", "Benchy", null);
        Context.XboxUsers.Add(account);
        Context.Users.Add(placeholder);
        await Context.SaveChangesAsync();
        if (someoneSignsIn)
        {
            var person = User.Seed(userName: "person");
            Context.Users.Add(person);
            await Context.SaveChangesAsync();
            Context.UserLogins.Add(new UserLogin { UserId = person.Id, LoginProvider = "Xbox", ProviderKey = "500" });
            await Context.SaveChangesAsync();
        }
        return placeholder;
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task APlaceholder_IsTiedUnlessSomeoneSignsInWithTheAccount(bool someoneSignsIn, bool byHistory)
    {
        var placeholder = await Seed(someoneSignsIn, byHistory);
        var resolver = new PlayerResolver(Context, seasonId: 0, windowStart: new DateTime(2019, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        // A sheet's gamertag goes by the account's history; a Waypoint row names the account itself
        var resolution = await resolver.Resolve("Benchy", byHistory ? null : Xuid, CancellationToken.None);

        var after = await Context.Users.AsNoTracking().SingleAsync(u => u.Id == placeholder.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(resolution.UserId, Is.EqualTo(placeholder.Id));
            Assert.That(after.XboxUserID, Is.EqualTo(someoneSignsIn ? null : (long?)Xuid));
        }
    }
}
