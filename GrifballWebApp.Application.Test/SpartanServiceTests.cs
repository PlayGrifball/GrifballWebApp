using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Application.XboxAccounts;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Application.Test;

/// <summary>A user's Spartan on their profile: their own choice (kept only when the render service's catalog allows it), the render it
/// asks for, and the files of that render; and the Spartan headshot the profile picture reads from those files.</summary>
[TestFixture]
internal sealed class SpartanServiceTests : ApplicationDbContextTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly SpartanCatalog Catalog = new(
        [new SpartanCatalogCore("Mark VII", [new SpartanCatalogRegion("REGION", "helmet", 100, [new(1, "Mark VII"), new(2, "Eaglestrike")])])],
        ["111"], [], ["Reflection"]);

    private sealed class FakeCatalogs(SpartanCatalog? catalog) : ISpartanCatalogSource
    {
        public Task<SpartanCatalog?> Get(CancellationToken ct = default) => Task.FromResult(catalog);
    }

    private readonly FakeTimeProvider _time = new(Start);
    private int _userId;

    private readonly SpartanRenderProgress _progress = new();

    private SpartanService Service(SpartanCatalog? catalog = null, bool catalogUp = true)
        => new(Context, new FakeCatalogs(catalogUp ? catalog ?? Catalog : null), _time, _progress);

    private async Task<int> OtherUserAsync(string name, UserSpartanRenderState state, DateTime requestedAt, bool asked = true)
    {
        var user = User.Seed(userName: name);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        Context.UserSpartanRenders.Add(new UserSpartanRender { UserId = user.Id, State = state, RequestedAt = requestedAt, Asked = asked });
        await Context.SaveChangesAsync();
        return user.Id;
    }

    [Test]
    public async Task Get_OfAWaitingRender_SaysItsPlaceInTheLine_CountingTheRunningAndTheLongerWaiting()
    {
        var now = Start.UtcDateTime;
        await Service().RequestRender(_userId);
        await OtherUserAsync("running", UserSpartanRenderState.Rendering, now.AddMinutes(-9));
        await OtherUserAsync("earlier", UserSpartanRenderState.Requested, now.AddMinutes(-1));
        await OtherUserAsync("later", UserSpartanRenderState.Requested, now.AddMinutes(1));
        await OtherUserAsync("done", UserSpartanRenderState.Done, now.AddMinutes(-5));

        var dto = await Service().Get(_userId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(dto!.QueuePosition, Is.EqualTo(3));
            Assert.That(dto.RetryAt, Is.Null);
            Assert.That(dto.Progress, Is.Null);
        }
    }

    [Test]
    public async Task Get_OfAWaitingRender_PutsThoseAPersonAskedForAheadOfTheJobsOwn()
    {
        var now = Start.UtcDateTime;
        // Asked for by its user, behind another person's; the job's own renders, however long they wait, come after both
        await Service().RequestRender(_userId);
        await OtherUserAsync("person", UserSpartanRenderState.Requested, now.AddMinutes(-1));
        await OtherUserAsync("job-old", UserSpartanRenderState.Requested, now.AddHours(-5), asked: false);
        var background = await OtherUserAsync("job-new", UserSpartanRenderState.Requested, now.AddMinutes(-2), asked: false);

        var asked = await Service().Get(_userId);
        var unasked = await Service().Get(background);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(asked!.QueuePosition, Is.EqualTo(2));
            Assert.That(unasked!.QueuePosition, Is.EqualTo(4), "Behind the two a person asked for and the job's older one");
        }
    }

    [Test]
    public async Task AskingForARender_ByChoiceByClearingOrByHand_MarksItAskedByAPerson()
    {
        // The job's own render of this user, done
        Context.UserSpartanRenders.Add(new UserSpartanRender { UserId = _userId, State = UserSpartanRenderState.Done, RequestedAt = Start.UtcDateTime, Asked = false });
        await Context.SaveChangesAsync();
        async Task<bool> AskedAfter(Func<Task> act)
        {
            await Context.UserSpartanRenders.ExecuteUpdateAsync(r => r.SetProperty(x => x.Asked, false));
            Context.ChangeTracker.Clear();
            await act();
            Context.ChangeTracker.Clear();
            return (await Context.UserSpartanRenders.SingleAsync()).Asked;
        }

        var byHand = await AskedAfter(() => Service().RequestRender(_userId));
        var byChoice = await AskedAfter(() => Service().Set(_userId, Mk7()));
        var byClearing = await AskedAfter(() => Service().Clear(_userId));

        Assert.That((byHand, byChoice, byClearing), Is.EqualTo((true, true, true)));
    }

    [Test]
    public async Task Get_OfARenderWaitingToBeTriedAgain_SaysWhen_AndGivesNoPlace()
    {
        var later = Start.UtcDateTime.AddMinutes(10);
        Context.UserSpartanRenders.Add(new UserSpartanRender { UserId = _userId, State = UserSpartanRenderState.Requested, RequestedAt = later });
        await Context.SaveChangesAsync();

        var dto = await Service().Get(_userId);

        Assert.That((dto!.QueuePosition, dto.RetryAt), Is.EqualTo(((int?)null, (DateTime?)later)));
    }

    [Test]
    public async Task Get_OfARunningRender_SaysHowFarItHasGot()
    {
        Context.UserSpartanRenders.Add(new UserSpartanRender { UserId = _userId, State = UserSpartanRenderState.Rendering, RequestedAt = Start.UtcDateTime });
        await Context.SaveChangesAsync();
        _progress.Report(_userId, 2, 5);

        var dto = await Service().Get(_userId);
        _progress.Finished(_userId);
        var after = await Service().Get(_userId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(dto!.Progress, Is.EqualTo(new SpartanProgressDto(2, 5)));
            Assert.That(dto.QueuePosition, Is.Null);
            Assert.That(after!.Progress, Is.Null);
        }
    }

    [Test]
    public async Task Items_AreThoseWithAName_WithWhetherEachHasAPicture_AndThePictureIsGiven()
    {
        var coating = HaloItem.Listed("Inventory/Armor/Coatings/a.json", "ArmorCoating");
        coating.Read("Launch", 42, [1, 2], "image/png", Start.UtcDateTime);
        var bare = HaloItem.Listed("Inventory/Armor/Helmets/b.json", "ArmorHelmet");
        bare.Read("Owl", null, null, null, Start.UtcDateTime);
        Context.HaloItems.AddRange(coating, bare, HaloItem.Listed("Inventory/Armor/Helmets/unread.json", "ArmorHelmet"));
        await Context.SaveChangesAsync();

        var items = await Service().Items();
        var picture = await Service().ItemImage(coating.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(items, Is.EqualTo(new[] { new HaloItemDto(coating.Id, "ArmorCoating", "Launch", 42, true), new HaloItemDto(bare.Id, "ArmorHelmet", "Owl", null, false) }));
            Assert.That(picture!.ContentType, Is.EqualTo("image/png"));
            Assert.That(picture.Content, Is.EqualTo(new byte[] { 1, 2 }));
            Assert.That(await Service().ItemImage(bare.Id), Is.Null);
        }
    }

    [SetUp]
    public async Task SeedUser()
    {
        var xbox = XboxUser.FromXbox(500, "Grifter");
        Context.XboxUsers.Add(xbox);
        var user = User.Seed(userName: "grif", xboxUser: xbox);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        _userId = user.Id;
    }

    private static SpartanChoice Mk7(string piece = "Eaglestrike")
        => new("Mark VII", new Dictionary<string, string> { ["helmet"] = piece }, null, "111");

    [Test]
    public async Task Get_IsNullForNoSuchUser() => Assert.That(await Service().Get(9999), Is.Null);

    [Test]
    public async Task Get_OfAUserWithNothing_HasNoChoiceNoEquippedSetAndNoRender()
    {
        var dto = await Service().Get(_userId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(dto!.Choice, Is.Null);
            Assert.That(dto.HasEquippedSet, Is.False);
            Assert.That((dto.RenderState, dto.RenderedAt, dto.RenderError), Is.EqualTo(((string?)null, (DateTime?)null, (string?)null)));
            Assert.That(dto.Files, Is.Empty);
        }
    }

    [TestCase(XboxUserArmorStatus.Found, "core", true)]
    [TestCase(XboxUserArmorStatus.Found, null, false)]
    [TestCase(XboxUserArmorStatus.NotFound, "core", false)]
    [TestCase(XboxUserArmorStatus.Failed, "core", true)]
    public async Task Get_HasEquippedSet_OnlyForAKnownArmorWithACore(XboxUserArmorStatus status, string? coreId, bool expected)
    {
        Context.XboxUserArmor.Add(new XboxUserArmor { XboxUserID = 500, Status = status, CoreId = coreId, CheckedAt = Start.UtcDateTime });
        await Context.SaveChangesAsync();

        var dto = await Service().Get(_userId);

        Assert.That(dto!.HasEquippedSet, Is.EqualTo(expected));
    }

    [Test]
    public async Task Get_HasNoEquippedSet_ForAUserWithNoXboxAccount()
    {
        var plain = User.Seed(userName: "plain");
        Context.Users.Add(plain);
        await Context.SaveChangesAsync();

        Assert.That((await Service().Get(plain.Id))!.HasEquippedSet, Is.False);
    }

    [Test]
    public async Task Get_GivesTheChoiceTheRenderAndItsKnownFilesInTheirOrder()
    {
        Assert.That((await Service().Set(_userId, Mk7())).Outcome, Is.EqualTo(SetSpartanOutcome.Saved));
        var render = await Context.UserSpartanRenders.SingleAsync();
        render.State = UserSpartanRenderState.Failed;
        render.Error = "boom";
        render.RenderedAt = Start.UtcDateTime;
        render.Weapon = "VK78 Commando Rifle";
        Context.UserSpartanFiles.AddRange(
            new UserSpartanFile { UserId = _userId, Name = "neutral-head", ContentType = "image/png", Content = [1] },
            new UserSpartanFile { UserId = _userId, Name = "glb", ContentType = "model/gltf-binary", Content = [2] },
            new UserSpartanFile { UserId = _userId, Name = "fp-arms", ContentType = "model/gltf-binary", Content = [4] },
            new UserSpartanFile { UserId = _userId, Name = "mystery", ContentType = "image/png", Content = [3] });
        await Context.SaveChangesAsync();

        var dto = await Service().Get(_userId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(dto!.Choice!.Core, Is.EqualTo("Mark VII"));
            Assert.That(dto.Choice.Armor!["helmet"], Is.EqualTo("Eaglestrike"));
            Assert.That(dto.Choice.Coating, Is.EqualTo("111"));
            Assert.That(dto.RenderState, Is.EqualTo("Failed"));
            Assert.That(dto.RenderError, Is.EqualTo("boom"));
            Assert.That(dto.RenderedAt, Is.EqualTo(Start.UtcDateTime));
            Assert.That(dto.Files, Is.EqualTo(new List<string> { "glb", "fp-arms", "neutral-head" }));
            Assert.That(dto.Weapon, Is.EqualTo("VK78 Commando Rifle"), "the weapon the stance holds, so its coatings can be offered");
        }
    }

    [Test]
    public async Task Catalog_IsWhatTheSourceGives()
    {
        var up = await Service().Catalog();
        var down = await Service(catalogUp: false).Catalog();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(up, Is.SameAs(Catalog));
            Assert.That(down, Is.Null);
        }
    }

    [Test]
    public async Task Set_SavesTheChoice_AndAsksForItsRender()
    {
        var result = await Service().Set(_userId, Mk7());

        var row = await Context.UserSpartans.AsNoTracking().SingleAsync();
        var render = await Context.UserSpartanRenders.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(SetSpartanOutcome.Saved));
            Assert.That(result.Problems, Is.Empty);
            Assert.That(row.ChoiceJson, Is.EqualTo("""{"core":"Mark VII","armor":{"helmet":"Eaglestrike"},"parts":null,"coating":"111","visor":null,"disableDamage":true,"weaponCoatings":null,"bodyType":null,"leftArm":null,"rightArm":null,"leftLeg":null,"rightLeg":null}"""));
            Assert.That(row.UpdatedAt, Is.EqualTo(Start.UtcDateTime));
            Assert.That((render.State, render.RequestedAt, render.Error), Is.EqualTo((UserSpartanRenderState.Requested, Start.UtcDateTime, (string?)null)));
        }
    }

    [Test]
    public async Task Set_Again_ReplacesTheChoice_AndAsksAgainForTheRender_ClearingItsError()
    {
        await Service().Set(_userId, Mk7());
        var render = await Context.UserSpartanRenders.SingleAsync();
        render.State = UserSpartanRenderState.Failed;
        render.Error = "boom";
        await Context.SaveChangesAsync();
        _time.Advance(TimeSpan.FromHours(1));

        await Service().Set(_userId, Mk7("Mark VII"));

        Context.ChangeTracker.Clear();
        var row = await Context.UserSpartans.SingleAsync();
        var again = await Context.UserSpartanRenders.SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(row.ChoiceJson, Does.Contain("\"helmet\":\"Mark VII\""));
            Assert.That(row.UpdatedAt, Is.EqualTo(Start.UtcDateTime.AddHours(1)));
            Assert.That((again.State, again.RequestedAt, again.Error), Is.EqualTo((UserSpartanRenderState.Requested, Start.UtcDateTime.AddHours(1), (string?)null)));
        }
    }

    [Test]
    public async Task Set_RefusesWhatTheCatalogDoesNotListAndSavesNothing()
    {
        var result = await Service().Set(_userId, new SpartanChoice("Nope"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(SetSpartanOutcome.Invalid));
            Assert.That(result.Problems, Is.EqualTo(new List<string> { "There is no core 'Nope'" }));
            Assert.That(await Context.UserSpartans.AnyAsync(), Is.False);
            Assert.That(await Context.UserSpartanRenders.AnyAsync(), Is.False);
        }
    }

    private async Task<int> RenderWithFilesAsync(string name, UserSpartanRenderState state, params string[] files)
    {
        var user = User.Seed(userName: name);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        Context.UserSpartanRenders.Add(new UserSpartanRender
        {
            UserId = user.Id, State = state, RequestedAt = Start.UtcDateTime.AddDays(-3), RenderedAt = Start.UtcDateTime.AddDays(-2),
            LoadoutKey = "key", Asked = true, Error = "old",
        });
        Context.UserSpartanFiles.AddRange(files.Select(f => new UserSpartanFile { UserId = user.Id, Name = f, ContentType = "image/png", Content = [1] }));
        await Context.SaveChangesAsync();
        return user.Id;
    }

    private async Task<UserSpartanRender> RenderOfAsync(int userId)
        => await Context.UserSpartanRenders.AsNoTracking().SingleAsync(r => r.UserId == userId);

    [Test]
    public async Task RequeueRenders_QueuesTheDoneRendersWithoutTheFile_AndNoOthers()
    {
        var old = await RenderWithFilesAsync("old", UserSpartanRenderState.Done, "glb", "stance-body");
        var current = await RenderWithFilesAsync("current", UserSpartanRenderState.Done, "glb", "glb-lite");
        var oldNeutral = await RenderWithFilesAsync("oldNeutral", UserSpartanRenderState.Done, "glb", "neutral-body", "neutral-head");

        var result = await Service().RequeueRenders("glb-lite");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new RequeueRendersResult(1, null)));
            Assert.That((await RenderOfAsync(old)).State, Is.EqualTo(UserSpartanRenderState.Requested));
            Assert.That((await RenderOfAsync(oldNeutral)).State, Is.EqualTo(UserSpartanRenderState.Done), "no stance: its set never has glb-lite, so it is not asked for again");
            Assert.That((await RenderOfAsync(current)).State, Is.EqualTo(UserSpartanRenderState.Done));
            Assert.That((await RenderOfAsync(current)).LoadoutKey, Is.EqualTo("key"));
        }
    }

    [Test]
    public async Task RequeueRenders_AFileOnlyAStanceRenderHas_LeavesTheRendersWithoutAStanceAlone_ButAFileTheyAllHaveQueuesThem()
    {
        var stance = await RenderWithFilesAsync("stance", UserSpartanRenderState.Done, "glb", "stance-body", "stance-head", "neutral-body", "neutral-head");
        var neutral = await RenderWithFilesAsync("neutral", UserSpartanRenderState.Done, "glb", "neutral-body");

        var stanceFile = await Service().RequeueRenders("glb-lite");
        var neutralFile = await Service().RequeueRenders("neutral-head");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(stanceFile.Queued, Is.EqualTo(1), "only the render with a stance can make glb-lite");
            Assert.That(neutralFile.Queued, Is.EqualTo(1), "the neutral one lacks neutral-head, which every render makes; the stance one was queued already");
            Assert.That((await RenderOfAsync(neutral)).State, Is.EqualTo(UserSpartanRenderState.Requested));
            Assert.That((await RenderOfAsync(stance)).State, Is.EqualTo(UserSpartanRenderState.Requested));
        }
    }

    [Test]
    public async Task RequeueRenders_TheFirstPersonArms_QueuesEveryDoneRenderWithoutThem_WithAStanceOrNot()
    {
        var stance = await RenderWithFilesAsync("stance", UserSpartanRenderState.Done, "glb", "glb-lite", "stance-body");
        var neutral = await RenderWithFilesAsync("neutral", UserSpartanRenderState.Done, "glb", "neutral-body");
        var made = await RenderWithFilesAsync("made", UserSpartanRenderState.Done, "glb", "fp-arms", "neutral-body");

        var result = await Service().RequeueRenders("fp-arms");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((result.Queued, result.Problem), Is.EqualTo((2, (string?)null)), "every render makes the arms");
            Assert.That((await RenderOfAsync(stance)).State, Is.EqualTo(UserSpartanRenderState.Requested));
            Assert.That((await RenderOfAsync(neutral)).State, Is.EqualTo(UserSpartanRenderState.Requested));
            Assert.That((await RenderOfAsync(made)).State, Is.EqualTo(UserSpartanRenderState.Done));
        }
    }

    [Test]
    public async Task RequeueRenders_WithNoFileGiven_QueuesEveryDoneRender()
    {
        await RenderWithFilesAsync("a", UserSpartanRenderState.Done, "glb", "glb-lite");
        await RenderWithFilesAsync("b", UserSpartanRenderState.Done);

        var result = await Service().RequeueRenders(null);

        Assert.That(result, Is.EqualTo(new RequeueRendersResult(2, null)));
    }

    [Test]
    public async Task RequeueRenders_AsksAgainInTheBackground_MakingTheFilesAnewWhateverTheLoadout()
    {
        var id = await RenderWithFilesAsync("a", UserSpartanRenderState.Done, "glb");

        await Service().RequeueRenders(null);

        var render = await RenderOfAsync(id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(render.State, Is.EqualTo(UserSpartanRenderState.Requested));
            Assert.That(render.RequestedAt, Is.EqualTo(Start.UtcDateTime));
            Assert.That(render.LoadoutKey, Is.Null);
            Assert.That(render.Asked, Is.False);
            Assert.That(render.Error, Is.Null);
        }
    }

    [Test]
    public async Task RequeueRenders_LeavesTheRendersNotDoneAlone()
    {
        var ids = new[]
        {
            await RenderWithFilesAsync("waiting", UserSpartanRenderState.Requested),
            await RenderWithFilesAsync("running", UserSpartanRenderState.Rendering),
            await RenderWithFilesAsync("failed", UserSpartanRenderState.Failed),
        };

        var result = await Service().RequeueRenders(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Queued, Is.Zero);
            foreach (var id in ids)
            {
                var render = await RenderOfAsync(id);
                Assert.That((render.LoadoutKey, render.Asked, render.Error), Is.EqualTo(("key", true, "old")));
            }
            Assert.That((await RenderOfAsync(ids[1])).State, Is.EqualTo(UserSpartanRenderState.Rendering));
            Assert.That((await RenderOfAsync(ids[2])).State, Is.EqualTo(UserSpartanRenderState.Failed));
        }
    }

    [Test]
    public async Task RequeueRenders_QueuesTheStanceRendersWithoutAPhoneCopy_WhichTheirSetsNowHave()
    {
        var before = await RenderWithFilesAsync("before", UserSpartanRenderState.Done, "glb", "glb-lite", "stance-body");
        var after = await RenderWithFilesAsync("after", UserSpartanRenderState.Done, "glb", "glb-lite", "glb-phone", "stance-body");

        var result = await Service().RequeueRenders("glb-phone");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SpartanService.FileNames, Does.Contain("glb-phone"));
            Assert.That(SpartanService.NeutralFileNames, Does.Not.Contain("glb-phone"), "a render with no stance has no light model, so no copy of one");
            Assert.That(result, Is.EqualTo(new RequeueRendersResult(1, null)));
            Assert.That((await RenderOfAsync(before)).State, Is.EqualTo(UserSpartanRenderState.Requested));
            Assert.That((await RenderOfAsync(after)).State, Is.EqualTo(UserSpartanRenderState.Done));
        }
    }

    [Test]
    public async Task RequeueRenders_RefusesAFileNameNoRenderHas_AndChangesNothing()
    {
        var id = await RenderWithFilesAsync("a", UserSpartanRenderState.Done, "glb");

        var result = await Service().RequeueRenders("mystery");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Queued, Is.Zero);
            Assert.That(result.Problem, Does.Contain("mystery").And.Contain("glb-lite"));
            Assert.That((await RenderOfAsync(id)).State, Is.EqualTo(UserSpartanRenderState.Done));
        }
    }

    [Test]
    public async Task Set_RefusesAChoiceTooLongToKeep()
    {
        var piece = new string('x', UserSpartan.MaxChoiceLength);
        var catalog = new SpartanCatalog(
            [new SpartanCatalogCore("Mark VII", [new SpartanCatalogRegion("REGION", "helmet", 100, [new(1, piece)])])], [], [], []);

        var result = await Service(catalog).Set(_userId, new SpartanChoice("Mark VII", new Dictionary<string, string> { ["helmet"] = piece }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(SetSpartanOutcome.Invalid));
            Assert.That(result.Problems, Is.EqualTo(new List<string> { "That Spartan is too long to keep" }));
            Assert.That(await Context.UserSpartans.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task Set_SaysTheCatalogIsUnavailable_WhenTheRenderServiceCannotBeReached()
    {
        var result = await Service(catalogUp: false).Set(_userId, Mk7());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(SetSpartanOutcome.CatalogUnavailable));
            Assert.That(await Context.UserSpartans.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task Set_SaysThereIsNoSuchUser_BeforeAskingForTheCatalog()
    {
        var result = await Service(catalogUp: false).Set(9999, Mk7());

        Assert.That(result.Outcome, Is.EqualTo(SetSpartanOutcome.NoSuchUser));
    }

    [Test]
    public async Task Clear_RemovesTheChoice_AndAsksAgainForTheRender_WhenOneExists()
    {
        await Service().Set(_userId, Mk7());
        var render = await Context.UserSpartanRenders.SingleAsync();
        render.State = UserSpartanRenderState.Done;
        await Context.SaveChangesAsync();
        _time.Advance(TimeSpan.FromMinutes(5));

        var cleared = await Service().Clear(_userId);

        Context.ChangeTracker.Clear();
        var again = await Context.UserSpartanRenders.SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cleared, Is.True);
            Assert.That(await Context.UserSpartans.AnyAsync(), Is.False);
            Assert.That((again.State, again.RequestedAt), Is.EqualTo((UserSpartanRenderState.Requested, Start.UtcDateTime.AddMinutes(5))));
        }
    }

    [Test]
    public async Task Clear_WithNothingChosenAndNoRender_AsksForNoRender()
    {
        var cleared = await Service().Clear(_userId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cleared, Is.True);
            Assert.That(await Context.UserSpartanRenders.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task Clear_IsFalseForNoSuchUser() => Assert.That(await Service().Clear(9999), Is.False);

    [Test]
    public async Task RequestRender_CreatesTheRequest_ThenRequestsItAgain()
    {
        var first = await Service().RequestRender(_userId);
        var render = await Context.UserSpartanRenders.SingleAsync();
        render.State = UserSpartanRenderState.Done;
        await Context.SaveChangesAsync();
        _time.Advance(TimeSpan.FromMinutes(1));
        var second = await Service().RequestRender(_userId);

        Context.ChangeTracker.Clear();
        var after = await Context.UserSpartanRenders.SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((first, second), Is.EqualTo((true, true)));
            Assert.That((after.State, after.RequestedAt), Is.EqualTo((UserSpartanRenderState.Requested, Start.UtcDateTime.AddMinutes(1))));
        }
    }

    [Test]
    public async Task RequestRender_ForgetsWhatTheFilesShow_SoTheSameSpartanIsRenderedAnew()
    {
        Context.UserSpartanRenders.Add(new UserSpartanRender { UserId = _userId, State = UserSpartanRenderState.Done, RequestedAt = Start.UtcDateTime, LoadoutKey = "made" });
        await Context.SaveChangesAsync();

        await Service().RequestRender(_userId);

        Context.ChangeTracker.Clear();
        Assert.That((await Context.UserSpartanRenders.SingleAsync()).LoadoutKey, Is.Null);
    }

    [Test]
    public async Task RequestRender_IsFalseForNoSuchUser() => Assert.That(await Service().RequestRender(9999), Is.False);

    private async Task StoreFileAsync(string name, byte[] content, DateTime? renderedAt = null)
    {
        if (await Context.UserSpartanRenders.FindAsync(_userId) is null)
            Context.UserSpartanRenders.Add(new UserSpartanRender { UserId = _userId, State = UserSpartanRenderState.Done, RequestedAt = Start.UtcDateTime, RenderedAt = renderedAt });
        Context.UserSpartanFiles.Add(new UserSpartanFile { UserId = _userId, Name = name, ContentType = "image/png", Content = content });
        await Context.SaveChangesAsync();
    }

    [Test]
    public async Task TheSpartanHeadshot_IsTheNeutralHeadFileWithWhenItWasRendered()
    {
        var images = new XboxImageService(Context);
        var renderedAt = Start.UtcDateTime.AddMinutes(-3);
        await StoreFileAsync("neutral-body", [1], renderedAt);
        var beforeHead = await images.GetSpartanHeadshotVersionAsync(_userId);
        await StoreFileAsync("neutral-head", [9, 9], renderedAt);

        var version = await images.GetSpartanHeadshotVersionAsync(_userId);
        var content = await images.GetSpartanHeadshotAsync(_userId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(beforeHead, Is.Null, "another file is not the headshot");
            Assert.That(version, Is.EqualTo(renderedAt));
            Assert.That(content!.Content, Is.EqualTo(new byte[] { 9, 9 }));
            Assert.That((content.ContentType, content.CheckedAt), Is.EqualTo(("image/png", renderedAt)));
            Assert.That(await images.GetSpartanHeadshotAsync(_userId + 1), Is.Null);
            Assert.That(await images.GetSpartanHeadshotVersionAsync(_userId + 1), Is.Null);
        }
    }

    [TestCase(ProfilePictureChoice.Spartan, "neutral-head")]
    [TestCase(ProfilePictureChoice.NeutralBody, "neutral-body")]
    [TestCase(ProfilePictureChoice.StanceBody, "neutral-body")]
    [TestCase(ProfilePictureChoice.Emblem, null)]
    public async Task TheSpartanPicture_ForAChoice_IsTheNearestRenderedFile(ProfilePictureChoice choice, string? file)
    {
        await StoreFileAsync("neutral-head", [1], Start.UtcDateTime);
        await StoreFileAsync("neutral-body", [2], Start.UtcDateTime);

        var shown = await new XboxImageService(Context).GetSpartanPictureAsync(_userId, choice);

        Assert.That(shown?.Name, Is.EqualTo(file));
    }

    [Test]
    public async Task TheSpartanHeadshot_OfARenderWithNoRenderedAt_IsVersionedByTheEpoch()
    {
        await StoreFileAsync("neutral-head", [9]);

        var content = await new XboxImageService(Context).GetSpartanHeadshotAsync(_userId);

        Assert.That(content!.CheckedAt, Is.EqualTo(DateTime.UnixEpoch));
    }

    [Test]
    public async Task GetUserAndChoiceOfXbox_GivesTheUserTiedToTheAccountAndTheirChoice_DefaultingToSpartan()
    {
        var images = new XboxImageService(Context);

        var known = await images.GetUserAndChoiceOfXboxAsync(500);
        var unknown = await images.GetUserAndChoiceOfXboxAsync(501);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(known, Is.EqualTo((_userId, ProfilePictureChoice.Spartan)));
            Assert.That(unknown, Is.Null);
        }
    }

    [Test]
    public async Task GetUserAndChoiceOfXbox_FollowsTheUsersChoice()
    {
        var user = await Context.Users.SingleAsync(u => u.Id == _userId);
        user.ChooseProfilePicture(ProfilePictureChoice.GamerPicture);
        await Context.SaveChangesAsync();

        Assert.That(await new XboxImageService(Context).GetUserAndChoiceOfXboxAsync(500), Is.EqualTo((_userId, ProfilePictureChoice.GamerPicture)));
    }
}
