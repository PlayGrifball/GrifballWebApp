using System.IO.Compression;
using System.Text;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Server.MatchDetails;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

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
            Assert.That(decoded.Replay, Is.EqualTo(new MatchDetailsReplayDto { Format = 1, DecodedAt = DecodedAt }), "No court yet");
            Assert.That(undecoded.Replay, Is.Null, "A film not decoded yet is no replay");
        }
    }

    [Test]
    public async Task GetMatchDetails_Should_GiveTheCourt_When_TheReplaysMapWasRead()
    {
        var matchID = await AddMatchAsync();
        var film = await Db.MatchFilms.Include(f => f.Replay).FirstAsync(f => f.MatchID == matchID);
        film.GiveCourt("""
            {"format":1,"level":"fo11_blank","objects":2024,
             "goals":[{"team":0,"at":[-140.0,0.02,499.8],"radius":5.0},{"team":1,"at":[140.0,0.0,499.8],"radius":5.0},{"at":[1,2,3]},{"team":1,"at":[1,2]}],
             "ball":[0.0,0.01,499.8],
             "spawns":[{"team":0,"at":[-140.0,-49.99,500.28]},{"team":1,"at":[140.0,20.01,500.26],"initial":true},{"team":"x","at":[1,2,3]},7]}
            """);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        var court = (await Controller().GetMatchDetails(matchID, CancellationToken.None)).Value!.Replay!.Court!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(court.Goals, Is.EqualTo(new[]
            {
                new MatchReplayGoalDto { Team = 0, X = -140, Y = 0.02, Z = 499.8, Radius = 5 },
                new MatchReplayGoalDto { Team = 1, X = 140, Y = 0, Z = 499.8, Radius = 5 },
            }), "A goal without a team or a whole position is left out");
            Assert.That(court.Ball, Is.EqualTo(new MatchReplaySpotDto { X = 0, Y = 0.01, Z = 499.8 }));
            Assert.That(court.Spawns, Is.EqualTo(new[]
            {
                new MatchReplaySpawnDto { Team = 0, X = -140, Y = -49.99, Z = 500.28, Initial = false },
                new MatchReplaySpawnDto { Team = 1, X = 140, Y = 20.01, Z = 500.26, Initial = true },
            }));
        }
    }

    [Test]
    public async Task GetMatchDetails_Should_NameTheMap_WithItsAuthorsGamertag_OnceHalosMapServiceWasRead()
    {
        var (asset, version, latest) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var match = Match.Seed(Guid.NewGuid(), startTime: DecodedAt.AddHours(-2), duration: TimeSpan.FromMinutes(10));
        match.AddTeam(0, 5, Outcomes.Won);
        Db.Matches.Add(match);
        var film = MatchFilm.Save(match.MatchID, DecodedAt.AddHours(-1), new FilmFacts(41, 0, 600_000), [new FilmChunk(0, 1, [1])]);
        film.Decode(DecodedAt, "film-replay 0.2.0", 1, Compress(Replay), Replay.Length, asset, version);
        Db.MatchFilms.Add(film);
        await Db.SaveChangesAsync();

        var unread = (await Controller().GetMatchDetails(match.MatchID, CancellationToken.None)).Value!.Replay!;
        Db.MapInfos.Add(MapInfo.Unread(asset, version, DecodedAt, "the map service answered 404", DecodedAt.AddHours(6)));
        await Db.SaveChangesAsync();
        var failed = (await Controller().GetMatchDetails(match.MatchID, CancellationToken.None)).Value!.Replay!;
        Db.MapInfos.Remove(await Db.MapInfos.SingleAsync());
        Db.MapInfos.Add(MapInfo.Read(asset, version, DecodedAt, "Grifball Court", "A court", "xuid(2535400000000042)", latest));
        Db.XboxUsers.Add(XboxUser.FromXbox(2535400000000042, "Sgt Grif"));
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        var map = (await Controller().GetMatchDetails(match.MatchID, CancellationToken.None)).Value!.Replay!.Map;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(unread.Map, Is.Null, "Not read yet");
            Assert.That(failed.Map, Is.Null, "Not found: no name to show");
            Assert.That((map!.Name, map.Description, map.AuthorGamertag, map.IsLatestVersion), Is.EqualTo(("Grifball Court", "A court", "Sgt Grif", (bool?)false)));
            Assert.That(map.WaypointUrl, Is.EqualTo(MapInfo.WaypointPage + asset.ToString("D")));
            Assert.That(map.ThumbnailUrl, Does.EndWith($"{asset:D}/{version:D}/images/thumbnail.jpg"));
        }
    }

    [Test]
    public async Task DescribeMapAsync_Should_LeaveTheAuthorOut_When_TheSiteDoesNotKnowTheirXboxAccount()
    {
        var (asset, version) = (Guid.NewGuid(), Guid.NewGuid());
        Db.MapInfos.Add(MapInfo.Read(asset, version, DecodedAt, "Court", null, "xuid(77)", null));
        Db.MapInfos.Add(MapInfo.Read(version, asset, DecodedAt, "Other", null, "aaid(5)", null));
        await Db.SaveChangesAsync();

        var unknown = await new MatchReplayService(Db).DescribeMapAsync(asset, version);
        var notAPlayer = await new MatchReplayService(Db).DescribeMapAsync(version, asset);

        Assert.That((unknown!.AuthorGamertag, unknown.IsLatestVersion, notAPlayer!.AuthorGamertag), Is.EqualTo(((string?)null, (bool?)null, (string?)null)));
    }

    [Test]
    public async Task GetMatchDetails_Should_NameTheMode_OrSayItIsNoLongerPublished_OnceHalosServiceWasAsked()
    {
        var (asset, version, latest) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var match = Match.Seed(Guid.NewGuid(), startTime: DecodedAt.AddHours(-2), duration: TimeSpan.FromMinutes(10));
        match.AddTeam(0, 5, Outcomes.Won);
        match.GiveGameVariant(asset, version);
        Db.Matches.Add(match);
        var noVariant = Match.Seed(Guid.NewGuid(), startTime: DecodedAt.AddHours(-2), duration: TimeSpan.FromMinutes(10));
        noVariant.AddTeam(0, 5, Outcomes.Won);
        Db.Matches.Add(noVariant);
        await Db.SaveChangesAsync();

        var unasked = (await Controller().GetMatchDetails(match.MatchID, CancellationToken.None)).Value!.Mode;
        Db.ModeInfos.Add(ModeInfo.Unread(asset, version, DecodedAt, "the game mode service answered 404", DecodedAt.AddHours(6)));
        await Db.SaveChangesAsync();
        var takenDown = (await Controller().GetMatchDetails(match.MatchID, CancellationToken.None)).Value!.Mode;
        Db.ModeInfos.Remove(await Db.ModeInfos.SingleAsync());
        Db.ModeInfos.Add(ModeInfo.Read(asset, version, DecodedAt, "AGLA | Octane Grifball", "Competitive", "xuid(2535400000000042)", latest));
        Db.XboxUsers.Add(XboxUser.FromXbox(2535400000000042, "Sgt Grif"));
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        var mode = (await Controller().GetMatchDetails(match.MatchID, CancellationToken.None)).Value!.Mode;
        var none = (await Controller().GetMatchDetails(noVariant.MatchID, CancellationToken.None)).Value!.Mode;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(unasked, Is.Null, "Not asked yet");
            Assert.That(none, Is.Null, "A match with no game variant");
            Assert.That((takenDown!.Published, takenDown.AssetID, takenDown.Name, takenDown.WaypointUrl), Is.EqualTo((false, asset, (string?)null, (string?)null)), "Taken down: no page to link");
            Assert.That((mode!.Published, mode.AssetID, mode.Name, mode.Description, mode.AuthorGamertag, mode.IsLatestVersion),
                Is.EqualTo((true, asset, (string?)"AGLA | Octane Grifball", (string?)"Competitive", (string?)"Sgt Grif", (bool?)false)));
            Assert.That(mode.WaypointUrl, Is.EqualTo(ModeInfo.WaypointPage + asset.ToString("D")));
        }
    }

    [Test]
    public async Task GetMapCourtModel_Should_ServeTheModel_AndTheDetailsSayThereIsOne_When_TheMapHasIt()
    {
        var (asset, version) = (Guid.NewGuid(), Guid.NewGuid());
        var match = Match.Seed(Guid.NewGuid(), startTime: DecodedAt.AddHours(-2), duration: TimeSpan.FromMinutes(10));
        match.AddTeam(0, 5, Outcomes.Won);
        Db.Matches.Add(match);
        var film = MatchFilm.Save(match.MatchID, DecodedAt.AddHours(-1), new FilmFacts(41, 0, 600_000), [new FilmChunk(0, 1, [1])]);
        film.Decode(DecodedAt, "film-replay 0.2.0", 1, Compress(Replay), Replay.Length, asset, version);
        Db.MatchFilms.Add(film);
        var rendering = MapCourtModel.Request(asset, version, DecodedAt, "render-1", "v1 radius 1000");
        Db.MapCourtModels.Add(rendering);
        await Db.SaveChangesAsync();
        var files = new CourtModelFiles(Db);

        var before = (await Controller().GetMatchDetails(match.MatchID, CancellationToken.None)).Value!.Replay!;
        var none = await Controller().GetMapCourtModel(asset, version, files, CancellationToken.None);
        rendering.Finish(DecodedAt.AddMinutes(1), [0x67, 0x6C, 0x54, 0x46, 9], 169, 12);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        var after = (await Controller().GetMatchDetails(match.MatchID, CancellationToken.None)).Value!.Replay!;
        var controller = Controller();
        var served = await controller.GetMapCourtModel(asset, version, files, CancellationToken.None) as FileStreamResult;
        using var sent = new MemoryStream();
        await served!.FileStream.CopyToAsync(sent);
        await served.FileStream.DisposeAsync();
        var tag = $"\"{DecodedAt.AddMinutes(1).Ticks:x}\"";

        using (Assert.EnterMultipleScope())
        {
            Assert.That((before.MapAssetID, before.MapVersionID, before.HasCourtModel), Is.EqualTo(((Guid?)asset, (Guid?)version, false)), "Still being rendered");
            Assert.That((none as ObjectResult)!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(after.HasCourtModel, Is.True);
            Assert.That((served.ContentType, sent.ToArray()), Is.EqualTo(("model/gltf-binary", new byte[] { 0x67, 0x6C, 0x54, 0x46, 9 })));
            // Named by when it was made, and asked about again within minutes: a model made again reaches every viewer
            Assert.That(served.EntityTag?.ToString(), Is.EqualTo(tag));
            Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("public, max-age=300"));
            Assert.That((await Controller().GetMapCourtModel(Guid.NewGuid(), version, files, CancellationToken.None) as ObjectResult)!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        }
    }

    [Test]
    public async Task GetMapCourtModel_Should_GiveAPhoneTheCopy_UnderATagOfItsOwn()
    {
        var (asset, version) = (Guid.NewGuid(), Guid.NewGuid());
        var model = MapCourtModel.Request(asset, version, DecodedAt, "render-1", "v1 radius 1000");
        model.Finish(DecodedAt.AddMinutes(1), [0x67, 0x6C, 0x54, 0x46, 9], 169, 12, [0x67, 0x6C, 0x54, 0x46, 1]);
        Db.MapCourtModels.Add(model);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        var files = new CourtModelFiles(Db);
        var court = $"\"{DecodedAt.AddMinutes(1).Ticks:x}\"";
        var has = Controller();
        // The browser has the court: that is not the copy
        has.Request.Headers.IfNoneMatch = court;

        var served = await has.GetMapCourtModel(asset, version, files, CancellationToken.None, phone: true) as FileStreamResult;
        using var sent = new MemoryStream();
        await served!.FileStream.CopyToAsync(sent);
        await served.FileStream.DisposeAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sent.ToArray(), Is.EqualTo(new byte[] { 0x67, 0x6C, 0x54, 0x46, 1 }));
            Assert.That(served.EntityTag?.ToString(), Is.EqualTo($"\"{DecodedAt.AddMinutes(1).Ticks:x}-phone\""));
        }
    }

    [Test]
    public async Task GetMapCourtModel_Should_SayNotChanged_WithoutReadingTheFile_When_TheBrowserHasIt()
    {
        var (asset, version) = (Guid.NewGuid(), Guid.NewGuid());
        var model = MapCourtModel.Request(asset, version, DecodedAt, "render-1", "v1 radius 1000");
        model.Finish(DecodedAt.AddMinutes(1), [0x67, 0x6C, 0x54, 0x46, 9], 169, 12);
        Db.MapCourtModels.Add(model);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        var files = Substitute.For<ICourtModelFiles>();
        var tag = $"\"{DecodedAt.AddMinutes(1).Ticks:x}\"";
        var has = Controller();
        has.Request.Headers.IfNoneMatch = tag;
        var hasOlder = Controller();
        hasOlder.Request.Headers.IfNoneMatch = "\"older\"";

        var unchanged = await has.GetMapCourtModel(asset, version, files, CancellationToken.None);
        // The model went between the two looks at it (a substitute opens nothing)
        var gone = await hasOlder.GetMapCourtModel(asset, version, files, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((unchanged as StatusCodeResult)!.StatusCode, Is.EqualTo(StatusCodes.Status304NotModified));
            Assert.That(has.Response.Headers.ETag.ToString(), Is.EqualTo(tag));
            Assert.That((gone as ObjectResult)!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            await files.Received(1).OpenAsync(asset, version, false, Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public void ReadCourt_Should_GiveNone_When_ThereIsNoCourtOrItIsNotOne()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(MatchReplayService.ReadCourt(null), Is.Null);
            Assert.That(MatchReplayService.ReadCourt(" "), Is.Null);
            Assert.That(MatchReplayService.ReadCourt("not json"), Is.Null);
            Assert.That(MatchReplayService.ReadCourt("[1]"), Is.Null);
            var empty = MatchReplayService.ReadCourt("""{"goals":7,"ball":["a",1,2],"spawns":[{"team":0,"at":[1,"b",3]}]}""")!;
            Assert.That((empty.Goals.Length, empty.Ball, empty.Spawns.Length), Is.EqualTo((0, (MatchReplaySpotDto?)null, 0)), "A map that is no court");
            Assert.That(MatchReplayService.ReadCourt("""{"goals":[{"team":0,"at":[1,2,3]}]}""")!.Goals[0].Radius, Is.Zero);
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
