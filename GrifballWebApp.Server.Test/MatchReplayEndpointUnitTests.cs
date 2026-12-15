using System.IO.Compression;
using System.Text;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Server.MatchDetails;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Test;

/// <summary>The match page's replay: the flag on the match's details and the replay file's endpoint (as kept, or
/// decompressed for a client that doesn't read Brotli); over a temp-file SQLite database.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MatchReplayEndpointUnitTests : SqliteGrifballContextFixture
{
    private static readonly DateTime DecodedAt = new(2026, 12, 15, 20, 0, 0, DateTimeKind.Utc);
    private static readonly byte[] Replay = Encoding.UTF8.GetBytes("""{"format":1,"lives":[]}""");

    private static byte[] Compress(byte[] bytes)
    {
        using var output = new MemoryStream();
        using (var brotli = new BrotliStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            brotli.Write(bytes);
        return output.ToArray();
    }

    /// <summary>A match with a saved film, decoded when <paramref name="decoded"/>.</summary>
    private async Task<Guid> AddMatchAsync(bool decoded = true)
    {
        var match = Match.Seed(Guid.NewGuid(), startTime: DecodedAt.AddHours(-2), duration: TimeSpan.FromMinutes(10));
        match.AddTeam(0, 5, Outcomes.Won);
        Db.Matches.Add(match);
        var film = MatchFilm.Save(match.MatchID, DecodedAt.AddHours(-1), new FilmFacts(41, 0, 600_000), [new FilmChunk(0, 1, [1, 2, 3])]);
        if (decoded)
            film.Decode(DecodedAt, "film-replay 0.1.0", 1, Compress(Replay), Replay.Length, null, null);
        Db.MatchFilms.Add(film);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        return match.MatchID;
    }

    private MatchDetailsController Controller(string? acceptEncoding = "gzip, deflate, br")
    {
        var http = new DefaultHttpContext();
        if (acceptEncoding is not null)
            http.Request.Headers.AcceptEncoding = acceptEncoding;
        return new MatchDetailsController(new MatchDetailsService(Db), new MatchReplayService(Db)) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    [Test]
    public async Task GetMatchDetails_Should_NameTheReplay_When_TheMatchHasOne()
    {
        var with = await AddMatchAsync();
        var without = await AddMatchAsync(decoded: false);

        var decoded = (await Controller().GetMatchDetails(with, CancellationToken.None)).Value!;
        var undecoded = (await Controller().GetMatchDetails(without, CancellationToken.None)).Value!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(decoded.Replay, Is.EqualTo(new MatchDetailsReplayDto { Format = 1, DecodedAt = DecodedAt }));
            Assert.That(undecoded.Replay, Is.Null, "A film not decoded yet is no replay");
        }
    }

    [Test]
    public async Task GetMatchReplay_Should_SendTheFileAsKept_When_TheClientReadsBrotli()
    {
        var matchID = await AddMatchAsync();
        var controller = Controller();

        var result = await controller.GetMatchReplay(matchID, DecodedAt.ToString("O"), CancellationToken.None);

        var file = result as FileContentResult;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(file, Is.Not.Null);
            Assert.That(file!.ContentType, Is.EqualTo("application/json"));
            Assert.That(file.FileContents, Is.EqualTo(Compress(Replay)));
            Assert.That(controller.Response.Headers.ContentEncoding.ToString(), Is.EqualTo("br"));
            Assert.That(controller.Response.Headers.Vary.ToString(), Is.EqualTo("Accept-Encoding"));
            Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("public, max-age=31536000, immutable"), "Named by its decode: kept for good");
        }
    }

    [TestCase(null)]
    [TestCase("gzip, deflate")]
    [TestCase("gzip, br;q=0")]
    public async Task GetMatchReplay_Should_SendTheFileDecompressed_When_TheClientDoesNotReadBrotli(string? acceptEncoding)
    {
        var matchID = await AddMatchAsync();
        var controller = Controller(acceptEncoding);

        var result = await controller.GetMatchReplay(matchID, null, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((result as FileContentResult)!.FileContents, Is.EqualTo(Replay));
            Assert.That(controller.Response.Headers.ContentEncoding.ToString(), Is.Empty);
            Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("public, max-age=300"), "No version named: kept a few minutes");
        }
    }

    [Test]
    public async Task GetMatchReplay_Should_Answer404_When_TheMatchHasNoReplay()
    {
        var undecoded = await AddMatchAsync(decoded: false);

        var noReplay = await Controller().GetMatchReplay(undecoded, null, CancellationToken.None);
        var noMatch = await Controller().GetMatchReplay(Guid.NewGuid(), null, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((noReplay as ObjectResult)!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That((noMatch as ObjectResult)!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        }
    }

    [Test]
    public void IsDecodeOf_Should_BeTrueOnlyForThisDecodesTime()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(MatchDetailsController.IsDecodeOf(DecodedAt.ToString("O"), DecodedAt), Is.True);
            Assert.That(MatchDetailsController.IsDecodeOf(DecodedAt.AddSeconds(1).ToString("O"), DecodedAt), Is.False, "Another decode's address");
            Assert.That(MatchDetailsController.IsDecodeOf("nope", DecodedAt), Is.False);
            Assert.That(MatchDetailsController.IsDecodeOf(null, DecodedAt), Is.False);
        }
    }
}
