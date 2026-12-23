using GrifballWebApp.Domain.Halo;

namespace GrifballWebApp.Domain.Test;

/// <summary>
/// What Halo's UGC discovery says of a game mode's version: read, or not found (its author took it down), and the
/// mode's Waypoint page, through its methods alone.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class ModeInfoAggregateTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 7, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Asset = Guid.Parse("6549a548-a83f-4b99-ae38-6c7ae04a1723");
    private static readonly Guid Version = Guid.Parse("0ef3ec42-afa9-4fd5-87b5-aeb047298261");

    [Test]
    public void Read_Should_KeepWhatTheServiceSaid_AndLinkTheModesWaypointPage()
    {
        var info = ModeInfo.Read(Asset, Version, Now, " AGLA | Octane Grifball ", "Competitive", "xuid(7)", Version);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((info.AssetID, info.VersionID, info.Name, info.AuthorXuid, info.IsLatest), Is.EqualTo((Asset, Version, "AGLA | Octane Grifball", (long?)7, (bool?)true)));
            // Waypoint's own address of a mode (checked against its pages): .../ugc/modes/<asset>
            Assert.That(info.WaypointUrl, Is.EqualTo("https://www.halowaypoint.com/halo-infinite/ugc/modes/6549a548-a83f-4b99-ae38-6c7ae04a1723"));
            Assert.That(ModeInfo.WaypointPage, Is.EqualTo("https://www.halowaypoint.com/halo-infinite/ugc/modes/"));
        }
    }

    [Test]
    public void Unread_Should_KeepNoName_AndBeAskedAgainOnceItsRetryIsDue()
    {
        var info = ModeInfo.Unread(Asset, Version, Now, "the game mode service answered 404", Now.AddHours(6));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((info.Name, info.Error), Is.EqualTo(((string?)null, "the game mode service answered 404")));
            Assert.That((info.IsDue(Now.AddHours(5), TimeSpan.FromDays(1)), info.IsDue(Now.AddHours(6), TimeSpan.FromDays(1))), Is.EqualTo((false, true)));
        }
    }
}
