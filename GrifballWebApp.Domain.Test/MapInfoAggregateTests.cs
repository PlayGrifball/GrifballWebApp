using GrifballWebApp.Domain.Halo;

namespace GrifballWebApp.Domain.Test;

/// <summary>
/// What Halo's map service says of a map's version: read, read again, or not found and asked again later, through its
/// methods alone, which refuse what no read is.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MapInfoAggregateTests
{
    private static readonly DateTime Now = new(2026, 12, 22, 20, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Asset = Guid.Parse("b529f70d-0989-4d74-b688-baf51ca20f60");
    private static readonly Guid Version = Guid.Parse("f991948d-cf1e-4288-8ae7-7f3e64c88b74");

    [Test]
    public void Read_Should_KeepWhatTheServiceSaid_Trimmed_AndSayWhetherItIsTheLatest()
    {
        var info = MapInfo.Read(Asset, Version, Now, "  Grifball Court ", "  ", " xuid(42) ", Version);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((info.Name, info.Description, info.Author, info.AuthorXuid), Is.EqualTo(("Grifball Court", (string?)null, "xuid(42)", (long?)42)));
            Assert.That((info.IsLatest, info.CheckedAt, info.RetryAfter, info.Error), Is.EqualTo(((bool?)true, Now, (DateTime?)null, (string?)null)));
            Assert.That(info.WaypointUrl, Is.EqualTo(MapInfo.WaypointPage + "b529f70d-0989-4d74-b688-baf51ca20f60"));
            Assert.That(info.ThumbnailUrl, Is.EqualTo(MapInfo.PicturesRoot + "b529f70d-0989-4d74-b688-baf51ca20f60/f991948d-cf1e-4288-8ae7-7f3e64c88b74/images/thumbnail.jpg"));
        }
    }

    [Test]
    public void Read_Should_CutLongTexts_AndRefuseAMapWithoutAName()
    {
        var info = MapInfo.Read(Asset, Version, Now, new string('n', 300), new string('d', 2000), new string('a', 200), null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((info.Name!.Length, info.Description!.Length, info.Author!.Length), Is.EqualTo((MapInfo.MaxNameLength, MapInfo.MaxDescriptionLength, MapInfo.MaxAuthorLength)));
            Assert.That(info.IsLatest, Is.Null, "Unknown without the latest version");
            Assert.That(() => MapInfo.Read(Asset, Version, Now, " ", null, null, null), Throws.ArgumentException);
        }
    }

    [TestCase("aaid(1234)")]
    [TestCase("xuid(not a number)")]
    [TestCase("xuid(12")]
    public void AuthorXuid_Should_BeNull_When_TheAuthorIsNotAPlayersXboxAccount(string author)
    {
        Assert.That(MapInfo.Read(Asset, Version, Now, "Court", null, author, null).AuthorXuid, Is.Null);
    }

    [Test]
    public void Unread_Should_BeDueOnlyOnceItsRetryHasPassed_AndAReadOneOnceItIsStale()
    {
        var unread = MapInfo.Unread(Asset, Version, Now, "gone", Now.AddHours(6));
        var read = MapInfo.Read(Asset, Version, Now, "Court", null, null, null);
        var day = TimeSpan.FromDays(1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((unread.Name, unread.Error), Is.EqualTo(((string?)null, "gone")));
            Assert.That(unread.IsDue(Now.AddHours(5), day), Is.False);
            Assert.That(unread.IsDue(Now.AddHours(6), day), Is.True);
            Assert.That(read.IsDue(Now.AddHours(23), day), Is.False);
            Assert.That(read.IsDue(Now.AddDays(1), day), Is.True);
        }
    }

    [Test]
    public void Fail_Should_KeepWhatWasRead_AndRefuseARetryThatIsNotLater()
    {
        var info = MapInfo.Read(Asset, Version, Now, "Court", "A court", null, Version);

        info.Fail(Now.AddDays(1), new string('e', 600), Now.AddDays(1).AddHours(6));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((info.Name, info.Error!.Length, info.RetryAfter), Is.EqualTo(("Court", MapInfo.MaxErrorLength, (DateTime?)Now.AddDays(1).AddHours(6))));
            Assert.That(() => info.Fail(Now, "again", Now), Throws.ArgumentException);
            Assert.That(() => info.Fail(Now, " ", Now.AddHours(1)), Throws.ArgumentException);
        }
        info.Refresh(Now.AddDays(2), "Court", null, null, Version);
        Assert.That((info.Error, info.RetryAfter), Is.EqualTo(((string?)null, (DateTime?)null)), "A new read clears the failure");
    }
}
