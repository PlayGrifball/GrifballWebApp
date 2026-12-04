using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Commands;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GrifballWebApp.Server.Test;

/// <summary>/admin lowpriority set and list, past the staff gate: on a temp-file SQLite GrifballContext with the real services.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LowPriorityCommandsHandlerActionsUnitTests : SqliteGrifballContextFixture
{
    private ContextDatabaseLocks Locks() => new(Db);

    private LowPriorityCommandsHandler Handler(IDatabaseLocks? locks = null) => new(new DiscordCaller(Db),
        new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db)),
        new LowPriorityService(Db, locks ?? Locks(), Options.Create(new DiscordOptions())));

    /// <summary>A staff member's interaction: each reply gets its own, as the recorder holds one.</summary>
    private static CommandContextRecorder Staff() => new(discordUserId: 42);

    [Test]
    public async Task Set_GamesOutOfRange_SaysTheRange_AndAnUnknownPlayer_IsNotFound()
    {
        await AddUser(discordUserId: 42, gamertag: "Staffer", roles: DiscordCaller.Roles.Commissioner);
        var tooMany = Staff();
        var nobody = Staff();

        await Handler().Set(tooMany.Context, "Staffer", 51);
        await Handler().Set(nobody.Context, "Nobody At All", 2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(tooMany.Content(), Is.EqualTo("Give 0 to 50 games (0 takes them off low priority)."));
            Assert.That(nobody.Content(), Is.EqualTo(PlayerCommandsHandler.NoSuchPlayer));
        }
    }

    [Test]
    public async Task Set_ThenList_ShowsThePlayerAndTheirGamesLeft()
    {
        await AddUser(discordUserId: 42, gamertag: "Staffer", roles: DiscordCaller.Roles.Sysadmin);
        await AddUser(discordUserId: 77, gamertag: "Leaver");
        var set = Staff();
        var list = Staff();

        await Handler().Set(set.Context, "Leaver", 3);
        await Handler().List(list.Context);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(set.Content(), Does.StartWith("On low priority for 3 games."));
            Assert.That(list.Content(), Is.EqualTo("On low priority:\n- Leaver: 3 games left"));
        }
    }

    [Test]
    public async Task Set_WhileTheQueueIsBusy_SaysToTryAgain_AndChangesNothing()
    {
        await AddUser(discordUserId: 42, gamertag: "Staffer", roles: DiscordCaller.Roles.Commissioner);
        await AddUser(discordUserId: 77, gamertag: "Leaver");
        var locks = Substitute.For<IDatabaseLocks>();
        locks.AcquireQueueLockAsync(Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>()).ThrowsAsync(new QueueBusyException());
        var set = Staff();

        await Handler(locks).Set(set.Context, "Leaver", 3);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(set.Content(), Is.EqualTo(QueueBusyException.Reply));
            Assert.That(await Db.Users.AnyAsync(u => u.LowPriorityGames > 0), Is.False);
        }
    }

    [Test]
    public async Task List_NobodyOnIt_SaysSo()
    {
        await AddUser(discordUserId: 42, gamertag: "Staffer", roles: DiscordCaller.Roles.Commissioner);
        var list = Staff();

        await Handler().List(list.Context);

        Assert.That(list.Content(), Is.EqualTo(LowPriorityCommandsHandler.NoneOnIt));
    }

    [Test]
    public async Task SetAndList_ByAPlayerWhoIsNotStaff_AreRefused_AndChangeNothing()
    {
        await AddUser(discordUserId: 42, gamertag: "Player", roles: DiscordCaller.Roles.Player);
        await AddUser(discordUserId: 77, gamertag: "Leaver");
        var set = Staff();
        var list = Staff();

        await Handler().Set(set.Context, "Leaver", 3);
        await Handler().List(list.Context);

        var leaver = await Db.Users.AsNoTracking().SingleAsync(u => u.XboxUser!.Gamertag == "Leaver");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(leaver.LowPriorityGames, Is.Zero);
            Assert.That(set.Content(), Is.Not.Null.And.Not.StartWith("On low priority"));
            Assert.That(list.Content(), Is.Not.Null.And.Not.EqualTo(LowPriorityCommandsHandler.NoneOnIt));
        }
    }
}
