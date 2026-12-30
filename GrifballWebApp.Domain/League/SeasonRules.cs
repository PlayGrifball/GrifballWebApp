using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.League;

/// <summary>
/// The rules a season is played under, as a rich text document (<see cref="RichTextContent"/>): the league's own words, written
/// by staff on the site. Each season has rules of its own (its own row), so editing next season's never changes an old
/// season's; a new season starts from another's by copying them (<see cref="CopyFrom"/>). Unpublished rules are staff's alone.
/// Not <see cref="SeasonSchedulingRules"/>, the numbers that matches' times are checked against.
/// </summary>
[AggregateRoot]
public class SeasonRules : RaisesDomainEvents
{
    /// <summary>For EF. Rules begin as a draft (<see cref="Draft"/>) or a copy (<see cref="CopyOf"/>).</summary>
    private SeasonRules() { }

    /// <summary>
    /// <paramref name="seasonID"/>'s rules, an unpublished draft. Refuses (<see cref="RichTextRuleException"/>) a document
    /// <see cref="RichTextContent.Clean"/> does.
    /// </summary>
    public static SeasonRules Draft(int seasonID, string? content)
    {
        var rules = new SeasonRules { SeasonID = seasonID };
        rules.Edit(content);
        return rules;
    }

    /// <summary>
    /// <paramref name="seasonID"/>'s rules, a copy of <paramref name="other"/>'s as an unpublished draft: the two are separate
    /// from then on.
    /// </summary>
    public static SeasonRules CopyOf(int seasonID, SeasonRules other)
    {
        var rules = new SeasonRules { SeasonID = seasonID };
        rules.CopyFrom(other);
        return rules;
    }

    public int SeasonID { get; private set; }

    /// <summary>The document, as <see cref="RichTextContent.Clean"/> writes it.</summary>
    public string Content { get; private set; } = null!;

    /// <summary>When they were published (UTC); null while they are a draft.</summary>
    public DateTime? PublishedAt { get; private set; }

    /// <summary>
    /// Changes with every change of the rules: a save is made against the version its writer read, so two staff writing at once
    /// can't silently overwrite one another (a concurrency token, and the API's 409).
    /// </summary>
    public Guid Version { get; private set; } = Guid.NewGuid();

    /// <summary>Whether everyone can read them.</summary>
    public bool IsPublished => PublishedAt is not null;

    /// <summary>
    /// Changes the text, published or not (a published season's rules change for everyone at once). Refuses
    /// (<see cref="RichTextRuleException"/>) a document <see cref="RichTextContent.Clean"/> does; unchanged then.
    /// </summary>
    public void Edit(string? content)
    {
        Content = RichTextContent.Clean(content);
        Version = Guid.NewGuid();
        Raise(new SeasonRulesChanged(this, SeasonRulesChange.Written));
    }

    /// <summary>Shows the rules to everyone. Already published: nothing changes (it keeps its date).</summary>
    public void Publish(DateTime at)
    {
        if (IsPublished)
            return;
        PublishedAt = at;
        Version = Guid.NewGuid();
        Raise(new SeasonRulesChanged(this, SeasonRulesChange.Published));
    }

    /// <summary>Back to staff's alone. A draft already: nothing changes.</summary>
    public void Unpublish()
    {
        if (!IsPublished)
            return;
        PublishedAt = null;
        Version = Guid.NewGuid();
        Raise(new SeasonRulesChanged(this, SeasonRulesChange.Unpublished));
    }

    /// <summary>
    /// Takes <paramref name="other"/>'s text in place of the own, as a draft again: whoever reads the rules then has to publish
    /// them anew. Only the text is taken, nothing is shared with the other season's.
    /// </summary>
    public void CopyFrom(SeasonRules other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Content = other.Content;
        PublishedAt = null;
        Version = Guid.NewGuid();
        Raise(new SeasonRulesChanged(this, SeasonRulesChange.CopiedFrom, other.SeasonID));
    }
}
