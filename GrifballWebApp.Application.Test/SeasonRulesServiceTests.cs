using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Rules;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Application.Test;

/// <summary>A season's rules text (<see cref="SeasonRulesService"/>): staff write, publish and copy it; everyone reads it once published.</summary>
[TestFixture]
internal sealed class SeasonRulesServiceTests : ApplicationDbContextTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));

    private SeasonRulesService Service => new(Context, _time);

    /// <summary>The write, publish and copy of someone who read the rules as they are now.</summary>
    private async Task<SeasonRulesDto> Write(int seasonID, string? content) => await Service.WriteAsync(seasonID, content, await VersionOf(seasonID));

    private async Task<SeasonRulesDto> Publish(int seasonID, bool published) => await Service.PublishAsync(seasonID, published, await VersionOf(seasonID));

    private async Task<SeasonRulesDto> Copy(int seasonID, int fromSeasonID) => await Service.CopyAsync(seasonID, fromSeasonID, await VersionOf(seasonID));

    private async Task<Guid?> VersionOf(int seasonID) => (await Service.GetAsync(seasonID, staff: true)).Version;

    private static string Doc(string text) => $$"""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"{{text}}"}]}]}""";

    private async Task<Season> AddSeason(string name)
    {
        var season = Season.Seed(seasonName: name);
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        return season;
    }

    [Test]
    public async Task Get_ShowsNothingForASeasonWithNoRules()
    {
        var season = await AddSeason("One");

        var anyone = await Service.GetAsync(season.SeasonID, staff: false);
        var staff = await Service.GetAsync(season.SeasonID, staff: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((anyone.Content, anyone.IsPublished), Is.EqualTo(((string?)null, false)));
            Assert.That((staff.Content, staff.IsPublished), Is.EqualTo(((string?)null, false)));
            Assert.That(await Service.HasPublishedAsync(season.SeasonID), Is.False);
        }
    }

    [Test]
    public async Task Write_SavesADraftOnlyStaffSee_UntilItIsPublished()
    {
        var season = await AddSeason("One");

        await Write(season.SeasonID, Doc("Test text"));
        var draftForAnyone = await Service.GetAsync(season.SeasonID, staff: false);
        var draftForStaff = await Service.GetAsync(season.SeasonID, staff: true);
        var hadWhileDraft = await Service.HasPublishedAsync(season.SeasonID);
        var published = await Publish(season.SeasonID, true);
        var publishedForAnyone = await Service.GetAsync(season.SeasonID, staff: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draftForAnyone.Content, Is.Null);
            Assert.That(draftForStaff.Content, Is.EqualTo(Doc("Test text")));
            Assert.That(hadWhileDraft, Is.False);
            Assert.That(published.PublishedAt, Is.EqualTo(_time.GetUtcNow().UtcDateTime));
            Assert.That((publishedForAnyone.Content, publishedForAnyone.IsPublished), Is.EqualTo((Doc("Test text"), true)));
            Assert.That(await Service.HasPublishedAsync(season.SeasonID), Is.True);
        }
    }

    [Test]
    public async Task Write_OverPublishedRules_ChangesThemForEveryone_AndUnpublishHidesThemAgain()
    {
        var season = await AddSeason("One");
        await Write(season.SeasonID, Doc("one"));
        await Publish(season.SeasonID, true);

        await Write(season.SeasonID, Doc("two"));
        var edited = await Service.GetAsync(season.SeasonID, staff: false);
        await Publish(season.SeasonID, false);
        var hidden = await Service.GetAsync(season.SeasonID, staff: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(edited.Content, Is.EqualTo(Doc("two")));
            Assert.That(hidden.Content, Is.Null);
        }
    }

    [Test]
    public async Task Write_RefusesWhatIsNotADocument_ASeasonThatIsNotThere_AndPublishingNothing()
    {
        var season = await AddSeason("One");
        var missing = await Assert.ThrowsAsync<SeasonRefusedException>(() => Write(season.SeasonID + 99, Doc("x")));
        var nothing = await Assert.ThrowsAsync<SeasonRefusedException>(() => Publish(season.SeasonID, true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => Write(season.SeasonID, "nonsense"), Throws.TypeOf<RichTextRuleException>());
            Assert.That(await Service.GetAsync(season.SeasonID, staff: true), Has.Property(nameof(SeasonRulesDto.Content)).Null, "Refused: nothing saved");
            Assert.That(missing!.Status, Is.EqualTo(404));
            Assert.That(nothing!.Message, Is.EqualTo("This season has no rules yet: write them first."));
        }
    }

    [Test]
    public async Task Copy_StartsASeasonsRulesFromAnothers_AsADraft_AndEditingOneNeverChangesTheOther()
    {
        var old = await AddSeason("Old");
        var next = await AddSeason("Next");
        await Write(old.SeasonID, Doc("old rules"));
        await Publish(old.SeasonID, true);

        var copy = await Copy(next.SeasonID, old.SeasonID);
        await Write(next.SeasonID, Doc("new rules"));
        await Publish(next.SeasonID, true);
        await Write(next.SeasonID, Doc("newer rules"));

        var oldAgain = await Service.GetAsync(old.SeasonID, staff: false);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((copy.Content, copy.IsPublished), Is.EqualTo((Doc("old rules"), false)));
            Assert.That(oldAgain.Content, Is.EqualTo(Doc("old rules")), "An old season keeps the rules it was played under");
            Assert.That(oldAgain.IsPublished, Is.True);
        }
    }

    [Test]
    public async Task Copy_OverRulesTheSeasonHas_TakesTheOthersAsADraft()
    {
        var old = await AddSeason("Old");
        var next = await AddSeason("Next");
        await Write(old.SeasonID, Doc("old rules"));
        await Write(next.SeasonID, Doc("mine"));
        await Publish(next.SeasonID, true);

        var copy = await Copy(next.SeasonID, old.SeasonID);

        Assert.That((copy.Content, copy.IsPublished), Is.EqualTo((Doc("old rules"), false)));
    }

    [Test]
    public async Task ASaveFromAVersionOthersHaveChanged_IsAConflict_AndChangesNothing()
    {
        var season = await AddSeason("One");
        var first = await Write(season.SeasonID, Doc("one"));
        await Service.WriteAsync(season.SeasonID, Doc("theirs"), first.Version);

        var write = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => Service.WriteAsync(season.SeasonID, Doc("mine"), first.Version));
        var publish = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => Service.PublishAsync(season.SeasonID, true, first.Version));
        var copyFrom = await AddSeason("Other");
        await Write(copyFrom.SeasonID, Doc("other"));
        var copy = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => Service.CopyAsync(season.SeasonID, copyFrom.SeasonID, first.Version));

        var now = await Service.GetAsync(season.SeasonID, staff: true);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(write!.Message, Does.StartWith("Someone else changed these rules."));
            Assert.That(publish, Is.Not.Null);
            Assert.That(copy, Is.Not.Null);
            Assert.That((now.Content, now.IsPublished), Is.EqualTo((Doc("theirs"), false)));
        }
    }

    [Test]
    public async Task AFirstDraft_WhenRulesAreThereAlready_IsAConflict()
    {
        var season = await AddSeason("One");
        await Write(season.SeasonID, Doc("theirs"));

        var conflict = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => Service.WriteAsync(season.SeasonID, Doc("mine"), null));

        Assert.That(conflict, Is.Not.Null);
    }

    [Test]
    public async Task EachChangeMakesANewVersion_AndPublishingTheRulesAsTheyAreNeedsNone()
    {
        var season = await AddSeason("One");
        var written = await Write(season.SeasonID, Doc("one"));
        var edited = await Write(season.SeasonID, Doc("two"));
        var published = await Service.PublishCurrentAsync(season.SeasonID, true);

        Assert.That(new[] { written.Version, edited.Version, published.Version }.Distinct().Count(), Is.EqualTo(3));
    }

    [Test]
    public async Task Copy_Refuses_ASeasonWithNoRules_AndASeasonFromItself()
    {
        var old = await AddSeason("Old");
        var next = await AddSeason("Next");
        await Write(next.SeasonID, Doc("mine"));

        var noRules = await Assert.ThrowsAsync<SeasonRefusedException>(() => Copy(next.SeasonID, old.SeasonID));
        var fromItself = await Assert.ThrowsAsync<SeasonRefusedException>(() => Copy(next.SeasonID, next.SeasonID));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(noRules!.Message, Is.EqualTo(SeasonRulesService.NoRulesToCopy));
            Assert.That(fromItself!.Message, Is.EqualTo(SeasonRulesService.CopyFromItself));
            Assert.That((await Service.GetAsync(next.SeasonID, staff: true)).Content, Is.EqualTo(Doc("mine")), "Refused: unchanged");
        }
    }
}

/// <summary>Two first drafts of a season's rules saved at once: the second finds the season's key taken, which is a conflict (409), not a failure.</summary>
[TestFixture]
internal sealed class SeasonRulesFirstDraftRaceTests : ApplicationDbContextTests
{
    private readonly FailingSave _failing = new();

    protected override IReadOnlyList<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor> Interceptors => [_failing];

    [Test]
    public async Task AFirstDraft_ThatFindsTheSeasonsKeyTaken_IsAConflict()
    {
        var season = Season.Seed(seasonName: "One");
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        _failing.Fail = true;

        var conflict = await Assert.ThrowsAsync<SeasonRulesConflictException>(
            () => new SeasonRulesService(Context).WriteAsync(season.SeasonID, """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Test text"}]}]}""", null));

        Assert.That(conflict!.Message, Does.StartWith("Someone else changed these rules."));
    }

    private sealed class FailingSave : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public bool Fail { get; set; }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => Fail ? throw new Microsoft.EntityFrameworkCore.DbUpdateException("The season's key is taken.") : base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
