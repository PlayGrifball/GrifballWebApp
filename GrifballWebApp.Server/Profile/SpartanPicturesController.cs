using System.Buffers.Binary;
using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Domain.Players;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Profile;

/// <summary>The pictures rendered Spartans share (their armor coatings'), which their models name instead of holding.</summary>
[ApiController]
public class SpartanPicturesController(ISpartanPictures pictures) : ControllerBase
{
    /// <summary>The most pictures one pack holds: their ids still fit in an address.</summary>
    internal const int MostInAPack = 100;

    internal const string PackType = "application/octet-stream";

    /// <summary>One shared picture, as a model's file names it. Its id is of its content: a browser keeps it for good.</summary>
    [AllowAnonymous]
    [HttpGet("spartan-pictures/{id}", Name = "GetSpartanPicture")]
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, "image/webp", "image/png", "image/jpeg")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> One([FromRoute] string id, CancellationToken ct)
    {
        if (!SpartanPicture.IsId(id) || await pictures.GetAsync(id, ct) is not { } picture)
            return this.NotFoundProblem("There is no such picture");
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return File(picture.Content, picture.ContentType);
    }

    /// <summary>
    /// Many shared pictures in one answer, so eight Spartans take a few requests and not hundreds: for each of
    /// <paramref name="ids"/> (separated by commas, 100 at most), in the order asked, its length in bytes (four, little
    /// endian) and its bytes; a length of 0 for one that is gone. The page keeps each by its id, so the pack itself is
    /// not kept.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("spartan-pictures", Name = "GetSpartanPictures")]
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, PackType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> Pack([FromQuery] string ids, CancellationToken ct)
    {
        var asked = ids.Split(',');
        if (asked.Length > MostInAPack || !asked.All(SpartanPicture.IsId))
            return this.BadRequestProblem($"Name 1 to {MostInAPack} pictures by their ids");
        Response.ContentType = PackType;
        Response.Headers.CacheControl = "no-store";
        var length = new byte[4];
        // One at a time from the database to the answer: a pack is megabytes
        foreach (var id in asked)
        {
            var content = (await pictures.GetAsync(id, ct))?.Content ?? [];
            BinaryPrimitives.WriteInt32LittleEndian(length, content.Length);
            await Response.Body.WriteAsync(length, ct);
            await Response.Body.WriteAsync(content, ct);
        }
        return new EmptyResult();
    }
}
