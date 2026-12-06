using GrifballWebApp.Application.Spartan;

namespace GrifballWebApp.Application.Test;

/// <summary>A player's Spartan is accepted only when the render service's catalog lists everything it names.</summary>
[TestFixture]
public class SpartanChoiceValidatorTests
{
    private static readonly SpartanCatalog Catalog = new(
        [new SpartanCatalogCore("Mark VII",
        [
            new SpartanCatalogRegion("REGION", "helmet", 100, [new(1, "Mark VII"), new(2, "Eaglestrike")]),
            new SpartanCatalogRegion("KIT", "kit", 200, [new(7, null)]),
        ])],
        ["111", "222"], ["Chimera"], ["Reflection"]);

    private static IReadOnlyList<string> Check(SpartanChoice choice) => SpartanChoiceValidator.Validate(choice, Catalog);

    [Test]
    public void ANullOrEmptyPieceName_IsRefused_EvenWhereARegionHasANamelessPiece()
    {
        var catalog = new SpartanCatalog(
            [new SpartanCatalogCore("Mark VII", [new SpartanCatalogRegion("REGION", "helmet", 100, [new(1, null), new(2, "Eaglestrike")])])], [], [], []);

        var problems = SpartanChoiceValidator.Validate(new SpartanChoice("Mark VII", new Dictionary<string, string> { ["helmet"] = null!, ["x"] = "" }), catalog);

        Assert.That(problems, Is.EqualTo(new List<string> { "The region 'helmet' of 'Mark VII' has no piece ''", "The core 'Mark VII' has no region 'x'" }));
    }

    private static readonly SpartanCatalog WithWeapons = Catalog with
    {
        Weapons = [new SpartanCatalogWeapon("VK78 Commando Rifle", "WeaponCommando", [-40348340], ["5", "6"])],
    };

