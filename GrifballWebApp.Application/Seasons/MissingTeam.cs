using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Application.Seasons;

/// <summary>What a side of a season match without a team is called (the client's: shared/missingTeam.ts).</summary>
public static class MissingTeam
{
    /// <summary>A side of an imported season's match: the season is over, and its source didn't tell the team.</summary>
    public const string Unknown = "Unknown team";

    /// <summary>A side of one of the app's own: a bracket slot whose team is still to come.</summary>
    public const string ToCome = "TBD";

    /// <summary>A side that is a BYE: it never has a team.</summary>
    public const string Bye = "BYE";

    /// <summary>The name for a side with this <paramref name="result"/>, of a match of a season that was
    /// <paramref name="imported"/> from the historical archive, or wasn't.</summary>
    public static string Name(bool imported, SeasonMatchResult? result)
    {
        if (result is SeasonMatchResult.Bye)
            return Bye;
        return imported ? Unknown : ToCome;
    }
}
