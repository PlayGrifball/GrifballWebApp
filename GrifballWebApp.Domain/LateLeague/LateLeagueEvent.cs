        // A form sends the start to the minute: the same minute is the same start, which stays as it is
        if (HasStarted(now) && Utc(startsAt) is var given && given.Ticks / TimeSpan.TicksPerMinute == StartsAt.Ticks / TimeSpan.TicksPerMinute)
            startsAt = StartsAt;
        if (HasStarted(now) && (metric != Metric || medalID != MedalID || Utc(startsAt) != StartsAt))
            throwusing GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.LateLeague;

/// <summary>What a Late League event ranks its players by, over the queue's games in its window.</summary>
public enum LateLeagueEventMetric
{
    /// <summary>Games won.</summary>
    Wins = 1,
    /// <summary>Wins as a share of games played; needs a minimum of at least one game.</summary>
    WinPercent = 2,
    Goals = 3,
    Kills = 4,
    /// <summary>Ball carriers killed (stops).</summary>
    CarrierKills = 5,
    /// <summary>Kills over deaths.</summary>
    KdRatio = 6,
    /// <summary>MMR gained over the window, as each game changed it (games from before it was recorded add nothing).</summary>
    MmrGained = 7,
    /// <summary>How many times a Halo medal (<see cref="LateLeagueEvent.MedalID"/>) was earned.</summary>
    Medal = 8,
}

