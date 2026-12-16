using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Server.MatchDetails;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;

namespace GrifballWebApp.Server.Test;

/// <summary>The endpoint the theater view gets the game's Spartan clips from.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SpartanAnimationsEndpointUnitTests
{
    private readonly ISpartanAnimations _animations = Substitute.For<ISpartanAnimations>();

    private SpartanAnimationsController Controller() =>
        new(_animations) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

    [Test]
    public async Task GetSpartanAnimations_Should_ServeTheClipsWithTheirVersion_When_TheRenderServiceGaveThem()
    {
        _animations.GetAsync("hammer", Arg.Any<CancellationToken>()).Returns(new SpartanAnimationFile([0x67, 0x6C, 0x54, 0x46], "abc123"));
        var controller = Controller();

        var served = await controller.GetSpartanAnimations("hammer", CancellationToken.None) as FileContentResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((served!.ContentType, Convert.ToHexString(served.FileContents)), Is.EqualTo(("model/gltf-binary", "676C5446")));
            // Asked about again within minutes, and answered "not changed" by its tag: never a day-old set of clips
            Assert.That(served.EntityTag?.ToString(), Is.EqualTo("\"abc123\""));
            Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("public, max-age=300"));
        }
    }

    [Test]
    public async Task GetSpartanAnimations_Should_SayToAskAgain_When_TheClipsAreNotReady()
    {
        _animations.GetAsync("sword", Arg.Any<CancellationToken>()).Returns((SpartanAnimationFile?)null);
        var controller = Controller();

        var answer = await controller.GetSpartanAnimations("sword", CancellationToken.None) as ObjectResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer!.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That(controller.Response.Headers.RetryAfter.ToString(), Is.EqualTo("30"));
        }
    }

    [Test]
    public async Task GetSpartanAnimations_Should_BeNotFound_When_TheWeaponClassIsNotOneThereAreClipsFor()
    {
        var answer = await Controller().GetSpartanAnimations("rifle", CancellationToken.None) as ObjectResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            await _animations.DidNotReceiveWithAnyArgs().GetAsync(default!, default);
        }
    }
}
