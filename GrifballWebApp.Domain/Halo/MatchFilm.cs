using GrifballWebApp.Domain.Shared;
using System.Linq.Expressions;

namespace GrifballWebApp.Domain.Halo;

/// <summary>
/// The theater film of a match, as the film job got it from Halo: the root of its chunks (<see cref="MatchFilmChunk"/>,
/// the film itself, kept as downloaded so it can be decoded again by a newer decoder) and of the replay decoded from them
/// (<see cref="MatchReplay"/>, what the replay viewers draw).
/// <list type="bullet">
/// <item>saved with its chunks (<see cref="Save"/>), or recorded as one Halo doesn't have (<see cref="Unavailable"/>) or
/// couldn't be fetched yet (<see cref="Failed"/>, tried again after <see cref="RetryAfter"/>);</item>
/// <item>decoded (<see cref="Decode"/>), or recorded as one the decoder can't read yet (<see cref="CannotDecode"/>):
/// both name the decoder, so a newer one tries the film again.</item>
/// </list>
/// Bookkeeping of the film job with whole files, so no history is kept.
/// </summary>
[AggregateRoot]
public class MatchFilm
{
    public const int MaxErrorLength = 500;
    public const int MaxDecoderLength = 100;

    /// <summary>For EF. A film begins through <see cref="Save"/>, <see cref="Unavailable"/> or <see cref="Failed"/>.</summary>
    private MatchFilm() { }

    /// <summary>The match's film as Halo gave it: its manifest's facts and every chunk, in order.</summary>
    public static MatchFilm Save(Guid matchID, DateTime now, FilmFacts facts, IEnumerable<FilmChunk> chunks)
    {
        var film = new MatchFilm { MatchID = matchID };
        film.Keep(now, facts, chunks);
        return film;
    }

    /// <summary>Halo has no film for the match (any more): nothing to try again.</summary>
    public static MatchFilm Unavailable(Guid matchID, DateTime now) => new()
    {
        MatchID = matchID,
        State = MatchFilmState.Unavailable,
        CheckedAt = now,
        Attempts = 1,
    };

    /// <summary>The film couldn't be fetched this time (Halo not answering, a chunk cut short, a game still being
    /// recorded): tried again once <paramref name="retryAfter"/> has passed.</summary>
    public static MatchFilm Failed(Guid matchID, DateTime now, string error, DateTime retryAfter)
    {
        var film = new MatchFilm { MatchID = matchID };
        film.Fail(now, error, retryAfter);
        return film;
    }

    public Guid MatchID { get; private set; }
    public MatchFilmState State { get; private set; }
    /// <summary>When Halo was last asked for the film.</summary>
    public DateTime CheckedAt { get; private set; }
    /// <summary>How many times Halo was asked.</summary>
    public int Attempts { get; private set; }
    /// <summary>When a failed fetch is tried again (State Failed).</summary>
    public DateTime? RetryAfter { get; private set; }
    /// <summary>Why the last fetch failed (State Failed).</summary>
    public string? Error { get; private set; }

    /// <summary>When the chunks were saved; null until they are.</summary>
    public DateTime? SavedAt { get; private set; }
    /// <summary>The film format's version, from Halo's manifest: what decides whether a decoder can read it.</summary>
    public int? MajorVersion { get; private set; }
    public int? MinorVersion { get; private set; }
    /// <summary>The film's length in milliseconds, from Halo's manifest.</summary>
    public int? LengthMs { get; private set; }
    public int ChunkCount { get; private set; }
    /// <summary>The size of all its chunks together, as downloaded.</summary>
    public long Bytes { get; private set; }

    public MatchReplayState ReplayState { get; private set; }
    /// <summary>The decoder that last tried the film (its name, version and reader, as it reports them): a film is tried
    /// again when the decoder in use is another one.</summary>
    public string? Decoder { get; private set; }
    /// <summary>When the decoder last tried the film.</summary>
    public DateTime? DecodedAt { get; private set; }
    /// <summary>Why the decoder couldn't make a replay (ReplayState Failed).</summary>
    public string? ReplayError { get; private set; }

    public Match Match { get; private set; } = null!;

    // Read-only: only Save adds chunks (EF uses the field)
    public IReadOnlyCollection<MatchFilmChunk> Chunks => _chunks;
    private readonly List<MatchFilmChunk> _chunks = [];

    public MatchReplay? Replay { get; private set; }

    /// <summary>Fetched and kept: what the decoder reads.</summary>
    public static readonly Expression<Func<MatchFilm, bool>> IsSaved = f => f.State == MatchFilmState.Saved;

