using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Test;

/// <summary>A Late League event is an aggregate: its rules are checked as it is made and changed, and once it has started its
/// metric and start stay.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LateLeagueEventAggregateTests
{
    private static readonly DateTime Start = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = Start.AddDays(7);
    private static readonly DateTime BeforeStart = Start.AddDays(-1);
    private static readonly DateTime DuringEvent = Start.AddDays(1);
    private static readonly DateTime AfterEnd = End.AddDays(1);

    private static LateLeagueEvent Wins() => LateLeagueEvent.Create("Winter wins", "Most wins", Start, End, LateLeagueEventMetric.Wins, 5, null);

    private static IReadOnlyList<IDomainEvent> Events(LateLeagueEvent e) => ((IHasDomainEvents)e).DomainEvents;

    [Test]
    public void Create_KeepsWhatItIsGiven_TrimmedAndNotAnnounced()
    {
        var e = LateLeagueEvent.Create("  Winter wins  ", "  Most wins  ", Start, End, LateLeagueEventMetric.Wins, 5, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((e.Name, e.Description, e.StartsAt, e.EndsAt), Is.EqualTo(("Winter wins", "Most wins", Start, End)));
            Assert.That((e.Metric, e.MinGames, e.MedalID, e.AnnouncedAt), Is.EqualTo((LateLeagueEventMetric.Wins, 5, (long?)null, (DateTime?)null)));
            Assert.That(Events(e), Is.EqualTo(new IDomainEvent[] { new LateLeagueEventCreated(e) }));
        }
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void Create_NeedsAName(string? name)
        => Assert.That(() => LateLeagueEvent.Create(name, null, Start, End, LateLeagueEventMetric.Wins, 0, null), Throws.TypeOf<LateLeagueEventRuleException>());

    [Test]
    public void Create_RefusesALongNameOrDescription_AndKeepsTheLimits()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => LateLeagueEvent.Create(new string('n', 101), null, Start, End, LateLeagueEventMetric.Wins, 0, null), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(() => LateLeagueEvent.Create("Name", new string('d', 501), Start, End, LateLeagueEventMetric.Wins, 0, null), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(() => LateLeagueEvent.Create(new string('n', 100), new string('d', 500), Start, End, LateLeagueEventMetric.Wins, 0, null), Throws.Nothing);
        }
    }

    [Test]
    public void Create_ABlankDescriptionIsNone()
        => Assert.That(LateLeagueEvent.Create("Name", "  ", Start, End, LateLeagueEventMetric.Wins, 0, null).Description, Is.Null);

    [Test]
    public void Create_NeedsItToEndAfterItStarts()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => LateLeagueEvent.Create("Name", null, Start, Start, LateLeagueEventMetric.Wins, 0, null), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(() => LateLeagueEvent.Create("Name", null, Start, Start.AddSeconds(-1), LateLeagueEventMetric.Wins, 0, null), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(() => LateLeagueEvent.Create("Name", null, Start, Start.AddSeconds(1), LateLeagueEventMetric.Wins, 0, null), Throws.Nothing);
        }
    }

    [TestCase(-1, false)]
    [TestCase(0, true)]
    [TestCase(100, true)]
    [TestCase(101, false)]
    public void Create_KeepsTheMinimumGamesFrom0To100(int minGames, bool allowed)
    {
        if (allowed)
            Assert.That(LateLeagueEvent.Create("Name", null, Start, End, LateLeagueEventMetric.Kills, minGames, null).MinGames, Is.EqualTo(minGames));
        else
            Assert.That(() => LateLeagueEvent.Create("Name", null, Start, End, LateLeagueEventMetric.Kills, minGames, null), Throws.TypeOf<LateLeagueEventRuleException>());
    }

    [Test]
    public void Create_AWinPercentNeedsAtLeastOneGame()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => LateLeagueEvent.Create("Name", null, Start, End, LateLeagueEventMetric.WinPercent, 0, null), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(() => LateLeagueEvent.Create("Name", null, Start, End, LateLeagueEventMetric.WinPercent, 1, null), Throws.Nothing);
        }
    }

    [Test]
    public void Create_OnlyAMedalEventHasAMedal_AndItNeedsOne()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => LateLeagueEvent.Create("Name", null, Start, End, LateLeagueEventMetric.Medal, 0, null), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(() => LateLeagueEvent.Create("Name", null, Start, End, LateLeagueEventMetric.Kills, 0, 5L), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(LateLeagueEvent.Create("Name", null, Start, End, LateLeagueEventMetric.Medal, 0, 5L).MedalID, Is.EqualTo(5L));
        }
    }

    [Test]
    public void Create_RefusesAMetricThereIsNot()
        => Assert.That(() => LateLeagueEvent.Create("Name", null, Start, End, (LateLeagueEventMetric)99, 0, null), Throws.TypeOf<LateLeagueEventRuleException>());

    [Test]
    public void Create_KeepsTimesAsUtc()
    {
        var local = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var e = LateLeagueEvent.Create("Name", null, local, local.AddDays(1), LateLeagueEventMetric.Wins, 0, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(e.StartsAt, Is.EqualTo(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(e.StartsAt.Kind, Is.EqualTo(DateTimeKind.Utc), "A time of no kind is UTC");
            var zoned = LateLeagueEvent.Create("Name", null, Start.ToLocalTime(), End.ToLocalTime(), LateLeagueEventMetric.Wins, 0, null);
            Assert.That((zoned.StartsAt, zoned.EndsAt), Is.EqualTo((Start, End)), "A local time is converted");
        }
    }

    [Test]
    public void Edit_BeforeItStarts_ChangesEverything_AndRaisesTheChange()
    {
        var e = Wins();
        ((IHasDomainEvents)e).ClearDomainEvents();

        e.Edit("Kills", "Most kills", Start.AddDays(1), End.AddDays(2), LateLeagueEventMetric.Kills, 3, null, BeforeStart);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((e.Name, e.Description, e.StartsAt, e.EndsAt), Is.EqualTo(("Kills", "Most kills", Start.AddDays(1), End.AddDays(2))));
            Assert.That((e.Metric, e.MinGames), Is.EqualTo((LateLeagueEventMetric.Kills, 3)));
            Assert.That(Events(e), Is.EqualTo(new IDomainEvent[] { new LateLeagueEventChanged(e) }));
        }
    }

    [Test]
    public void Edit_OnceStarted_KeepsTheMetricTheMedalAndTheStart()
    {
        var e = Wins();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => e.Edit("Wins", null, Start, End, LateLeagueEventMetric.Kills, 5, null, DuringEvent), Throws.TypeOf<LateLeagueEventRuleException>(), "Metric");
            Assert.That(() => e.Edit("Wins", null, Start.AddHours(1), End, LateLeagueEventMetric.Wins, 5, null, DuringEvent), Throws.TypeOf<LateLeagueEventRuleException>(), "Start");
            Assert.That((e.Metric, e.StartsAt), Is.EqualTo((LateLeagueEventMetric.Wins, Start)), "Nothing changed");
        }
    }

    [Test]
    public void Edit_OnceStarted_ChangesTheRest()
    {
        var e = Wins();

        e.Edit("Renamed", "Now longer", Start, End.AddDays(3), LateLeagueEventMetric.Wins, 10, null, DuringEvent);

        Assert.That((e.Name, e.Description, e.EndsAt, e.MinGames), Is.EqualTo(("Renamed", "Now longer", End.AddDays(3), 10)));
    }

    [Test]
    public void Edit_OnceStarted_AMedalEventKeepsItsMedal()
    {
        var e = LateLeagueEvent.Create("Medals", null, Start, End, LateLeagueEventMetric.Medal, 0, 5L);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => e.Edit("Medals", null, Start, End, LateLeagueEventMetric.Medal, 0, 6L, DuringEvent), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(() => e.Edit("Medals", null, Start, End, LateLeagueEventMetric.Medal, 0, 6L, BeforeStart), Throws.Nothing, "Before it starts a medal may change");
            Assert.That(e.MedalID, Is.EqualTo(6L));
        }
    }

    [Test]
    public void Edit_RefusesWhatCreateRefuses_AndRaisesNothing()
    {
        var e = Wins();
        ((IHasDomainEvents)e).ClearDomainEvents();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => e.Edit(" ", null, Start, End, LateLeagueEventMetric.Wins, 5, null, BeforeStart), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(() => e.Edit("Wins", null, Start, Start, LateLeagueEventMetric.Wins, 5, null, BeforeStart), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(() => e.Edit("Wins", null, Start, End, LateLeagueEventMetric.WinPercent, 0, null, BeforeStart), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(Events(e), Is.Empty);
        }
    }

    [Test]
    public void Phases_AreByStartInclusive_AndEndExclusive()
    {
        var e = Wins();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((e.HasStarted(BeforeStart), e.HasEnded(BeforeStart)), Is.EqualTo((false, false)));
            Assert.That((e.HasStarted(Start), e.HasEnded(Start)), Is.EqualTo((true, false)), "It starts at its start");
            Assert.That((e.HasStarted(End.AddTicks(-1)), e.HasEnded(End.AddTicks(-1))), Is.EqualTo((true, false)));
            Assert.That((e.HasStarted(End), e.HasEnded(End)), Is.EqualTo((true, true)), "It ends at its end");
            Assert.That(e.HasEnded(AfterEnd), Is.True);
        }
    }

    [Test]
    public void MarkAnnounced_RaisesTheChange_OnceSoPagesShowIt()
    {
        var e = Wins();
        ((IHasDomainEvents)e).ClearDomainEvents();

        e.MarkAnnounced(DuringEvent);
        e.MarkAnnounced(DuringEvent.AddHours(1));

        Assert.That(Events(e), Is.EqualTo(new IDomainEvent[] { new LateLeagueEventChanged(e) }));
    }

    [Test]
    public void Edit_OnceStarted_AStartOfTheSameMinute_IsTheSameStart_SoTheRestStillChanges()
    {
        var e = Wins();

        e.Edit("Renamed", null, Start.AddSeconds(30), End.AddDays(1), LateLeagueEventMetric.Wins, 7, null, DuringEvent);

        Assert.That((e.Name, e.StartsAt, e.EndsAt, e.MinGames), Is.EqualTo(("Renamed", Start, End.AddDays(1), 7)));
    }

    [Test]
    public void MarkAnnounced_IsOnce()
    {
        var e = Wins();

        var first = e.MarkAnnounced(DuringEvent);
        var again = e.MarkAnnounced(DuringEvent.AddHours(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((first, again), Is.EqualTo((true, false)));
            Assert.That(e.AnnouncedAt, Is.EqualTo(DuringEvent));
        }
    }

    [Test]
    public void Remove_BeforeItStarts_SaysItIsDeleted()
    {
        var e = Wins();
        ((IHasDomainEvents)e).ClearDomainEvents();

        e.Remove(BeforeStart);

        Assert.That(Events(e), Is.EqualTo(new IDomainEvent[] { new LateLeagueEventDeleted(e) }));
    }

    [Test]
    public void Remove_OnceStarted_IsRefused_AndRaisesNothing()
    {
        var e = Wins();
        ((IHasDomainEvents)e).ClearDomainEvents();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => e.Remove(Start), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(() => e.Remove(AfterEnd), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(Events(e), Is.Empty);
        }
    }
}
