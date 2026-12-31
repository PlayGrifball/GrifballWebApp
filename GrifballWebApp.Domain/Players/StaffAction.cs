using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Players;

/// <summary>
/// One change a staff member (a commissioner or sysadmin) committed, for the staff audit log: who made it, when, what it was
/// (a short action name), a one-line summary and, where the change has a page, the site link to it. Written as the change
/// commits and never changed after, except that a user merge moves what the merged-away user did to the user kept
/// (<see cref="ReassignActor"/>). It keeps its row history like every table.
/// </summary>
[AggregateRoot]
public class StaffAction : RaisesDomainEvents
{
    /// <summary>The longest action name kept (the column's length); a longer one is cut.</summary>
    public const int ActionMaxLength = 64;
    /// <summary>The longest summary kept; a longer one is cut. Room for a signup withdrawal's whole reason (300 characters) and what goes with it.</summary>
    public const int SummaryMaxLength = 700;
    /// <summary>The longest link kept; a longer one is cut.</summary>
    public const int LinkMaxLength = 200;

    /// <summary>For EF. An entry begins with <see cref="Record"/>.</summary>
    private StaffAction() { }

    /// <summary>
    /// The entry for <paramref name="actorUserID"/>'s change at <paramref name="occurredAt"/> (UTC): <paramref name="action"/>
    /// names it and <paramref name="summary"/> says it in a line; <paramref name="link"/> is the site page of what changed
    /// (a path of the site, starting with <c>/</c>), or none. Text longer than a column holds is cut. Refuses a blank action
    /// or summary, a time that isn't UTC, and a link that leaves the site.
    /// </summary>
    public static StaffAction Record(int actorUserID, DateTime occurredAt, string action, string summary, string? link = null)
    {
        if (occurredAt.Kind == DateTimeKind.Local)
            throw new ArgumentException("A staff action's time is UTC", nameof(occurredAt));
        var name = action?.Trim();
        if (string.IsNullOrEmpty(name))
            throw new ArgumentException("A staff action needs a name", nameof(action));
        var line = summary?.Trim();
        if (string.IsNullOrEmpty(line))
            throw new ArgumentException("A staff action needs a summary", nameof(summary));
        var page = string.IsNullOrWhiteSpace(link) ? null : link.Trim();
        if (page is not null && (!page.StartsWith('/') || page.StartsWith("//", StringComparison.Ordinal)))
            throw new ArgumentException("A staff action's link is a path of the site", nameof(link));
        return new StaffAction
        {
            ActorUserID = actorUserID,
            OccurredAt = occurredAt,
            Action = Cut(name, ActionMaxLength),
            Summary = Cut(line, SummaryMaxLength),
            Link = page is null ? null : Cut(page, LinkMaxLength),
        };
    }

    // Nothing outside the entry sets it: only Record, ReassignActor and EF (which uses the private setters). The key is internal:
    // the database makes it, and tests may give one.
    public int StaffActionID { get; internal set; }
    /// <summary>The staff member who made the change.</summary>
    public int ActorUserID { get; private set; }
    public DateTime OccurredAt { get; private set; }
    public string Action { get; private set; } = null!;
    public string Summary { get; private set; } = null!;
    /// <summary>A path of the site (<c>/season/12</c>), or null.</summary>
    public string? Link { get; private set; }

    /// <summary>Moves what <paramref name="fromUserID"/> did to <paramref name="toUserID"/> (a user merge): the entry is theirs now.</summary>
    public void ReassignActor(int fromUserID, int toUserID)
    {
        if (ActorUserID == fromUserID)
            ActorUserID = toUserID;
    }

    /// <summary>The text cut to <paramref name="max"/> characters, never through a surrogate pair: half of one is not valid text.</summary>
    private static string Cut(string text, int max)
    {
        if (text.Length <= max)
            return text;
        return text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];
    }
}
