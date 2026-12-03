using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Commands;
using Microsoft.Extensions.Options;

namespace GrifballWebApp.Server.Test;

/// <summary>What the Late League staff commands read and say (<see cref="LateLeagueStaffCommandsHandler"/>), apart from the Discord pipeline.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LateLeagueStaffCommandsHandlerUnitTests : SqliteGrifballContextFixture
{
    [TestCase("id:12", 12)]
    [TestCase("12", 12)]
    [TestCase(" #12 ", 12)]
    [TestCase("id:#7", 7)]
    [TestCase("abc", null)]
    [TestCase("0", null)]
    [TestCase("-3", null)]
    [TestCase("", null)]
    public void MatchOf_ReadsAPickedChoice_OrTypedDigits(string input, int? expected)
        => Assert.That(LateLeagueStaffCommandsHandler.MatchOf(input), Is.EqualTo(expected));

    [Test]
    public void BanOf_IsNoneForNothing_ForATime_OrUntilLifted_AndRefusesPastAYear()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(LateLeagueStaffCommandsHandler.BanOf(0, 0, false), Is.SameAs(StrikeBan.None));
            Assert.That(LateLeagueStaffCommandsHandler.BanOf(0, 0, true), Is.SameAs(StrikeBan.UntilLifted));
            Assert.That(LateLeagueStaffCommandsHandler.BanOf(6, 0, false)!.Duration, Is.EqualTo(TimeSpan.FromHours(6)));
            Assert.That(LateLeagueStaffCommandsHandler.BanOf(0, 3, false)!.Duration, Is.EqualTo(TimeSpan.FromDays(3)));
            Assert.That(LateLeagueStaffCommandsHandler.BanOf(0, 366, false), Is.Null, "A ban lasts at most a year");
            Assert.That(LateLeagueStaffCommandsHandler.BanOf(0, 365, false)!.Duration, Is.EqualTo(PlayerStrike.MaxBan));
        }
    }

    [Test]
    public void Line_SaysWhatBecameOfTheBan()
    {
        var at = new DateTime(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
        PlayerStrikeDto Strike(StrikeBanKind kind, bool inForce, DateTime? ends = null, DateTime? lifted = null, string reason = "No show") => new()
        {
            StrikeID = 1, UserID = 2, Reason = reason, GivenAt = at, GivenByUserID = 3, GivenByName = "Staffer", BanKind = kind, BanEndsAt = ends,
            BanInForce = inForce, LiftedAt = lifted, LiftedByName = lifted is null ? null : "Other",
        };
        var given = $"<t:{new DateTimeOffset(at).ToUnixTimeSeconds()}:d> by Staffer: No show";

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LateLeagueStaffCommandsHandler.Line(Strike(StrikeBanKind.None, false)), Is.EqualTo($"{given} (no ban)"));
            Assert.That(LateLeagueStaffCommandsHandler.Line(Strike(StrikeBanKind.UntilLifted, true)), Is.EqualTo($"{given} (banned until lifted)"));
            Assert.That(LateLeagueStaffCommandsHandler.Line(Strike(StrikeBanKind.ForATime, true, at.AddHours(1))), Does.StartWith($"{given} (banned until <t:").And.EndWith(":R>)"));
            Assert.That(LateLeagueStaffCommandsHandler.Line(Strike(StrikeBanKind.ForATime, false, at.AddHours(1))), Does.StartWith($"{given} (ban ended <t:"));
            Assert.That(LateLeagueStaffCommandsHandler.Line(Strike(StrikeBanKind.UntilLifted, false, null, at.AddDays(1))), Does.StartWith($"{given} (ban lifted <t:").And.EndWith("> by Other)"));
            Assert.That(LateLeagueStaffCommandsHandler.Line(Strike(StrikeBanKind.None, false, reason: new string('x', 200))), Does.Contain(new string('x', 120) + "...").And.Not.Contain(new string('x', 121)));
        }
    }

    [Test]
    public async Task TheMatchChoices_ListTheActiveMatches_ByPlayer_ValueIsTheID()
    {
        var users = new List<User>();
        for (var i = 1; i <= 4; i++)
            users.Add(User.Seed(userName: $"u{i}", xboxUser: XboxUser.FromXbox(i, $"Player{i}")));
        Db.Users.AddRange(users);
        await Db.SaveChangesAsync();
        var match = MatchedMatch.Start([users[0].Id, users[1].Id], [users[2].Id, users[3].Id]);
        Db.MatchedMatches.Add(match);
        await Db.SaveChangesAsync();
        var autocomplete = new StaffLateLeagueMatchAutocomplete(new LateLeagueStaffService(Db, new ContextDatabaseLocks(Db), new QueueRepository(Db), Options.Create(new DiscordOptions())));

        var all = await autocomplete.Choices(null);
        var byName = await autocomplete.Choices("player3");
        var none = await autocomplete.Choices("nobody");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(all.Select(c => (c.Name, c.StringValue)), Is.EqualTo(new[] { ($"#{match.Id}: Player1, Player2 vs Player3, Player4", CommandLookups.ChoiceValue(match.Id)) }));
            Assert.That(byName, Has.Count.EqualTo(1));
            Assert.That(none, Is.Empty);
        }
    }
}
