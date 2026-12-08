using GrifballWebApp.Domain.Players;

namespace GrifballWebApp.Domain.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class HaloItemTests
{
    [Test]
    public void ACore_IsAnItemTheEditorOffers()
    {
        var item = HaloItem.Listed("Inventory/core.json", "ArmorCore");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(item.Type, Is.EqualTo("ArmorCore"));
            Assert.That(HaloItem.Types, Does.Contain("ArmorCore"));
        }
    }

    [Test]
    public void ATypeTheEditorDoesNotOffer_IsRefused()
        => Assert.Throws<ArgumentException>(() => HaloItem.Listed("Inventory/e.json", "Emblem"));
}