    /// <summary>
    /// The film fetched on a later try, for one that failed before. A film that is saved, or that Halo doesn't have, stays
    /// as it is: a match's film doesn't change.
    /// </summary>
    public void SaveAfterFailure(DateTime now, FilmFacts facts, IEnumerable<FilmChunk> chunks)
    {
        RequireFailed();
        Keep(now, facts, chunks);
    }

    /// <summary>Halo has no film after all, for one that failed before.</summary>
    public void UnavailableAfterFailure(DateTime now)
    {
        RequireFailed();
        State = MatchFilmState.Unavailable;
        CheckedAt = now;
        Attempts++;
        RetryAfter = null;
        Error = null;
    }

    /// <summary>Another try that failed, for one that failed before.</summary>
    public void FailAgain(DateTime now, string error, DateTime retryAfter)
    {
        RequireFailed();
        Fail(now, error, retryAfter);
    }

    /// <summary>
    /// The replay <paramref name="decoder"/> made from the chunks (<paramref name="content"/>: the replay file, compressed
    /// as <see cref="MatchReplay.ContentEncoding"/>), replacing the one an older decoder made.
    /// </summary>
    public void Decode(DateTime now, string decoder, int format, byte[] content, int length, Guid? mapAssetID, Guid? mapVersionID)
    {
        RequireSaved();
        ArgumentException.ThrowIfNullOrWhiteSpace(decoder);
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length == 0)
            throw new ArgumentException("A replay has content", nameof(content));
        if (length <= 0)
            throw new ArgumentOutOfRangeException(nameof(length), length, "A replay's length before compression is positive");
        if (Replay is null)
            Replay = new MatchReplay(this, format, content, length, mapAssetID, mapVersionID);
        else
            Replay.Replace(format, content, length, mapAssetID, mapVersionID);
        ReplayState = MatchReplayState.Decoded;
        Decoder = Shorten(decoder, MaxDecoderLength);
        DecodedAt = now;
        ReplayError = null;
    }

    /// <summary>
    /// <paramref name="decoder"/> can't read the film: its format's version is one it doesn't know
    /// (<paramref name="unsupported"/>), or it failed with <paramref name="error"/>. A replay an older decoder made stays.
    /// A newer decoder tries again.
    /// </summary>
    public void CannotDecode(DateTime now, string decoder, bool unsupported, string? error)
    {
        RequireSaved();
        ArgumentException.ThrowIfNullOrWhiteSpace(decoder);
        if (!unsupported)
            ArgumentException.ThrowIfNullOrWhiteSpace(error);
        ReplayState = unsupported ? MatchReplayState.UnsupportedVersion : MatchReplayState.Failed;
        Decoder = Shorten(decoder, MaxDecoderLength);
        DecodedAt = now;
        ReplayError = unsupported ? null : Shorten(error!, MaxErrorLength);
    }

    /// <summary>
    /// The court the match was played on (<paramref name="court"/>: the decoder's court file for the replay's map, as
    /// JSON), for the replay viewers to draw. Given once the map's own file has been read; a replay keeps its court.
    /// </summary>
    public void GiveCourt(string court)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(court);
        if (court.Length > MatchReplay.MaxCourtLength)
            throw new ArgumentException($"A court is at most {MatchReplay.MaxCourtLength} characters", nameof(court));
        if (Replay is null)
            throw new InvalidOperationException($"Match {MatchID} has no replay to give a court");
        Replay.SetCourt(court);
    }

    private void Keep(DateTime now, FilmFacts facts, IEnumerable<FilmChunk> chunks)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(chunks);
        var list = chunks.OrderBy(c => c.Index).ToList();
        if (list.Count == 0)
            throw new ArgumentException("A film has chunks", nameof(chunks));
        // Halo numbers a film's chunks from 0 with none left out: a gap is a chunk that wasn't downloaded
        if (list.Where((c, i) => c.Index != i).Any())
            throw new ArgumentException("A film's chunks are numbered from 0 with none left out", nameof(chunks));
        if (list.Any(c => c.Content is null || c.Content.Length == 0))
            throw new ArgumentException("A film's chunk has content", nameof(chunks));

        foreach (var chunk in list)
            _chunks.Add(new MatchFilmChunk(this, chunk.Index, chunk.ChunkType, chunk.Content));
        State = MatchFilmState.Saved;
        CheckedAt = now;
        SavedAt = now;
        Attempts++;
        RetryAfter = null;
        Error = null;
        MajorVersion = facts.MajorVersion;
        MinorVersion = facts.MinorVersion;
        LengthMs = facts.LengthMs;
        ChunkCount = list.Count;
        Bytes = list.Sum(c => (long)c.Content.Length);
    }

    private void Fail(DateTime now, string error, DateTime retryAfter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        State = MatchFilmState.Failed;
        CheckedAt = now;
        Attempts++;
        RetryAfter = retryAfter;
        Error = Shorten(error, MaxErrorLength);
    }

    private void RequireFailed()
    {
        if (State != MatchFilmState.Failed)
            throw new InvalidOperationException($"The film of match {MatchID} is {State}: only a failed fetch is tried again");
    }

    private void RequireSaved()
    {
        if (State != MatchFilmState.Saved)
            throw new InvalidOperationException($"The film of match {MatchID} is {State}: only a saved film is decoded");
    }

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..length];
}

