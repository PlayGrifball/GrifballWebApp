using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Test;

/// <summary>A withdrawal staff chose that the player can't sign up again from: it lasts for its season, and only staff lift it.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class SignupWithdrawalAggregateTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private static IReadOnlyList<IDomainEvent> EventsOf(SignupWithdrawal withdrawal) => ((IHasDomainEvents)withdrawal).DomainEvents;

    [Test]
    public void Record_IsTheSeasonsAndThePlayers_AtTheTime_AndSaysSo()
    {
        var season = Season.Seed(seasonName: "Winter", seasonID: 5);

        var withdrawal = SignupWithdrawal.Record(season, 7, Now)!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((withdrawal.SeasonID, withdrawal.UserID, withdrawal.Timestamp), Is.EqualTo((5, 7, Now)));
            Assert.That(withdrawal.Season, Is.SameAs(season));
            Assert.That(EventsOf(withdrawal), Is.EqualTo(new IDomainEvent[] { new SignupWithdrawalRecorded(withdrawal) }));
        }
    }

    [Test]
    public void Record_ForAnImportedSeason_IsRefused()
    {
        var imported = Season.Imported("wb/Stats", "Winter League 2023", 2, 1, null, "https://sheets/wb", SeasonFormat.LeagueSeason);

        Assert.That(SignupWithdrawal.Record(imported, 7, Now), Is.Null);
    }

    [Test]
    public void Renew_TakesTheNewReasonAndTime_AndSaysSo()
    {
        var season = Season.Seed(seasonName: "Winter", seasonID: 5);
        var withdrawal = SignupWithdrawal.Record(season, 7, Now, "Old")!;
        var later = Now.AddDays(2);

        withdrawal.Renew(later, "  New reason  ");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((withdrawal.Timestamp, withdrawal.Reason), Is.EqualTo((later, (string?)"New reason")));
            Assert.That(EventsOf(withdrawal).Last(), Is.EqualTo(new SignupWithdrawalRecorded(withdrawal)));
        }
    }

    [Test]
    public void Renew_WithNoReason_ClearsTheOldOne()
    {
        var withdrawal = SignupWithdrawal.Record(Season.Seed(seasonName: "Winter", seasonID: 5), 7, Now, "Old")!;

        withdrawal.Renew(Now.AddDays(1), "   ");

        Assert.That(withdrawal.Reason, Is.Null);
    }

    [Test]
    public void Renew_WithAReasonOverTheLimit_IsRefused_AndKeepsTheOldOne()
    {
        var withdrawal = SignupWithdrawal.Record(Season.Seed(seasonName: "Winter", seasonID: 5), 7, Now, "Old")!;

        Assert.Throws<ArgumentException>(() => withdrawal.Renew(Now.AddDays(1), new string('x', SignupWithdrawal.MaxReasonLength + 1)));

        Assert.That(withdrawal.Reason, Is.EqualTo("Old"));
    }

    [Test]
    public void Lift_SaysThePlayerCanSignUpAgain()
    {
        var withdrawal = SignupWithdrawal.Seed(5, 7, Now);

        withdrawal.Lift();

        Assert.That(EventsOf(withdrawal), Is.EqualTo(new IDomainEvent[] { new SignupWithdrawalLifted(withdrawal) }));
    }

    [Test]
    public void Of_IsThePlayersWithdrawal_ForTheSeason()
    {
        var of = SignupWithdrawal.Of(5, 7).Compile();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(of(SignupWithdrawal.Seed(5, 7)), Is.True);
            Assert.That(of(SignupWithdrawal.Seed(5, 8)), Is.False);
            Assert.That(of(SignupWithdrawal.Seed(6, 7)), Is.False);
        }
    }

    [Test]
    public void MoveToUser_GivesItToTheAccountKept()
    {
        var withdrawal = SignupWithdrawal.Seed(5, 7);

        withdrawal.MoveToUser(8);

        Assert.That(withdrawal.UserID, Is.EqualTo(8));
    }

    [Test]
    public void Record_KeepsTheReasonStaffGave_Trimmed_AndNoneWhenBlank()
    {
        var season = Season.Seed(seasonName: "Winter", seasonID: 5);

        var given = SignupWithdrawal.Record(season, 7, Now, "  No show to the first two games  ")!;
        var blank = SignupWithdrawal.Record(season, 8, Now, "   ")!;
        var none = SignupWithdrawal.Record(season, 9, Now)!;

        Assert.That(new[] { given.Reason, blank.Reason, none.Reason }, Is.EqualTo(new string?[] { "No show to the first two games", null, null }));
    }

    [Test]
    public void Record_WithAReasonOverTheLimit_IsRefused()
        => Assert.Throws<ArgumentException>(() => SignupWithdrawal.Record(Season.Seed(seasonName: "Winter", seasonID: 5), 7, Now, new string('x', SignupWithdrawal.MaxReasonLength + 1)));
}
