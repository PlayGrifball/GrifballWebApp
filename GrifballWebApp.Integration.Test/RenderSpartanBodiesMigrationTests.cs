using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The RenderSpartanBodies migration asks again for the finished renders of users who show their equipped set and whose
/// body is not the default (a body type other than Medium, or a prosthetic), and leaves every other render as it was, alike on
/// whichever database the suite runs on.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class RenderSpartanBodiesMigrationTests
{
    private static readonly DateTime Asked = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private GrifballContext _context;
    private int _seq;

    [SetUp]
    public async Task SetUp() => _context = await TestDatabase.NewGrifballContext();

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private async Task<int> UserAsync(Action<XboxUserArmor>? body, UserSpartanRenderState state = UserSpartanRenderState.Done, bool chose = false)
    {
        var n = ++_seq;
        var user = User.Seed(userName: $"body{n}", displayName: $"Body {n}", xboxUser: XboxUser.FromXbox(2535400000000100 + n, $"body{n}"));
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        if (body is not null)
        {
            var armor = new XboxUserArmor { XboxUserID = user.XboxUserID!.Value, Status = XboxUserArmorStatus.Found, CoreId = "mk7", CheckedAt = Asked };
            body(armor);
            _context.XboxUserArmor.Add(armor);
        }
        if (chose)
            _context.UserSpartans.Add(new UserSpartan { UserId = user.Id, ChoiceJson = """{"core":"Mark VII"}""", UpdatedAt = Asked });
        _context.UserSpartanRenders.Add(new UserSpartanRender { UserId = user.Id, State = state, RequestedAt = Asked, RenderedAt = Asked, LoadoutKey = "key" });
        await _context.SaveChangesAsync();
        return user.Id;
    }

    [Test]
    public async Task OnlyFinishedEquippedRendersWithABodyPastTheDefault_AreAskedForAgain()
    {
        var migrator = _context.GetService<IMigrator>();
        var migrations = _context.Database.GetMigrations().ToList();
        var mine = migrations.Single(m => m.EndsWith("_RenderSpartanBodies", StringComparison.Ordinal));
        await migrator.MigrateAsync(migrations[migrations.IndexOf(mine) - 1]);

        var small = await UserAsync(a => a.BodyType = "Small");
        var prosthetic = await UserAsync(a => { a.BodyType = "Medium"; a.RightLeg = "Full"; });
        var plain = await UserAsync(a => { a.BodyType = "Medium"; a.LeftArm = "None"; a.RightArm = "None"; a.LeftLeg = "None"; a.RightLeg = "None"; });
        var unknown = await UserAsync(_ => { });
        var noArmor = await UserAsync(null);
        var chose = await UserAsync(a => a.BodyType = "Large", chose: true);
        var failed = await UserAsync(a => a.LeftArm = "Half", UserSpartanRenderState.Failed);
        _context.ChangeTracker.Clear();

        await migrator.MigrateAsync(mine);

        var states = await _context.UserSpartanRenders.AsNoTracking().ToDictionaryAsync(r => r.UserId, r => (r.State, r.RequestedAt, r.LoadoutKey));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(states[small], Is.EqualTo((UserSpartanRenderState.Requested, Asked, "key")), "asked again, in its old place, keeping its key");
            Assert.That(states[prosthetic].State, Is.EqualTo(UserSpartanRenderState.Requested));
            Assert.That(states[plain].State, Is.EqualTo(UserSpartanRenderState.Done), "the default body, spelled out");
            Assert.That(states[unknown].State, Is.EqualTo(UserSpartanRenderState.Done), "no body known");
            Assert.That(states[noArmor].State, Is.EqualTo(UserSpartanRenderState.Done));
            Assert.That(states[chose].State, Is.EqualTo(UserSpartanRenderState.Done), "their own choice shows, not the equipped set");
            Assert.That(states[failed].State, Is.EqualTo(UserSpartanRenderState.Failed));
        }
    }
}