    [Test]
    public void ThePoseWeapon_IsTheOneWithItsTag_OrNoneForNoTag_AnUnknownTag_OrACatalogWithoutWeapons()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(WithWeapons.WeaponOf(-40348340)?.Name, Is.EqualTo("VK78 Commando Rifle"));
            Assert.That(WithWeapons.WeaponOf(null), Is.Null);
            Assert.That(WithWeapons.WeaponOf(5), Is.Null);
            Assert.That(Catalog.WeaponOf(-40348340), Is.Null);
        }
    }

    [Test]
    public void AWeaponCoating_MustBeOneOfThatWeaponsCoatings()
    {
        var problems = SpartanChoiceValidator.Validate(new SpartanChoice("Mark VII", WeaponCoatings: new Dictionary<string, string>
        {
            ["VK78 Commando Rifle"] = "6",
            ["Energy Sword"] = "1",
            ["VK78 Commando Rifle "] = "5",
        }), WithWeapons);
        var ok = SpartanChoiceValidator.Validate(new SpartanChoice("Mark VII", WeaponCoatings: new Dictionary<string, string> { ["VK78 Commando Rifle"] = "5" }), WithWeapons);
        var wrongCoating = SpartanChoiceValidator.Validate(new SpartanChoice("Mark VII", WeaponCoatings: new Dictionary<string, string> { ["VK78 Commando Rifle"] = "7" }), WithWeapons);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(problems, Is.EqualTo(new List<string> { "There is no weapon 'Energy Sword'", "There is no weapon 'VK78 Commando Rifle '" }));
            Assert.That(ok, Is.Empty);
            Assert.That(wrongCoating, Is.EqualTo(new List<string> { "The weapon 'VK78 Commando Rifle' has no coating '7'" }));
        }
    }

    [Test]
    public void ACoreAlone_IsAccepted() => Assert.That(Check(new SpartanChoice("Mark VII")), Is.Empty);

    [Test]
    public void EverythingListed_IsAccepted() => Assert.That(Check(new SpartanChoice("Mark VII",
        new Dictionary<string, string> { ["helmet"] = "Eaglestrike" }, [new(200, 7)], "222", "Reflection")), Is.Empty);

    [Test]
    public void AnUnknownCore_IsRefused_AndNothingElseIsChecked()
        => Assert.That(Check(new SpartanChoice("Nope", new Dictionary<string, string> { ["x"] = "y" })),
            Is.EqualTo(new List<string> { "There is no core 'Nope'" }));

    [Test]
    public void ACoreStillImporting_IsToldToWait()
        => Assert.That(Check(new SpartanChoice("Chimera")).Single(), Does.Contain("still being prepared"));

    [Test]
    public void AnUnknownRegion_AndAnUnknownPiece_AreEachNamed()
    {
        var problems = Check(new SpartanChoice("Mark VII", new Dictionary<string, string> { ["knee"] = "A", ["helmet"] = "B" }));
        Assert.That(problems, Is.EquivalentTo(new List<string>
        {
            "The core 'Mark VII' has no region 'knee'",
            "The region 'helmet' of 'Mark VII' has no piece 'B'",
        }));
    }

    [Test]
    public void AKitRegion_IsNotReachableByName()
        => Assert.That(Check(new SpartanChoice("Mark VII", new Dictionary<string, string> { ["kit"] = "A" })).Single(),
            Does.Contain("no region 'kit'"));

    [Test]
    public void APartMustExist_AndARegionMayBeGivenOnce()
    {
        var problems = Check(new SpartanChoice("Mark VII", null, [new(200, 9), new(100, 1), new(100, 2)]));
        Assert.That(problems, Is.EquivalentTo(new List<string>
        {
            "The core 'Mark VII' has no piece 9 in the region 200",
            "The region 100 is given more than once in the parts",
        }));
    }

    [Test]
    public void AnUnknownCoating_IsNamed()
        => Assert.That(Check(new SpartanChoice("Mark VII", Coating: "9")), Is.EquivalentTo(new List<string>
        {
            "There is no coating '9'",
        }));

    [Test]
    public void AnUnknownVisor_IsNamed()
        => Assert.That(Check(new SpartanChoice("Mark VII", Visor: "Nope")), Is.EquivalentTo(new List<string>
        {
            "There is no visor 'Nope'",
        }));

    private static readonly SpartanCatalog WithBodies = new(
        [
            new SpartanCatalogCore("Mark VII", [], new SpartanCatalogBody(["Small", "Medium", "Large"], ["None", "Extremity", "Half", "Full"], ["None", "Full"], ["None", "Full"], ["None"])),
            new SpartanCatalogCore("Yoroi", []),
        ],
        [], [], []);

    [Test]
    public void ABodyOption_MustBeOneTheCoreOffers_AndTheDefaultsAlwaysPass()
    {
        var ok = SpartanChoiceValidator.Validate(new SpartanChoice("Mark VII", BodyType: "Large", LeftArm: "Half", RightArm: "Full", LeftLeg: "Full", RightLeg: "None"), WithBodies);
        var defaults = SpartanChoiceValidator.Validate(new SpartanChoice("Yoroi", BodyType: "Medium", LeftArm: "None", RightArm: "", LeftLeg: null), WithBodies);
        var notOffered = SpartanChoiceValidator.Validate(new SpartanChoice("Mark VII", RightArm: "Half", RightLeg: "Full"), WithBodies);
        var noBodies = SpartanChoiceValidator.Validate(new SpartanChoice("Yoroi", BodyType: "Small"), WithBodies);
        var notHalos = SpartanChoiceValidator.Validate(new SpartanChoice("Mark VII", BodyType: "small"), WithBodies);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ok, Is.Empty);
            Assert.That(defaults, Is.Empty);
            Assert.That(notOffered, Is.EqualTo(new List<string> { "The core 'Mark VII' has no right arm 'Half'", "The core 'Mark VII' has no right leg 'Full'" }));
            Assert.That(noBodies, Is.EqualTo(new List<string> { "The core 'Yoroi' has no body type 'Small'" }), "a core the render service gives no body options for shows the default only");
            Assert.That(notHalos, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void AChoicesBody_KeepsOnlyWhatTheCoreOffers_AndNoDefaults()
    {
        var choice = new SpartanChoice("Mark VII", BodyType: "Small", LeftArm: "Half", RightArm: "Half", LeftLeg: "None", RightLeg: "Full");

        var kept = choice.WithBodyOf(WithBodies.Cores[0].Body!);
        var none = choice.WithBodyOf(SpartanCatalogBody.Default);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((kept.BodyType, kept.LeftArm, kept.RightArm, kept.LeftLeg, kept.RightLeg), Is.EqualTo(("Small", "Half", (string?)null, (string?)null, (string?)null)));
            Assert.That(none.HasChosenBody(), Is.False);
            Assert.That(kept.HasChosenBody(), Is.True);
            Assert.That(new SpartanChoice("Mark VII", BodyType: "Medium", LeftArm: "None").HasChosenBody(), Is.False);
        }
    }
}
