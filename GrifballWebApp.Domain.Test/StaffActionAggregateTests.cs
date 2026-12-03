using GrifballWebApp.Domain.Players;

namespace GrifballWebApp.Domain.Test;

/// <summary>An entry of the staff audit log as an aggregate: made by <see cref="StaffAction.Record"/>, which refuses what no
/// change makes, and moved to another user only by a merge (<see cref="StaffAction.ReassignActor"/>).</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class StaffActionAggregateTests
{
    private static readonly DateTime At = new(2026, 12, 2, 10, 30, 0, DateTimeKind.Utc);

    [Test]
    public void Record_KeepsWhoWhenWhatAndWhere()
    {
        var entry = StaffAction.Record(7, At, "Season edited", "Winter 2026", "/season/12");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((entry.ActorUserID, entry.OccurredAt), Is.EqualTo((7, At)));
            Assert.That((entry.Action, entry.Summary, entry.Link), Is.EqualTo(("Season edited", "Winter 2026", "/season/12")));
        }
    }

    [Test]
    public void Record_TrimsTheText_AndKeepsNoLinkWhenThereIsNone()
    {
        var entry = StaffAction.Record(7, At, "  Season edited ", "  Winter 2026  ");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((entry.Action, entry.Summary), Is.EqualTo(("Season edited", "Winter 2026")));
            Assert.That(entry.Link, Is.Null);
            Assert.That(StaffAction.Record(7, At, "a", "b", "   ").Link, Is.Null, "A blank link is none");
        }
    }

    [Test]
    public void Record_NeverSplitsASurrogatePair_WhenCuttingText()
    {
        var emojiAcrossTheLimit = new string('s', StaffAction.SummaryMaxLength - 1) + "\U0001F600";

        var entry = StaffAction.Record(7, At, "action", emojiAcrossTheLimit);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Summary, Has.Length.EqualTo(StaffAction.SummaryMaxLength - 1), "The half emoji is dropped");
            Assert.That(char.IsHighSurrogate(entry.Summary[^1]), Is.False);
            Assert.That(StaffAction.Record(7, At, "action", new string('s', StaffAction.SummaryMaxLength - 2) + "\U0001F600").Summary, Has.Length.EqualTo(StaffAction.SummaryMaxLength), "A pair that fits is kept");
        }
    }

    [Test]
    public void Record_CutsTextToWhatAColumnHolds()
    {
        var entry = StaffAction.Record(7, At, new string('a', StaffAction.ActionMaxLength + 9), new string('s', StaffAction.SummaryMaxLength + 9),
            "/" + new string('l', StaffAction.LinkMaxLength + 9));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Action, Has.Length.EqualTo(StaffAction.ActionMaxLength));
            Assert.That(entry.Summary, Has.Length.EqualTo(StaffAction.SummaryMaxLength));
            Assert.That(entry.Link, Has.Length.EqualTo(StaffAction.LinkMaxLength));
        }
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void Record_RefusesABlankActionOrSummary(string? blank)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => StaffAction.Record(7, At, blank!, "summary"), Throws.ArgumentException);
            Assert.That(() => StaffAction.Record(7, At, "action", blank!), Throws.ArgumentException);
        }
    }

    [TestCase("season/12")]
    [TestCase("https://example.com/season/12")]
    [TestCase("//example.com/season/12")]
    public void Record_RefusesALinkThatLeavesTheSite(string link)
        => Assert.That(() => StaffAction.Record(7, At, "action", "summary", link), Throws.ArgumentException);

    [Test]
    public void Record_RefusesALocalTime()
        => Assert.That(() => StaffAction.Record(7, DateTime.SpecifyKind(At, DateTimeKind.Local), "action", "summary"), Throws.ArgumentException);

    [Test]
    public void ReassignActor_MovesTheEntryOfTheMergedAwayUserOnly()
    {
        var theirs = StaffAction.Record(1, At, "action", "summary");
        var others = StaffAction.Record(2, At, "action", "summary");

        theirs.ReassignActor(1, 9);
        others.ReassignActor(1, 9);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(theirs.ActorUserID, Is.EqualTo(9));
            Assert.That(others.ActorUserID, Is.EqualTo(2));
        }
    }
}