public enum MatchFilmState
{
    /// <summary>Its chunks are kept.</summary>
    Saved = 1,
    /// <summary>Halo has no film for the match.</summary>
    Unavailable = 2,
    /// <summary>The last fetch failed; <see cref="MatchFilm.Error"/> says why, and it is tried again after <see cref="MatchFilm.RetryAfter"/>.</summary>
    Failed = 3,
}

public enum MatchReplayState
{
    /// <summary>No decoder has tried the film.</summary>
    NotTried = 0,
    /// <summary>Its replay is kept.</summary>
    Decoded = 1,
    /// <summary>The film's format is a version the decoder doesn't read. The film is kept for a decoder that does.</summary>
    UnsupportedVersion = 2,
    /// <summary>The decoder failed; <see cref="MatchFilm.ReplayError"/> says why.</summary>
    Failed = 3,
}

/// <summary>What Halo's manifest says of a film: its format's version and its length.</summary>
public sealed record FilmFacts(int? MajorVersion, int? MinorVersion, int? LengthMs);

/// <summary>A chunk of a film as downloaded: its number in the film, its kind in Halo's manifest (1 header, 2 gameplay,
/// 3 highlights) and its bytes.</summary>
public sealed record FilmChunk(int Index, int ChunkType, byte[] Content);

/// <summary>One chunk of a match's film, as downloaded (compressed): made only by its film.</summary>
[AggregatePart(typeof(MatchFilm))]
public class MatchFilmChunk
{
    /// <summary>For EF.</summary>
    private MatchFilmChunk() { }

    internal MatchFilmChunk(MatchFilm film, int index, int chunkType, byte[] content)
    {
        Film = film;
        MatchID = film.MatchID;
        Index = index;
        ChunkType = chunkType;
        Content = content;
    }

    public Guid MatchID { get; private set; }
    /// <summary>Its number in the film, from 0: the N of the file name the decoder reads it by (filmChunkN).</summary>
    public int Index { get; private set; }
    public int ChunkType { get; private set; }
    public byte[] Content { get; private set; } = [];

    public MatchFilm Film { get; private set; } = null!;
}

/// <summary>The replay decoded from a match's film: one file the replay viewers draw from, kept compressed. Made and
/// replaced only by its film.</summary>
[AggregatePart(typeof(MatchFilm))]
public class MatchReplay
{
    /// <summary>How <see cref="Content"/> is compressed: the Content-Encoding it is served with.</summary>
    public const string ContentEncoding = "br";
    /// <summary>The longest a court's JSON is kept (a Grifball court's is under a kilobyte).</summary>
    public const int MaxCourtLength = 16000;

    /// <summary>For EF.</summary>
    private MatchReplay() { }

    internal MatchReplay(MatchFilm film, int format, byte[] content, int length, Guid? mapAssetID, Guid? mapVersionID)
    {
        Film = film;
        MatchID = film.MatchID;
        Replace(format, content, length, mapAssetID, mapVersionID);
    }

    internal void Replace(int format, byte[] content, int length, Guid? mapAssetID, Guid? mapVersionID)
    {
        // Another map (a newer decoder read the film's map differently) has another court
        if (mapAssetID != MapAssetID || mapVersionID != MapVersionID)
            Court = null;
        Format = format;
        Content = content;
        Length = length;
        MapAssetID = mapAssetID;
        MapVersionID = mapVersionID;
    }

    internal void SetCourt(string court) => Court = court;

    public Guid MatchID { get; private set; }
    /// <summary>The replay file's format version, as the decoder wrote it: a viewer refuses one it doesn't know.</summary>
    public int Format { get; private set; }
    /// <summary>The replay file, compressed (<see cref="ContentEncoding"/>).</summary>
    public byte[] Content { get; private set; } = [];
    /// <summary>The replay file's size before compression.</summary>
    public int Length { get; private set; }
    /// <summary>The map the match was played on, as the film names it: its asset and that asset's version.</summary>
    public Guid? MapAssetID { get; private set; }
    public Guid? MapVersionID { get; private set; }
    /// <summary>The court the map is (its goals, where the ball starts, each team's spawns), as the decoder reads it
    /// from the map's own file: JSON. Null until that file has been read, and for a map that could not be.</summary>
    public string? Court { get; private set; }

    public MatchFilm Film { get; private set; } = null!;
}
