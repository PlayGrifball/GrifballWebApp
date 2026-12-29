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

        await Service.WriteAsync(season.SeasonID, Doc("Test text"));
        var draftForAnyone = await Service.GetAsync(season.SeasonID, staff: false);
        var draftForStaff = await Service.GetAsync(season.SeasonID, staff: true);
        var hadWhileDraft = await Service.HasPublishedAsync(season.SeasonID);
        var published = await Service.PublishAsync(season.SeasonID, true);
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
        await Service.WriteAsync(season.SeasonID, Doc("one"));
        await Service.PublishAsync(season.SeasonID, true);

        await Service.WriteAsync(season.SeasonID, Doc("two"));
        var edited = await Service.GetAsync(season.SeasonID, staff: false);
        await Service.PublishAsync(season.SeasonID, false);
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
        var missing = await Assert.ThrowsAsync<SeasonRefusedException>(() => Service.WriteAsync(season.SeasonID + 99, Doc("x")));
        var nothing = await Assert.ThrowsAsync<SeasonRefusedException>(() => Service.PublishAsync(season.SeasonID, true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => Service.WriteAsync(season.SeasonID, "nonsense"), Throws.TypeOf<RichTextRuleException>());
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
        await Service.WriteAsync(old.SeasonID, Doc("old rules"));
        await Service.PublishAsync(old.SeasonID, true);

        var copy = await Service.CopyAsync(next.SeasonID, old.SeasonID);
        await Service.WriteAsync(next.SeasonID, Doc("new rules"));
        await Service.PublishAsync(next.SeasonID, true);
        await Service.WriteAsync(next.SeasonID, Doc("newer rules"));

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
        await Service.WriteAsync(old.SeasonID, Doc("old rules"));
        await Service.WriteAsync(next.SeasonID, Doc("mine"));
        await Service.PublishAsync(next.SeasonID, true);

        var copy = await Service.CopyAsync(next.SeasonID, old.SeasonID);

        Assert.That((copy.Content, copy.IsPublished), Is.EqualTo((Doc("old rules"), false)));
    }

    [Test]
    public async Task Copy_Refuses_ASeasonWithNoRules_AndASeasonFromItself()
    {
        var old = await AddSeason("Old");
        var next = await AddSeason("Next");
        await Service.WriteAsync(next.SeasonID, Doc("mine"));

        var noRules = await Assert.ThrowsAsync<SeasonRefusedException>(() => Service.CopyAsync(next.SeasonID, old.SeasonID));
        var fromItself = await Assert.ThrowsAsync<SeasonRefusedException>(() => Service.CopyAsync(next.SeasonID, next.SeasonID));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(noRules!.Message, Is.EqualTo(SeasonRulesService.NoRulesToCopy));
            Assert.That(fromItself!.Message, Is.EqualTo(SeasonRulesService.CopyFromItself));
            Assert.That((await Service.GetAsync(next.SeasonID, staff: true)).Content, Is.EqualTo(Doc("mine")), "Refused: unchanged");
        }
    }
}
