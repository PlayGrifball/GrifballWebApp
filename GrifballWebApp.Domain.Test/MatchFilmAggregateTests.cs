using GrifballWebApp.Domain.Halo;

namespace GrifballWebApp.Domain.Test;

/// <summary>
/// A match's theater film, its chunks and the replay decoded from them as one aggregate: saved whole or recorded as
/// unavailable or failed, a failed fetch tried again, and a saved film decoded by each new decoder, through its methods
/// alone, which refuse the moves no film makes.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MatchFilmAggregateTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 20, 0, 0, DateTimeKind.Utc);
    private static readonly FilmFacts Facts = new(41, 0, 461_799);
    private const string Decoder = "film-replay 0.1.0 (filmshell 031e217)";

    private static FilmChunk[] Chunks() =>
        [new FilmChunk(1, 2, [4, 5, 6]), new FilmChunk(0, 1, [1, 2]), new FilmChunk(2, 3, [7])];

    private static MatchFilm Saved() => MatchFilm.Save(Guid.NewGuid(), Now, Facts, Chunks());

    [Test]
    public void Save_Should_KeepTheFilmWithItsChunksInOrder_When_HaloGaveIt()
    {
        var matchID = Guid.NewGuid();

        var film = MatchFilm.Save(matchID, Now, Facts, Chunks());

        using (Assert.EnterMultipleScope())
        {
            Assert.That((film.MatchID, film.State, film.CheckedAt, film.SavedAt, film.Attempts),
                Is.EqualTo((matchID, MatchFilmState.Saved, Now, (DateTime?)Now, 1)));
            Assert.That((film.MajorVersion, film.MinorVersion, film.LengthMs), Is.EqualTo(((int?)41, (int?)0, (int?)461_799)));
            Assert.That((film.ChunkCount, film.Bytes), Is.EqualTo((3, 6L)));
            Assert.That(film.Chunks.Select(c => (c.MatchID, c.Index, c.ChunkType, c.Content.Length)),
                Is.EqualTo(new[] { (matchID, 0, 1, 2), (matchID, 1, 2, 3), (matchID, 2, 3, 1) }));
            Assert.That(film.Chunks.Select(c => c.Film), Is.All.SameAs(film));
            Assert.That((film.ReplayState, film.Replay, film.Decoder), Is.EqualTo((MatchReplayState.NotTried, (MatchReplay?)null, (string?)null)));
            Assert.That((film.RetryAfter, film.Error), Is.EqualTo(((DateTime?)null, (string?)null)));
        }
    }

    [Test]
    public void Save_Should_Throw_When_TheChunksAreNotAWholeFilm()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => MatchFilm.Save(Guid.NewGuid(), Now, Facts, []), Throws.ArgumentException, "No chunks");
            Assert.That(() => MatchFilm.Save(Guid.NewGuid(), Now, Facts, [new FilmChunk(0, 1, [1]), new FilmChunk(2, 2, [2])]),
                Throws.ArgumentException, "Chunk 1 is missing");
            Assert.That(() => MatchFilm.Save(Guid.NewGuid(), Now, Facts, [new FilmChunk(0, 1, [1]), new FilmChunk(1, 2, [])]),
                Throws.ArgumentException, "An empty chunk");
            Assert.That(() => MatchFilm.Save(Guid.NewGuid(), Now, Facts, [new FilmChunk(0, 1, null!)]), Throws.ArgumentException, "A chunk with no content");
            Assert.That(() => MatchFilm.Save(Guid.NewGuid(), Now, null!, Chunks()), Throws.ArgumentNullException);
        }
    }

    [Test]
    public void Unavailable_Should_RecordThatHaloHasNoFilm_When_HaloSaysSo()
    {
        var film = MatchFilm.Unavailable(Guid.NewGuid(), Now);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((film.State, film.CheckedAt, film.Attempts), Is.EqualTo((MatchFilmState.Unavailable, Now, 1)));
            Assert.That((film.SavedAt, film.RetryAfter, film.ChunkCount), Is.EqualTo(((DateTime?)null, (DateTime?)null, 0)));
            Assert.That(film.Chunks, Is.Empty);
        }
    }

    [Test]
    public void Failed_Should_KeepTheReasonAndWhenToTryAgain_When_TheFetchFailed()
    {
        var film = MatchFilm.Failed(Guid.NewGuid(), Now, new string('x', MatchFilm.MaxErrorLength + 20), Now.AddHours(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((film.State, film.CheckedAt, film.Attempts, film.RetryAfter), Is.EqualTo((MatchFilmState.Failed, Now, 1, (DateTime?)Now.AddHours(1))));
            Assert.That(film.Error, Has.Length.EqualTo(MatchFilm.MaxErrorLength), "Cut to what the column holds");
            Assert.That(() => MatchFilm.Failed(Guid.NewGuid(), Now, " ", Now), Throws.ArgumentException, "A failure has a reason");
        }
    }

    [Test]
    public void SaveAfterFailure_Should_KeepTheFilm_When_ALaterTryGotIt()
    {
        var film = MatchFilm.Failed(Guid.NewGuid(), Now, "Halo didn't answer", Now.AddHours(1));

        film.SaveAfterFailure(Now.AddHours(2), Facts, Chunks());

        using (Assert.EnterMultipleScope())
        {
            Assert.That((film.State, film.CheckedAt, film.SavedAt, film.Attempts),
                Is.EqualTo((MatchFilmState.Saved, Now.AddHours(2), (DateTime?)Now.AddHours(2), 2)));
            Assert.That((film.RetryAfter, film.Error), Is.EqualTo(((DateTime?)null, (string?)null)));
            Assert.That(film.Chunks, Has.Count.EqualTo(3));
        }
    }

    [Test]
    public void FailAgain_Should_CountTheTryAndMoveTheRetry_When_ItFailedBefore()
    {
        var film = MatchFilm.Failed(Guid.NewGuid(), Now, "Halo didn't answer", Now.AddHours(1));

        film.FailAgain(Now.AddHours(1), "A chunk was cut short", Now.AddHours(3));

        Assert.That((film.State, film.Attempts, film.Error, film.RetryAfter),
            Is.EqualTo((MatchFilmState.Failed, 2, "A chunk was cut short", (DateTime?)Now.AddHours(3))));
    }

    [Test]
    public void UnavailableAfterFailure_Should_StopTheRetries_When_HaloHasNoFilmAfterAll()
    {
        var film = MatchFilm.Failed(Guid.NewGuid(), Now, "Halo didn't answer", Now.AddHours(1));

        film.UnavailableAfterFailure(Now.AddHours(1));

        Assert.That((film.State, film.Attempts, film.Error, film.RetryAfter),
            Is.EqualTo((MatchFilmState.Unavailable, 2, (string?)null, (DateTime?)null)));
    }

    [Test]
    public void TryingAgain_Should_Throw_When_TheFilmDidNotFail()
    {
        var saved = Saved();
        var unavailable = MatchFilm.Unavailable(Guid.NewGuid(), Now);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => saved.SaveAfterFailure(Now, Facts, Chunks()), Throws.InvalidOperationException, "A saved film doesn't change");
            Assert.That(() => saved.FailAgain(Now, "again", Now), Throws.InvalidOperationException);
            Assert.That(() => saved.UnavailableAfterFailure(Now), Throws.InvalidOperationException);
            Assert.That(() => unavailable.SaveAfterFailure(Now, Facts, Chunks()), Throws.InvalidOperationException, "Halo has none: nothing to try");
            Assert.That(saved.Chunks, Has.Count.EqualTo(3), "Left as it was");
        }
    }

    [Test]
    public void Decode_Should_KeepTheReplayAndNameTheDecoder_When_TheFilmIsSaved()
    {
        var film = Saved();
        var (asset, version) = (Guid.NewGuid(), Guid.NewGuid());

        film.Decode(Now.AddMinutes(1), Decoder, 1, [9, 9, 9], 4000, asset, version);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((film.ReplayState, film.Decoder, film.DecodedAt, film.ReplayError),
                Is.EqualTo((MatchReplayState.Decoded, Decoder, (DateTime?)Now.AddMinutes(1), (string?)null)));
            Assert.That(film.Replay, Is.Not.Null);
            Assert.That((film.Replay!.MatchID, film.Replay.Format, film.Replay.Content.Length, film.Replay.Length),
                Is.EqualTo((film.MatchID, 1, 3, 4000)));
            Assert.That((film.Replay.MapAssetID, film.Replay.MapVersionID), Is.EqualTo(((Guid?)asset, (Guid?)version)));
            Assert.That(film.Replay.Film, Is.SameAs(film));
        }
    }

    [Test]
    public void Decode_Should_ReplaceTheReplay_When_ANewerDecoderReadsTheFilmAgain()
    {
        var film = Saved();
        film.Decode(Now, Decoder, 1, [9, 9, 9], 4000, null, null);
        var first = film.Replay;

        film.Decode(Now.AddDays(1), "film-replay 0.2.0 (filmshell abc)", 2, [8, 8], 3000, null, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(film.Replay, Is.SameAs(first), "The same row, rewritten");
            Assert.That((film.Replay!.Format, film.Replay.Content.Length, film.Replay.Length), Is.EqualTo((2, 2, 3000)));
            Assert.That((film.Decoder, film.DecodedAt), Is.EqualTo(("film-replay 0.2.0 (filmshell abc)", (DateTime?)Now.AddDays(1))));
        }
    }

    [Test]
    public void Decode_Should_Throw_When_ThereIsNoFilmOrNoReplay()
    {
        var saved = Saved();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => MatchFilm.Unavailable(Guid.NewGuid(), Now).Decode(Now, Decoder, 1, [1], 1, null, null),
                Throws.InvalidOperationException, "No film to decode");
            Assert.That(() => MatchFilm.Failed(Guid.NewGuid(), Now, "x", Now).CannotDecode(Now, Decoder, true, null),
                Throws.InvalidOperationException, "No film to decode");
            Assert.That(() => saved.Decode(Now, Decoder, 1, [], 10, null, null), Throws.ArgumentException, "An empty replay");
            Assert.That(() => saved.Decode(Now, Decoder, 1, [1], 0, null, null), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => saved.Decode(Now, " ", 1, [1], 1, null, null), Throws.ArgumentException, "A decoder has a name");
            Assert.That(saved.ReplayState, Is.EqualTo(MatchReplayState.NotTried), "Left as it was");
        }
    }

    [Test]
    public void CannotDecode_Should_RecordTheUnsupportedVersion_When_TheDecoderDoesNotReadIt()
    {
        var film = Saved();

        film.CannotDecode(Now.AddMinutes(1), Decoder, unsupported: true, error: null);

        Assert.That((film.ReplayState, film.Decoder, film.DecodedAt, film.ReplayError, film.Replay),
            Is.EqualTo((MatchReplayState.UnsupportedVersion, Decoder, (DateTime?)Now.AddMinutes(1), (string?)null, (MatchReplay?)null)));
    }

    [Test]
    public void CannotDecode_Should_KeepTheReasonAndTheOlderReplay_When_TheDecoderFailed()
    {
        var film = Saved();
        film.Decode(Now, Decoder, 1, [9, 9, 9], 4000, null, null);

        film.CannotDecode(Now.AddDays(1), "film-replay 0.2.0 (filmshell abc)", unsupported: false, error: "exit code 1: no ticks");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((film.ReplayState, film.Decoder, film.ReplayError),
                Is.EqualTo((MatchReplayState.Failed, "film-replay 0.2.0 (filmshell abc)", "exit code 1: no ticks")));
            Assert.That(film.Replay, Is.Not.Null, "The replay the older decoder made is still there to show");
            Assert.That(() => film.CannotDecode(Now, Decoder, unsupported: false, error: null), Throws.InstanceOf<ArgumentException>(), "A failure has a reason");
        }
    }

    [Test]
    public void GiveCourt_Should_KeepTheCourtWithTheReplay_When_TheMapWasRead()
    {
        var film = Saved();
        var (asset, version) = (Guid.NewGuid(), Guid.NewGuid());
        film.Decode(Now, Decoder, 1, [9], 10, asset, version);

        film.GiveCourt("""{"format":1,"goals":[]}""");
        var kept = film.Replay!.Court;
        // The same film read again by a newer decoder, on the same map: the court stays
        film.Decode(Now.AddDays(1), "film-replay 0.3.0", 1, [8], 10, asset, version);
        var sameMap = film.Replay.Court;
        // Read as another map: its court is another one, to be read again
        film.Decode(Now.AddDays(2), "film-replay 0.4.0", 1, [7], 10, asset, Guid.NewGuid());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(kept, Is.EqualTo("""{"format":1,"goals":[]}"""));
            Assert.That(sameMap, Is.EqualTo(kept));
            Assert.That(film.Replay.Court, Is.Null);
        }
    }

    [Test]
    public void GiveCourt_Should_Throw_When_ThereIsNoReplayOrNoCourt()
    {
        var decoded = Saved();
        decoded.Decode(Now, Decoder, 1, [9], 10, null, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => Saved().GiveCourt("{}"), Throws.InvalidOperationException, "No replay yet");
            Assert.That(() => decoded.GiveCourt(" "), Throws.ArgumentException);
            Assert.That(() => decoded.GiveCourt(new string('x', MatchReplay.MaxCourtLength + 1)), Throws.ArgumentException);
            Assert.That(decoded.Replay!.Court, Is.Null);
        }
    }
}
