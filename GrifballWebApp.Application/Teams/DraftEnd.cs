namespace GrifballWebApp.Application.Teams;

/// <summary>How a season's draft stands: still on, or over, and then whether unlocking the captains would reopen it.</summary>
public enum DraftEnd
{
    /// <summary>Not over: the draft board works.</summary>
    Running,
    /// <summary>Over, and unlocking the captains reopens it (no game reported, no roster changed).</summary>
    Reopenable,
    /// <summary>Over for good: a game was reported or a roster was changed.</summary>
    ForGood,
    /// <summary>A season from the archive: its rosters are those of its sheets, so there is no draft to run.</summary>
    Archive,
}
