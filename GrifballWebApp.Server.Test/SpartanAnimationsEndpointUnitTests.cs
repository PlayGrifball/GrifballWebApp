using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Server.MatchDetails;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using NSubstitute;

namespace GrifballWebApp.Server.Test;

/// <summary>The endpoint the theater view gets the game's Spartan clips from: the clips kept in the database.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SpartanAnimationsEndpointUnitTests
{
    private readonly ISpartanClipFiles _clips = Substitute.For<ISpartanClipFiles>();
    private readonly ISpartanClipsNudge _nudge = Substitute.For<ISpartanClipsNudge>();

    private SpartanAnimationsController Controller(string? ifNoneMatch = null)
    {
        var http = new DefaultHttpContext();
        if (ifNoneMatch is not null)
            http.Request.Headers.IfNoneMatch = ifNoneMatch;
        return new(_clips, _nudge) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    private static CourtModelContent Content(params byte[] bytes) => new(new MemoryStream(bytes), () => ValueTask.CompletedTask);

    [Test]
    public async Task GetSpartanAnimations_Should_ServeTheKeptClipsWithTheirVersion()
    {
        _clips.VersionAsync("hammer", Arg.Any<CancellationToken>()).Returns("abc123");
        _clips.OpenAsync("hammer", Arg.Any<CancellationToken>()).Returns(Content(0x67, 0x6C, 0x54, 0x46));
        var controller = Controller();

        var served = await controller.GetSpartanAnimations("hammer", CancellationToken.None) as FileStreamResult;

        using (Assert.EnterMultipleScope())
        {
            using var read = new MemoryStream();
            await served!.FileStream.CopyToAsync(read);
            Assert.That((served.ContentType, Convert.ToHexString(read.ToArray())), Is.EqualTo(("model/gltf-binary", "676C5446")));
            // Asked about again within minutes, and answered "not changed" by its tag: never a day-old set of clips
            Assert.That(served.EntityTag?.ToString(), Is.EqualTo("\"abc123\""));
            Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("public, max-age=300"));
            await _nudge.DidNotReceiveWithAnyArgs().NudgeAsync(default);
        }
    }

    [Test]
    public async Task GetSpartanAnimations_Should_SayNotModifiedWithoutReadingTheFile_When_TheBrowserHasIt()
    {
        _clips.VersionAsync("ball", Arg.Any<CancellationToken>()).Returns("abc123");
        var controller = Controller("\"abc123\"");

        var answer = await controller.GetSpartanAnimations("ball", CancellationToken.None) as StatusCodeResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer!.StatusCode, Is.EqualTo(StatusCodes.Status304NotModified));
            Assert.That(controller.Response.Headers.ETag.ToString(), Is.EqualTo("\"abc123\""));
            await _clips.DidNotReceiveWithAnyArgs().OpenAsync(default!, default);
        }
    }

    [Test]
    public async Task GetSpartanAnimations_Should_SendTheFile_When_TheBrowserHasAnOlderOne()
    {
        _clips.VersionAsync("ball", Arg.Any<CancellationToken>()).Returns("new");
        _clips.OpenAsync("ball", Arg.Any<CancellationToken>()).Returns(Content(1));

        var answer = await Controller("\"old\"").GetSpartanAnimations("ball", CancellationToken.None);

        Assert.That(answer, Is.InstanceOf<FileStreamResult>());
    }

    [Test]
    public async Task GetSpartanAnimations_Should_SayToAskAgainAndRunTheJob_When_NoClipsAreKept()
    {
        _clips.VersionAsync("sword", Arg.Any<CancellationToken>()).Returns((string?)null);
        var controller = Controller();

        var answer = await controller.GetSpartanAnimations("sword", CancellationToken.None) as ObjectResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer!.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That(controller.Response.Headers.RetryAfter.ToString(), Is.EqualTo("30"));
            await _nudge.Received(1).NudgeAsync(Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task GetSpartanAnimations_Should_SayToAskAgain_When_TheFileWentBetweenTheTwoReads()
    {
        _clips.VersionAsync("sword", Arg.Any<CancellationToken>()).Returns("abc");
        _clips.OpenAsync("sword", Arg.Any<CancellationToken>()).Returns((CourtModelContent?)null);
        var controller = Controller();

        var answer = await controller.GetSpartanAnimations("sword", CancellationToken.None) as ObjectResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer!.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That(controller.Response.Headers.ContainsKey(HeaderNames.CacheControl), Is.False, "Not kept by caches");
        }
    }

    [Test]
    public async Task GetSpartanAnimations_Should_ServeTheClipsEverySpartanShares_AndNotAsFirstPersonOnes()
    {
        _clips.VersionAsync("shared", Arg.Any<CancellationToken>()).Returns("s1");
        _clips.OpenAsync("shared", Arg.Any<CancellationToken>()).Returns(Content(1, 2));

        var served = await Controller().GetSpartanAnimations("shared", CancellationToken.None) as FileStreamResult;
        var firstPerson = await Controller().GetFirstPersonAnimations("shared", CancellationToken.None) as ObjectResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(served!.EntityTag?.ToString(), Is.EqualTo("\"s1\""));
            Assert.That(firstPerson!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        }
    }

    [Test]
    public async Task GetFirstPersonAnimations_Should_ServeTheClassesKeptFirstPersonClipsWithTheirVersion()
    {
        _clips.VersionAsync("fp-sword", Arg.Any<CancellationToken>()).Returns("f1");
        _clips.OpenAsync("fp-sword", Arg.Any<CancellationToken>()).Returns(Content(1, 2));
        var controller = Controller();

        var served = await controller.GetFirstPersonAnimations("sword", CancellationToken.None) as FileStreamResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((served!.ContentType, served.EntityTag?.ToString()), Is.EqualTo(("model/gltf-binary", "\"f1\"")));
            Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("public, max-age=300"));
            await _clips.DidNotReceive().OpenAsync("sword", Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task GetFirstPersonAnimations_Should_SayToAskAgainAndRunTheJob_When_NoneAreKept()
    {
        _clips.VersionAsync("fp-ball", Arg.Any<CancellationToken>()).Returns((string?)null);
        var controller = Controller();

        var answer = await controller.GetFirstPersonAnimations("ball", CancellationToken.None) as ObjectResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer!.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That(controller.Response.Headers.RetryAfter.ToString(), Is.EqualTo("30"));
            await _nudge.Received(1).NudgeAsync(Arg.Any<CancellationToken>());
        }
    }

    [TestCase("rifle")]
    [TestCase("fp-hammer")]
    [TestCase("ball-model")]
    public async Task GetFirstPersonAnimations_Should_SayNotFound_When_ItIsNoWeaponClass(string weaponClass)
    {
        var answer = await Controller().GetFirstPersonAnimations(weaponClass, CancellationToken.None) as ObjectResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            await _clips.DidNotReceiveWithAnyArgs().VersionAsync(default!, default);
        }
    }

    [Test]
    public async Task GetThrusterModel_Should_ServeTheKeptModel_AndSayToAskAgain_When_NoneIsKept()
    {
        var none = await Controller().GetThrusterModel(CancellationToken.None) as ObjectResult;
        _clips.VersionAsync("thruster-model", Arg.Any<CancellationToken>()).Returns("7a57");
        _clips.OpenAsync("thruster-model", Arg.Any<CancellationToken>()).Returns(Content(1, 2));

        var served = await Controller().GetThrusterModel(CancellationToken.None) as FileStreamResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(none!.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That((served!.ContentType, served.EntityTag?.ToString()), Is.EqualTo(("model/gltf-binary", "\"7a57\"")));
        }
    }

    [Test]
    public async Task GetReplaySounds_Should_ServeTheKeptSounds_AndSayToAskAgain_When_NoneIsKept()
    {
        var none = await Controller().GetReplaySounds(CancellationToken.None) as ObjectResult;
        _clips.VersionAsync("sounds", Arg.Any<CancellationToken>()).Returns("50d5");
        _clips.OpenAsync("sounds", Arg.Any<CancellationToken>()).Returns(Content(1, 2));

        var served = await Controller().GetReplaySounds(CancellationToken.None) as FileStreamResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(none!.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That((served!.ContentType, served.EntityTag?.ToString()), Is.EqualTo(("model/gltf-binary", "\"50d5\"")));
        }
    }

    [Test]
    public async Task GetReplayMedals_Should_ServeTheKeptMedals_AndSayToAskAgain_When_NoneIsKept()
    {
        var none = await Controller().GetReplayMedals(CancellationToken.None) as ObjectResult;
        _clips.VersionAsync("medals", Arg.Any<CancellationToken>()).Returns("3eda");
        _clips.OpenAsync("medals", Arg.Any<CancellationToken>()).Returns(Content(1, 2));

        var served = await Controller().GetReplayMedals(CancellationToken.None) as FileStreamResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(none!.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That((served!.ContentType, served.EntityTag?.ToString()), Is.EqualTo(("model/gltf-binary", "\"3eda\"")));
        }
    }

    [Test]
    public async Task GetBallModel_Should_ServeTheKeptBallModelWithItsVersion()
    {
        _clips.VersionAsync("ball-model", Arg.Any<CancellationToken>()).Returns("b411");
        _clips.OpenAsync("ball-model", Arg.Any<CancellationToken>()).Returns(Content(1, 2));
        var controller = Controller();

        var served = await controller.GetBallModel(CancellationToken.None) as FileStreamResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((served!.ContentType, served.EntityTag?.ToString()), Is.EqualTo(("model/gltf-binary", "\"b411\"")));
            Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("public, max-age=300"));
        }
    }

    [Test]
    public async Task GetBallModel_Should_SayToAskAgainAndRunTheJob_When_NoneIsKept()
    {
        _clips.VersionAsync("ball-model", Arg.Any<CancellationToken>()).Returns((string?)null);
        var controller = Controller();

        var answer = await controller.GetBallModel(CancellationToken.None) as ObjectResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer!.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That(controller.Response.Headers.RetryAfter.ToString(), Is.EqualTo("30"));
            await _nudge.Received(1).NudgeAsync(Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task GetSpartanAnimations_Should_BeNotFound_When_TheWeaponClassIsNotOneThereAreClipsFor()
    {
        var answer = await Controller().GetSpartanAnimations("rifle", CancellationToken.None) as ObjectResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            await _clips.DidNotReceiveWithAnyArgs().VersionAsync(default!, default);
        }
    }
}
