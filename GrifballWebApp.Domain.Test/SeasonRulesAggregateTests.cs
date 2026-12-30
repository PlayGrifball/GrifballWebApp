using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Test;

/// <summary>A season's rules text (<see cref="SeasonRules"/>): its own to a season, a draft until published, copied apart from another's.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SeasonRulesAggregateTests
{
    private static readonly DateTime At = new(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);

    private static string Doc(string text) => $$"""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"{{text}}"}]}]}""";

    private static IReadOnlyList<IDomainEvent> Raised(SeasonRules rules) => ((IHasDomainEvents)rules).DomainEvents;

    [Test]
    public void Draft_IsUnpublished_ForItsSeason_AndSaysItWasWritten()
    {
        var rules = SeasonRules.Draft(7, Doc("Test text"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((rules.SeasonID, rules.IsPublished, rules.PublishedAt), Is.EqualTo((7, false, (DateTime?)null)));
            Assert.That(rules.Content, Is.EqualTo(Doc("Test text")));
            Assert.That(Raised(rules), Is.EqualTo(new[] { new SeasonRulesChanged(rules, SeasonRulesChange.Written) }));
        }
    }

    [Test]
    public void Draft_RefusesWhatIsNotADocument()
        => Assert.That(() => SeasonRules.Draft(7, "nonsense"), Throws.TypeOf<RichTextRuleException>());

    [Test]
    public void Edit_ChangesTheText_PublishedOrNot_AndKeepsItPublished()
    {
        var rules = SeasonRules.Draft(7, Doc("one"));
        rules.Publish(At);

        rules.Edit(Doc("two"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rules.Content, Is.EqualTo(Doc("two")));
            Assert.That(rules.PublishedAt, Is.EqualTo(At));
            Assert.That(() => rules.Edit(null), Throws.TypeOf<RichTextRuleException>());
            Assert.That(rules.Content, Is.EqualTo(Doc("two")), "Refused: unchanged");
        }
    }

    [Test]
    public void Publish_ShowsTheRules_Once_AndUnpublishTakesThemBack_Once()
    {
        var rules = SeasonRules.Draft(7, Doc("one"));

        rules.Publish(At);
        rules.Publish(At.AddDays(1));
        var published = rules.PublishedAt;
        rules.Unpublish();
        rules.Unpublish();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(published, Is.EqualTo(At), "Publishing again keeps its date");
            Assert.That(rules.IsPublished, Is.False);
            Assert.That(Raised(rules).Cast<SeasonRulesChanged>().Select(e => e.Change),
                Is.EqualTo(new[] { SeasonRulesChange.Written, SeasonRulesChange.Published, SeasonRulesChange.Unpublished }));
        }
    }

    [Test]
    public void CopyOf_TakesTheTextAsADraft_AndTheTwoAreApart()
    {
        var old = SeasonRules.Draft(3, Doc("old"));
        old.Publish(At);

        var copy = SeasonRules.CopyOf(9, old);
        copy.Edit(Doc("new"));
        copy.Publish(At);
        copy.Edit(Doc("newer"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(copy.SeasonID, Is.EqualTo(9));
            Assert.That(old.Content, Is.EqualTo(Doc("old")), "Editing the copy never changes the old season's");
            Assert.That(old.IsPublished, Is.True);
            Assert.That(Raised(copy)[0], Is.EqualTo(new SeasonRulesChanged(copy, SeasonRulesChange.CopiedFrom, 3)));
        }
    }

    [Test]
    public void CopyFrom_ReplacesThePublishedText_WithADraftOfTheOthers()
    {
        var rules = SeasonRules.Draft(9, Doc("mine"));
        rules.Publish(At);
        var other = SeasonRules.Draft(3, Doc("theirs"));

        rules.CopyFrom(other);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rules.Content, Is.EqualTo(Doc("theirs")));
            Assert.That(rules.IsPublished, Is.False, "Staff publish the copy anew");
            Assert.That(() => rules.CopyFrom(null!), Throws.TypeOf<ArgumentNullException>());
        }
    }

    [Test]
    public void EachChange_MakesANewVersion()
    {
        var rules = SeasonRules.Draft(7, Doc("one"));
        var versions = new List<Guid> { rules.Version };

        rules.Edit(Doc("two"));
        versions.Add(rules.Version);
        rules.Publish(At);
        versions.Add(rules.Version);
        rules.Unpublish();
        versions.Add(rules.Version);
        rules.CopyFrom(SeasonRules.Draft(3, Doc("other")));
        versions.Add(rules.Version);

        Assert.That(versions.Distinct().Count(), Is.EqualTo(5));
    }

    [Test]
    public void ARefusedEdit_KeepsTheVersion_AndSoDoesAnUnchangedPublish()
    {
        var rules = SeasonRules.Draft(7, Doc("one"));
        rules.Publish(At);
        var version = rules.Version;

        Assert.That(() => rules.Edit("nonsense"), Throws.TypeOf<RichTextRuleException>());
        rules.Publish(At.AddDays(1));

        Assert.That(rules.Version, Is.EqualTo(version));
    }
}
