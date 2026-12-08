using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.Spartan;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Surprenant.Grunt.Core;
using Surprenant.Grunt.Models;
using Surprenant.Grunt.Models.HaloInfinite;
using Surprenant.Grunt.Models.HaloInfinite.ApiIngress;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>The item job: lists Halo's customization items and reads each one's name, style id and picture, a few a run.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class HaloItemSourceTests : SqliteContextFixture
{
    private static readonly DateTimeOffset Start = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1];
    private static readonly string[] ReadOrder = ["Inventory/v.json", "Inventory/g.json", "Inventory/c.json", "Inventory/w.json"];
    private static readonly string[] Pictured = ["a", "weapon"];

    private readonly IHaloInfiniteClient _halo = Substitute.For<IHaloInfiniteClient>();
    private readonly FakeTimeProvider _time = new(Start);
    private readonly HaloItemState _state = new();
    private readonly List<TimeSpan> _waits = [];
    private HaloItemOptions _options = new();

    private sealed class FakeCatalogs : ISpartanCatalogSource
    {
        public SpartanCatalog? Catalog { get; set; } = new([], ["42", "43", "not a number"], [], [],
            [new SpartanCatalogWeapon("Gravity Hammer", null, [], ["77"])]);

        public Task<SpartanCatalog?> Get(CancellationToken ct = default) => Task.FromResult(Catalog);
    }

    private readonly FakeCatalogs _catalogs = new();

    private readonly CancellationTokenSource _stopping = new();

    [TearDown]
    public void DisposeStopping() => _stopping.Dispose();

    private IHostApplicationLifetime Lifetime()
    {
        var lifetime = Substitute.For<IHostApplicationLifetime>();
        lifetime.ApplicationStopping.Returns(_stopping.Token);
        return lifetime;
    }

    private HaloItemSource Source() => new(Context, _halo, _catalogs, Options.Create(_options), _time, _state, Lifetime())
    {
        Delay = (wait, _) =>
        {
            _waits.Add(wait);
            return Task.CompletedTask;
        },
    };

    private static HaloApiResultContainer<T, HaloApiErrorContainer> Ok<T>(T result) => new(result, null!);

    private static HaloApiResultContainer<T, HaloApiErrorContainer> Error<T>(int code, TimeSpan? retryAfter = null)
        => new(default!, new HaloApiErrorContainer { Code = code, RetryAfter = retryAfter });

    private void Lists(params (string Path, string Type)[] items)
        => _halo.GameCmsGetCustomizationCatalog(string.Empty).Returns(Ok(new InventoryDefinition
        {
            Items = [.. items.Select(i => new PlayerItem { ItemPath = i.Path, ItemType = i.Type })],
        }));

    private void Defines(string path, string title, int? style = null, string? image = null)
        => _halo.GameCmsGetItem(path, string.Empty).Returns(Ok(new InGameItem
        {
            CommonData = new CommonItemData
            {
                Title = new DisplayString { Value = title },
                DisplayPath = image is null ? null! : new DisplayPath { Media = new Media { MediaUrl = new ApiEndpoint { Path = image } } },
            },
            StyleId = style is { } s ? new IdentifierName { MIdentifier = s } : null!,
        }));

    private async Task<List<HaloItem>> Kept() => await Context.HaloItems.AsNoTracking().OrderBy(i => i.Path).ToListAsync();

    [Test]
    public async Task ARun_ListsTheItemsTheEditorOffers_AndReadsEach_PiecesBeforeCoatings_Throttled()
    {
        Lists(("/Inventory/h.json", "ArmorHelmet"), ("Inventory/c.json", "ArmorCoating"), ("Inventory/e.json", "Emblem"), ("Inventory/h.json", "ArmorHelmet"));
        Defines("Inventory/h.json", "Owl", image: "progression/h.png");
        Defines("Inventory/c.json", " Launch ", style: 42);
        _halo.GameCmsGetImage("progression/h.png").Returns(Ok(Png));

        var report = await Source().RunAsync();

        var kept = await Kept();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Listed, report.Due, report.Read, report.Failed), Is.EqualTo((2, 2, 2, 0)));
            Assert.That(kept.Select(i => (i.Path, i.Name, i.StyleId, i.ImageContentType)), Is.EqualTo(new[]
            {
                ("Inventory/c.json", "Launch", (int?)42, (string?)null),
                ("Inventory/h.json", "Owl", null, "image/png"),
            }));
            Assert.That(_halo.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(IHaloInfiniteClient.GameCmsGetItem)).First().GetArguments()[0], Is.EqualTo("Inventory/h.json"));
            Assert.That(_waits, Is.EqualTo(new[] { TimeSpan.FromSeconds(1) }));
        }
    }

    [Test]
    public async Task TheCoresHaloOffers_AreListed_AndReadWithTheirPictures()
    {
        Lists(("Inventory/core.json", "ArmorCore"));
        Defines("Inventory/core.json", "MK VII", image: "progression/core.png");
        _halo.GameCmsGetImage("progression/core.png").Returns(Ok(Png));

        var report = await Source().RunAsync();

        var kept = await Kept();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Listed, report.Read), Is.EqualTo((1, 1)));
            Assert.That(kept.Select(i => (i.Type, i.Name, i.ImageContentType)), Is.EqualTo(new[] { ("ArmorCore", "MK VII", "image/png") }));
        }
    }

    [Test]
    public async Task TheList_IsReadOnceADay_AndWhatWasReadIsNotReadAgain()
    {
        Lists(("Inventory/c.json", "ArmorCoating"));
        Defines("Inventory/c.json", "Launch");

        await Source().RunAsync();
        var second = await Source().RunAsync();
        _time.Advance(TimeSpan.FromDays(1));
        await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((second.Listed, second.Due), Is.EqualTo((0, 0)));
            await _halo.Received(2).GameCmsGetCustomizationCatalog(string.Empty);
            await _halo.Received(1).GameCmsGetItem("Inventory/c.json", string.Empty);
        }
    }

    [Test]
    public async Task AnItemThatCannotBeRead_IsTriedAgainADayLater()
    {
        Lists(("Inventory/c.json", "ArmorCoating"));
        _halo.GameCmsGetItem("Inventory/c.json", string.Empty).Returns(Error<InGameItem>(500));

        var failed = await Source().RunAsync();
        var soon = await Source().RunAsync();
        _time.Advance(TimeSpan.FromDays(2));
        Defines("Inventory/c.json", "Launch");
        var later = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(failed.Failed, Is.EqualTo(1));
            Assert.That(soon.Due, Is.Zero);
            Assert.That(later.Read, Is.EqualTo(1));
            Assert.That((await Kept()).Single().Failed, Is.False);
        }
    }

    [Test]
    public async Task APictureThatCannotBeFetchedNow_LeavesTheItemToBeReadAgain()
    {
        Lists(("Inventory/c.json", "ArmorCoating"));
        Defines("Inventory/c.json", "Launch", style: 42, image: "progression/c.png");
        _halo.GameCmsGetImage("progression/c.png").Returns(Error<byte[]>(502));

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Read, report.Failed), Is.EqualTo((0, 1)));
            Assert.That((await Kept()).Single().Failed, Is.True);
        }
    }

    [Test]
    public async Task APictureHaloDoesNotHave_LeavesTheItemReadWithoutOne()
    {
        Lists(("Inventory/c.json", "ArmorCoating"));
        Defines("Inventory/c.json", "Launch", style: 42, image: "progression/c.png");
        _halo.GameCmsGetImage("progression/c.png").Returns(Error<byte[]>(404));

        var report = await Source().RunAsync();

        Assert.That((report.Read, (await Kept()).Single().Name), Is.EqualTo((1, "Launch")));
    }

    [Test]
    public async Task WhenTheListCannotBeRead_TheItemsAlreadyListedAreStillRead()
    {
        Context.HaloItems.Add(HaloItem.Listed("Inventory/c.json", "ArmorCoating"));
        await Context.SaveChangesAsync();
        _halo.GameCmsGetCustomizationCatalog(string.Empty).Returns(Error<InventoryDefinition>(500));
        Defines("Inventory/c.json", "Launch");

        var report = await Source().RunAsync();

        Assert.That(report.Read, Is.EqualTo(1));
    }

    [Test]
    public async Task ArmorPiecesAndVisorsAreReadFirst_ThenArmorCoatings_ThenWeaponCoatings()
    {
        Lists(("Inventory/w.json", "WeaponCoating"), ("Inventory/c.json", "ArmorCoating"), ("Inventory/v.json", "ArmorVisor"), ("Inventory/g.json", "ArmorGlove"));
        foreach (var path in new[] { "Inventory/w.json", "Inventory/c.json", "Inventory/v.json", "Inventory/g.json" })
            Defines(path, path);

        await Source().RunAsync();

        var read = _halo.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(IHaloInfiniteClient.GameCmsGetItem)).Select(c => c.GetArguments()[0]);
        Assert.That(read, Is.EqualTo(ReadOrder));
    }

    [Test]
    public async Task ACoatingsPicture_IsKeptOnlyWhenTheServiceHasTheCoating_AndOnceForEachCoatingId()
    {
        Lists(("Inventory/a.json", "ArmorCoating"), ("Inventory/again.json", "ArmorCoating"), ("Inventory/unknown.json", "ArmorCoating"),
            ("Inventory/unstyled.json", "ArmorCoating"), ("Inventory/weapon.json", "WeaponCoating"), ("Inventory/armoronly.json", "WeaponCoating"));
        foreach (var (name, style) in new (string, int?)[] { ("a", 42), ("again", 42), ("unknown", 5), ("unstyled", null), ("weapon", 77), ("armoronly", 43) })
            Defines($"Inventory/{name}.json", name, style, $"progression/{name}.png");
        _halo.GameCmsGetImage(Arg.Any<string>()).Returns(Ok(Png));

        var report = await Source().RunAsync();

        var kept = await Kept();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Read, Is.EqualTo(6));
            Assert.That(kept.Where(i => i.Image != null).Select(i => i.Name), Is.EquivalentTo(Pictured));
            Assert.That(kept.Select(i => i.Name), Has.None.Null);
            await _halo.Received(2).GameCmsGetImage(Arg.Any<string>());
        }
    }

    [Test]
    public async Task WithoutTheServicesCatalog_PiecesAreStillRead_AndCoatingsWait()
    {
        _catalogs.Catalog = null;
        Lists(("Inventory/c.json", "ArmorCoating"), ("Inventory/h.json", "ArmorHelmet"));
        Defines("Inventory/h.json", "Owl");

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Due, report.Read), Is.EqualTo((1, 1)));
            Assert.That((await Kept()).Single(i => i.Type == "ArmorCoating").CheckedAt, Is.Null);
        }
    }

    [Test]
    public async Task ACoatingTheServiceGainsLater_GetsItsPictureADayAfterItWasRead()
    {
        Lists(("Inventory/c.json", "ArmorCoating"));
        Defines("Inventory/c.json", "Launch", style: 5, image: "progression/c.png");
        _halo.GameCmsGetImage("progression/c.png").Returns(Ok(Png));

        await Source().RunAsync();
        _catalogs.Catalog = new([], ["5"], [], [], []);
        var soon = await Source().RunAsync();
        _time.Advance(TimeSpan.FromDays(2));
        var later = await Source().RunAsync();
        _time.Advance(TimeSpan.FromDays(2));
        var after = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(soon.Due, Is.Zero);
            Assert.That((later.Due, later.Read), Is.EqualTo((1, 1)));
            Assert.That((await Kept()).Single().Image, Is.Not.Null);
            Assert.That(after.Due, Is.Zero, "it has its picture now");
        }
    }

    [Test]
    public async Task AnItemWithoutATitle_DoesNotTakeACoatingIdsOnlyPicture()
    {
        Lists(("Inventory/a.json", "ArmorCoating"), ("Inventory/b.json", "ArmorCoating"));
        Defines("Inventory/a.json", " ", style: 42, image: "progression/a.png");
        Defines("Inventory/b.json", "Named", style: 42, image: "progression/b.png");
        _halo.GameCmsGetImage(Arg.Any<string>()).Returns(Ok(Png));

        await Source().RunAsync();

        Assert.That((await Kept()).Single(i => i.Name == "Named").Image, Is.Not.Null);
    }

    [Test]
    public async Task ADefinitionWithADisplayPathButNoMedia_IsReadWithoutAPicture()
    {
        Lists(("Inventory/h.json", "ArmorHelmet"));
        _halo.GameCmsGetItem("Inventory/h.json", string.Empty).Returns(Ok(new InGameItem { CommonData = new CommonItemData { DisplayPath = new DisplayPath() } }));

        var report = await Source().RunAsync();

        Assert.That((report.Read, (await Kept()).Single().Image), Is.EqualTo((1, (byte[]?)null)));
    }

    [TestCase("")]
    [TestCase(null)]
    public async Task ADefinitionWhosePictureHasNoPath_IsReadWithoutOne(string? path)
    {
        Lists(("Inventory/h.json", "ArmorHelmet"));
        _halo.GameCmsGetItem("Inventory/h.json", string.Empty).Returns(Ok(new InGameItem
        {
            CommonData = new CommonItemData
            {
                Title = new DisplayString { Value = "Owl" },
                DisplayPath = new DisplayPath { Media = new Media { MediaUrl = new ApiEndpoint { Path = path! } } },
            },
        }));

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Read, Is.EqualTo(1));
            Assert.That((await Kept()).Single().Image, Is.Null);
            await _halo.DidNotReceive().GameCmsGetImage(Arg.Any<string>());
        }
    }

    [Test]
    public void ByDefault_ARunIsFiveMinutesOfReadsAtSixtyAMinute()
        => Assert.That((new HaloItemOptions().ItemsPerMinute, new HaloItemOptions().ItemsPerRun), Is.EqualTo((60, 300)));

    [TestCase(400, 600)]
    [TestCase(1500, null)]
    public async Task TheWaitBetweenTwoReads_IsWhatTheFirstLeftOfTheirGap(int readTakesMs, int? waitsMs)
    {
        Lists(("Inventory/a.json", "ArmorHelmet"), ("Inventory/b.json", "ArmorHelmet"));
        foreach (var path in new[] { "Inventory/a.json", "Inventory/b.json" })
            _halo.GameCmsGetItem(path, string.Empty).Returns(_ =>
            {
                _time.Advance(TimeSpan.FromMilliseconds(readTakesMs));
                return Ok(new InGameItem());
            });

        await Source().RunAsync();

        Assert.That(_waits, Is.EqualTo(waitsMs is { } ms ? new[] { TimeSpan.FromMilliseconds(ms) } : []));
    }

    [Test]
    public async Task WhenTheAppIsStopping_TheRunEndsAfterTheReadItIsOn_AndKeepsIt()
    {
        Lists(("Inventory/a.json", "ArmorHelmet"), ("Inventory/b.json", "ArmorHelmet"));
        _halo.GameCmsGetItem(Arg.Any<string>(), string.Empty).Returns(_ =>
        {
            _stopping.Cancel();
            return Ok(new InGameItem());
        });

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Read, Is.EqualTo(1));
            Assert.That((await Kept()).Count(i => i.CheckedAt != null), Is.EqualTo(1));
        }
    }

    [TestCase("list")]
    [TestCase("item")]
    [TestCase("image")]
    public async Task WhenHaloThrottles_TheRunStops_AndLaterRunsWaitAsAsked(string at)
    {
        Lists(("Inventory/c.json", "ArmorCoating"));
        Defines("Inventory/c.json", "Launch", style: 42, image: "progression/c.png");
        _halo.GameCmsGetImage("progression/c.png").Returns(Ok(Png));
        var wait = TimeSpan.FromMinutes(3);
        if (at == "list")
            _halo.GameCmsGetCustomizationCatalog(string.Empty).Returns(Error<InventoryDefinition>(429, wait));
        if (at == "item")
            _halo.GameCmsGetItem("Inventory/c.json", string.Empty).Returns(Error<InGameItem>(429, wait));
        if (at == "image")
            _halo.GameCmsGetImage("progression/c.png").Returns(Error<byte[]>(429, wait));

        var throttled = await Source().RunAsync();
        var waiting = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(throttled.ThrottledFor, Is.EqualTo(wait));
            Assert.That(waiting.ThrottledFor, Is.EqualTo(wait));
            Assert.That(throttled.Read + throttled.Failed, Is.Zero);
            Assert.That((await Kept()).Where(i => i.CheckedAt != null), Is.Empty);
        }
    }

    [Test]
    public async Task ADisabledJob_AsksHaloNothing()
    {
        _options = new HaloItemOptions { Enabled = false };

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Disabled, Is.True);
            Assert.That(_halo.ReceivedCalls(), Is.Empty);
        }
    }

    [Test]
    public async Task AnEntryWithoutAPath_IsNotListed_AndADefinitionWithNothingInIt_IsReadAsNameless()
    {
        _halo.GameCmsGetCustomizationCatalog(string.Empty).Returns(Ok(new InventoryDefinition
        {
            Items = [new PlayerItem { ItemType = "ArmorCoating" }, new PlayerItem { ItemPath = "Inventory/bare.json", ItemType = "ArmorCoating" },
                new PlayerItem { ItemPath = "Inventory/half.json", ItemType = "ArmorCoating" }],
        }));
        _halo.GameCmsGetItem("Inventory/bare.json", string.Empty).Returns(Ok(new InGameItem()));
        _halo.GameCmsGetItem("Inventory/half.json", string.Empty).Returns(Ok(new InGameItem { CommonData = new CommonItemData { DisplayPath = new DisplayPath { Media = new Media() } } }));

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Listed, report.Read), Is.EqualTo((2, 2)));
            Assert.That((await Kept()).Select(i => (i.Name, i.StyleId, i.Image)), Is.All.EqualTo(((string?)null, (int?)null, (byte[]?)null)));
        }
    }

    private static IEnumerable<Exception> PassingFailures() => [new TaskCanceledException("slow"), new System.Text.Json.JsonException("odd")];

    [TestCaseSource(nameof(PassingFailures))]
    public async Task ACallThatTimesOut_OrAnswersNonsense_LeavesTheItemForLater(Exception failure)
    {
        Lists(("Inventory/c.json", "ArmorCoating"));
        _halo.GameCmsGetItem("Inventory/c.json", string.Empty).Returns(Task.FromException<HaloApiResultContainer<InGameItem, HaloApiErrorContainer>>(failure));

        var report = await Source().RunAsync();

        Assert.That(report.Failed, Is.EqualTo(1));
    }

    [Test]
    public async Task AThrottleThatNamesNoWait_IsAMinute()
    {
        _halo.GameCmsGetCustomizationCatalog(string.Empty).Returns(Error<InventoryDefinition>(429));

        var report = await Source().RunAsync();

        Assert.That(report.ThrottledFor, Is.EqualTo(TimeSpan.FromMinutes(1)));
    }

    [Test]
    public async Task TheJob_RunsTheSource_AndReportsIt_EveryFiveMinutes()
    {
        Lists();
        var context = Substitute.For<Quartz.IJobExecutionContext>();
        var now = Start;

        await new HaloItemJob(Source(), NullLogger<HaloItemJob>.Instance).Execute(context);
        var trigger = (Quartz.ISimpleTrigger)HaloItemJob.Definition.DefaultSchedule(Quartz.TriggerBuilder.Create(), now).Build();

        using (Assert.EnterMultipleScope())
        {
            context.Received().Result = Arg.Is<object>(r => r != null);
            Assert.That((trigger.RepeatInterval, trigger.StartTimeUtc), Is.EqualTo((TimeSpan.FromMinutes(5), now.AddMinutes(6))));
        }
    }

    [TestCase(0, "Failed")]
    [TestCase(2, "Succeeded")]
    public void ARunWhoseListFailed_IsSaidSo(int read, string outcome)
    {
        var report = HaloItemJob.Report(new HaloItemReport { ListFailed = true, Read = read, Due = read }, NullLogger.Instance);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Result.ToString(), Is.EqualTo(outcome));
            Assert.That(report.Summary, Does.Contain("list could not be read"));
        }
    }

    [TestCase(true, 0, 0, 0, 0, "Skipped")]
    [TestCase(false, 0, 0, 0, 0, "Skipped")]
    [TestCase(false, 3, 3, 0, 0, "Succeeded")]
    [TestCase(false, 2, 0, 2, 0, "Failed")]
    [TestCase(false, 0, 0, 0, 5, "Succeeded")]
    public void TheRunReport_SaysHowItWent(bool disabled, int due, int read, int failed, int listed, string outcome)
    {
        var report = HaloItemJob.Report(new HaloItemReport { Disabled = disabled, Due = due, Read = read, Failed = failed, Listed = listed, ThrottledFor = read == 3 ? TimeSpan.FromMinutes(1) : null },
            NullLogger.Instance);

        Assert.That(report.Result.ToString(), Is.EqualTo(outcome));
    }

    [TestCase("", "ArmorCoating")]
    [TestCase("Inventory/e.json", "Emblem")]
    public void AnItemWithoutAPath_OrOfATypeNotOffered_IsRefused(string path, string type)
        => Assert.That(() => HaloItem.Listed(path, type), Throws.ArgumentException);

    [Test]
    public void APictureTooLargeOrOfNoKnownType_IsLeftOut_AndALongNameCut()
    {
        var item = HaloItem.Listed("Inventory/c.json", "ArmorCoating");

        item.Read(new string('n', 300), null, new byte[HaloItem.MaxImageBytes + 1], "image/png", Start.UtcDateTime);
        var large = (item.Name!.Length, item.Image);
        item.Read("  ", null, Png, null, Start.UtcDateTime);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(large, Is.EqualTo((HaloItem.MaxNameLength, (byte[]?)null)));
            Assert.That((item.Name, item.Image), Is.EqualTo(((string?)null, (byte[]?)null)));
        }
    }
}