/// <summary>
/// A time-boxed leaderboard of Late League (the queue's games only): its players are ranked by one
/// <see cref="Metric"/> over the games started from <see cref="StartsAt"/> up to <see cref="EndsAt"/>, those with at least
/// <see cref="MinGames"/> games first. Staff make and change it; its standings are worked out from the games when read, so
/// nothing about them is kept here. Its rules are the checks of <see cref="Create"/> and <see cref="Edit"/>, and the
/// database's (CK_Matchmaking_LateLeagueEvents_*). Once it has started, its metric and start no longer change, and it can no
/// longer be removed.
/// </summary>
[AggregateRoot]
public class LateLeagueEvent : AuditableEntity
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    public const int MaxMinGames = 100;

    /// <summary>For EF. An event begins through <see cref="Create"/>.</summary>
    private LateLeagueEvent() { }

    /// <summary>A new event. Refuses (<see cref="LateLeagueEventRuleException"/>) what <see cref="Edit"/> would, but for the
    /// metric and the start, which a new event may have already begun.</summary>
    public static LateLeagueEvent Create(string? name, string? description, DateTime startsAt, DateTime endsAt,
        LateLeagueEventMetric metric, int minGames, long? medalID)
    {
        var e = new LateLeagueEvent();
        e.Apply(name, description, startsAt, endsAt, metric, minGames, medalID);
        e.Raise(new LateLeagueEventCreated(e));
        return e;
    }

    // The key is internal: the database makes it, and tests may give one
    public int LateLeagueEventID { get; internal set; }
    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }
    /// <summary>When it opens and closes (UTC): a game counts when it started from the first up to, not at, the second.</summary>
    public DateTime StartsAt { get; private set; }
    public DateTime EndsAt { get; private set; }
    public LateLeagueEventMetric Metric { get; private set; }
    /// <summary>Games a player needs to be ranked (0 to <see cref="MaxMinGames"/>); fewer lists them after the ranked ones.</summary>
    public int MinGames { get; private set; }
    /// <summary>The Halo medal a <see cref="LateLeagueEventMetric.Medal"/> event counts, by Halo's ID; set for that metric and no other.</summary>
    public long? MedalID { get; private set; }
    /// <summary>When its start was announced on Discord (<see cref="MarkAnnounced"/>); null before.</summary>
    public DateTime? AnnouncedAt { get; private set; }

    /// <summary>It has opened by <paramref name="now"/>.</summary>
    public bool HasStarted(DateTime now) => now >= StartsAt;

    /// <summary>It has closed by <paramref name="now"/>.</summary>
    public bool HasEnded(DateTime now) => now >= EndsAt;

    /// <summary>
    /// Changes what the event is. Refuses (<see cref="LateLeagueEventRuleException"/>): a name that is blank or longer than
    /// <see cref="NameMaxLength"/>, a description longer than <see cref="DescriptionMaxLength"/>, an end no later than the
    /// start, a minimum outside 0 to <see cref="MaxMinGames"/>, a win percent with no minimum, a medal metric with no medal
    /// (or a medal with another metric), and, once it has started by <paramref name="now"/>, a change of its metric (and
    /// medal) or its start: the games already played were counted by them.
    /// </summary>
    public void Edit(string? name, string? description, DateTime startsAt, DateTime endsAt, LateLeagueEventMetric metric,
        int minGames, long? medalID, DateTime now)
    {
        if (HasStarted(now) && (metric != Metric || medalID != MedalID || Utc(startsAt) != StartsAt))
            throw new LateLeagueEventRuleException("An event that has started keeps its metric, its medal and its start.");
        Apply(name, description, startsAt, endsAt, metric, minGames, medalID);
        Raise(new LateLeagueEventChanged(this));
    }

    /// <summary>Takes note that the start was announced (raising the change, so pages show it); false when it already was.</summary>
    public bool MarkAnnounced(DateTime at)
    {
        if (AnnouncedAt is not null)
            return false;
        AnnouncedAt = Utc(at);
        Raise(new LateLeagueEventChanged(this));
        return true;
    }

    /// <summary>
    /// Says the event is about to be deleted (the service removes it next). Refused (<see cref="LateLeagueEventRuleException"/>)
    /// once it has started by <paramref name="now"/>: players' games have counted for it.
    /// </summary>
    public void Remove(DateTime now)
    {
        if (HasStarted(now))
            throw new LateLeagueEventRuleException("An event that has started can't be deleted.");
        Raise(new LateLeagueEventDeleted(this));
    }

    private void Apply(string? name, string? description, DateTime startsAt, DateTime endsAt, LateLeagueEventMetric metric,
        int minGames, long? medalID)
    {
        var trimmedName = name?.Trim();
        if (string.IsNullOrEmpty(trimmedName))
            throw new LateLeagueEventRuleException("An event needs a name.");
        if (trimmedName.Length > NameMaxLength)
            throw new LateLeagueEventRuleException($"A name is {NameMaxLength} characters at most.");
        var trimmedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (trimmedDescription is not null && trimmedDescription.Length > DescriptionMaxLength)
            throw new LateLeagueEventRuleException($"A description is {DescriptionMaxLength} characters at most.");
        var start = Utc(startsAt);
        var end = Utc(endsAt);
        if (end <= start)
            throw new LateLeagueEventRuleException("An event ends after it starts.");
        if (!Enum.IsDefined(metric))
            throw new LateLeagueEventRuleException("That is not a metric.");
        if (minGames is < 0 or > MaxMinGames)
            throw new LateLeagueEventRuleException($"The minimum is 0 to {MaxMinGames} games.");
        if (metric is LateLeagueEventMetric.WinPercent && minGames < 1)
            throw new LateLeagueEventRuleException("A win percent needs a minimum of at least one game.");
        if (metric is LateLeagueEventMetric.Medal && medalID is null)
            throw new LateLeagueEventRuleException("A medal event needs a medal.");
        if (metric is not LateLeagueEventMetric.Medal && medalID is not null)
            throw new LateLeagueEventRuleException("Only a medal event has a medal.");

        Name = trimmedName;
        Description = trimmedDescription;
        StartsAt = start;
        EndsAt = end;
        Metric = metric;
        MinGames = minGames;
        MedalID = medalID;
    }

    /// <summary>The time as UTC: a local one converted, one of no kind taken as UTC already.</summary>
    private static DateTime Utc(DateTime time) => time.Kind switch
    {
        DateTimeKind.Local => time.ToUniversalTime(),
        DateTimeKind.Utc => time,
        _ => DateTime.SpecifyKind(time, DateTimeKind.Utc),
    };
}

/// <summary>A change to a Late League event its rules refuse; the message is written for staff.</summary>
public class LateLeagueEventRuleException(string message) : Exception(message);
