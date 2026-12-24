using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Server.Profile;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SpartanPicturesControllerUnitTests
{
    private static readonly byte[] First = [1, 2, 3], Second = [4, 5];

    private sealed class Pictures : ISpartanPictures
    {
        public Task<SpartanModelPicture?> GetAsync(string id, CancellationToken ct)
            => Task.FromResult(new[] { First, Second }.Where(p => SpartanPicture.IdOf(p) == id).Select(p => new SpartanModelPicture(id, "image/webp", p)).FirstOrDefault());
    }

    private readonly MemoryStream _body = new();

    private SpartanPicturesController Controller()
    {
        var http = new DefaultHttpContext();
        http.Response.Body = _body;
        return new SpartanPicturesController(new Pictures()) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    [Test]
    public async Task One_GivesThePicture_ForTheBrowserToKeepForGood()
    {
        var controller = Controller();

        var file = await controller.One(SpartanPicture.IdOf(First), CancellationToken.None) as FileContentResult;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((file!.FileContents, file.ContentType), Is.EqualTo((First, "image/webp")));
            Assert.That(controller.Response.Headers.CacheControl.ToString(), Does.Contain("immutable"));
        }
    }

    [TestCase("nonsense")]
    [TestCase("00000000000000000000000000000000")]
    public async Task One_NotFound_ForNoPicture(string id)
        => Assert.That((await Controller().One(id, CancellationToken.None) as ObjectResult)!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));

    [Test]
    public async Task Pack_GivesEachPicture_InTheOrderAsked_ItsLengthFirst()
    {
        var ids = string.Join(',', SpartanPicture.IdOf(Second), SpartanPicture.IdOf([9]), SpartanPicture.IdOf(First));

        await Controller().Pack(ids, CancellationToken.None);

        Assert.That(_body.ToArray(), Is.EqualTo(new byte[] { 2, 0, 0, 0, 4, 5, 0, 0, 0, 0, 3, 0, 0, 0, 1, 2, 3 }), "a length of 0 for the one that is gone");
    }

    [Test]
    public async Task Pack_BadRequest_ForTooMany_OrForWhatIsNoId()
    {
        var tooMany = string.Join(',', Enumerable.Repeat(SpartanPicture.IdOf(First), SpartanPicturesController.MostInAPack + 1));

        foreach (var ids in new[] { tooMany, "", "x", SpartanPicture.IdOf(First) + "," })
            Assert.That((await Controller().Pack(ids, CancellationToken.None) as ObjectResult)!.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest), ids.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
