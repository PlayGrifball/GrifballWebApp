using GrifballWebApp.Domain.LateLeague;

namespace GrifballWebApp.Application.LateLeague;

/// <summary>Where a Late League event is in its time.</summary>
public enum LateLeagueEventPhase
{
    /// <summary>It has not started: anyone sees it, staff may still change or delete it.</summary>
    Upcoming = 1,
    /// <summary>It has started and not ended.</summary>
    Current = 2,
    /// <summary>It has ended.</summary>
    Past = 3,
}

/// <summary>A Late League event, as the list and its page show it.</summary>
public class LateLeagueEventDto
{
    public int LateLeagueEventID { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>When it opens and closes (UTC): a game counts when it started from the first up to, not at, the second.</summary>
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public LateLeagueEventMetric Metric { get; set; }
    /// <summary>Games a player needs to be ranked.</summary>
    public int MinGames { get; set; }
    /// <summary>The Halo medal a medal event counts, by Halo's ID, and its name; null for any other metric.</summary>
    public long? MedalID { get; set; }
    public string? MedalName { get; set; }
    public LateLeagueEventPhase Phase { get; set; }
    /// <summary>Staff may still delete it: it has not started.</summary>
    public bool CanDelete { get; set; }

    public static LateLeagueEventDto From(LateLeagueEvent e, string? medalName, DateTime now) => new()
    {
        LateLeagueEventID = e.LateLeagueEventID,
        Name = e.Name,
        Description = e.Description,
        StartsAt = e.StartsAt,
        EndsAt = e.EndsAt,
        Metric = e.Metric,
        MinGames = e.MinGames,
        MedalID = e.MedalID,
        MedalName = medalName,
        Phase = PhaseOf(e, now),
        CanDelete = !e.HasStarted(now),
    };

    public static LateLeagueEventPhase PhaseOf(LateLeagueEvent e, DateTime now)
    {
        if (e.HasEnded(now))
            return LateLeagueEventPhase.Past;
        return e.HasStarted(now) ? LateLeagueEventPhase.Current : LateLeagueEventPhase.Upcoming;
    }
}

/// <summary>The Late League events by where they are in their time: the current ones, the upcoming ones soonest first, the past ones latest first.</summary>
public class LateLeagueEventListDto
{
    public List<LateLeagueEventDto> Current { get; set; } = [];
    public List<LateLeagueEventDto> Upcoming { get; set; } = [];
    public List<LateLeagueEventDto> Past { get; set; } = [];
}

/// <summary>One player of an event's standings.</summary>
public class LateLeagueEventStandingDto
{
    /// <summary>Their place (players with the same value share one: 1, 1, 3); null for a player below the event's minimum number of games, who is listed after the ranked ones.</summary>
    public int? Rank { get; set; }
    public int UserID { get; set; }
    public string Gamertag { get; set; } = "";
    /// <summary>Their games in the window, wins and losses (a game decided by vote counts in these alone).</summary>
    public int Games { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    /// <summary>What the event ranks by (its metric): a count, a percent for win percent, a ratio for K/D.</summary>
    public decimal Value { get; set; }
}

/// <summary>A Late League event with its standings.</summary>
public class LateLeagueEventDetailDto
{
    public LateLeagueEventDto Event { get; set; } = new();
    /// <summary>The ranked players in order, then those below the minimum.</summary>
    public List<LateLeagueEventStandingDto> Standings { get; set; } = [];
}

/// <summary>What staff give to make or change a Late League event.</summary>
public class SaveLateLeagueEventRequest
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    /// <summary>UTC.</summary>
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public LateLeagueEventMetric Metric { get; set; }
    public int MinGames { get; set; }
    /// <summary>Halo's ID of the medal, for the medal metric only.</summary>
    public long? MedalID { get; set; }
}

/// <summary>A Halo medal staff may pick for a medal event.</summary>
public class LateLeagueEventMedalDto
{
    public long MedalID { get; set; }
    public string MedalName { get; set; } = "";
}

/// <summary>The message of an event's start announcement on Discord (<see cref="LateLeagueEventOutbox.Announce"/>).</summary>
public record LateLeagueEventAnnouncePayload(int LateLeagueEventID);

/// <summary>Late League events' Discord messages, sent through the outbox.</summary>
public static class LateLeagueEventOutbox
{
    public const string Announce = "lateleague.event.announce";
}
