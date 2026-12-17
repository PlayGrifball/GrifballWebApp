namespace GrifballWebApp.Application.MatchDetails;

/// <summary>The game's own Spartan clips as the clips job keeps them in the database, opened to be sent without being read whole first.</summary>
public interface ISpartanClipFiles
{
    /// <summary>A name for the kept file's contents (it changes when they do); null when none is kept (yet).</summary>
    Task<string?> VersionAsync(string weaponClass, CancellationToken ct);

    /// <summary>The kept file (a GLB); null when none is kept (yet).</summary>
    Task<CourtModelContent?> OpenAsync(string weaponClass, CancellationToken ct);
}

/// <summary>Has the clips job run soon: a visitor found no clips kept at all.</summary>
public interface ISpartanClipsNudge
{
    /// <summary>Asks for a run of the job now, unless one was asked for lately; never fails the caller.</summary>
    Task NudgeAsync(CancellationToken ct);
}
