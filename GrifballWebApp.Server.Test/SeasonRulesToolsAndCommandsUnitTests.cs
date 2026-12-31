using GrifballWebApp.Application;
using GrifballWebApp.Application.Rules;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.Tools;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Server.Commands;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Server.Test;

/// <summary>A season's rules for the agents' tools (get_season_rules, publish_season_rules) and for Discord's cut of a long text.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SeasonRulesToolsAndCommandsUnitTests : SqliteGrifballContextFixture
{
    private const string Rules = """{"type":"doc","content":[{"type":"heading","attrs":{"level":1},"content":[{"type":"text","text":"Part one"}]},{"type":"paragraph","content":[{"type":"text","text":"Test text"}]}]}""";
    private static readonly string[] Staff = ["Commissioner", "Sysadmin"];
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 14, 12, 0, 0, TimeSpan.Zero));
    private readonly UrlService _urls = new("https://grif.test");

    private SeasonService Seasons() => new(Db, new SeasonStatsService(Db), new SeasonVisibility(Db, _time), _time);

    private SeasonRulesService RulesService() => new(Db, _time);

    /// <summary>The rules written by someone who read what is there (nothing, or the last version).</summary>
    private async Task Write(int seasonID) => await RulesService().WriteAsync(seasonID, Rules, (await RulesService().GetAsync(seasonID, staff: true)).Version);

    private SeasonRulesTools Tools(ToolCaller? caller = null) => new(caller ?? ToolCaller.Anonymous, Seasons(), new SeasonVisibility(Db, _time), RulesService(), _urls);

    private async Task<Season> AddSeason(string name, bool announced = true)
    {
        // One not announced is all ahead of now: a season that has started is public whatever its date
        var start = _time.GetUtcNow().UtcDateTime.AddDays(announced ? -100 : 100);
        var season = Season.Seed(seasonName: name).WithDates(publicAt: announced ? start : start.AddDays(50), signupsOpen: start, signupsClose: start.AddDays(10),
            draftStart: start.AddDays(15), seasonStart: start.AddDays(30), seasonEnd: start.AddDays(80));
        Db.Seasons.Add(season);
        await Db.SaveChangesAsync();
        return season;
    }

    [Test]
    public async Task GetSeasonRules_ShowsThePublishedText_AsMarkdown_WithTheLinkToThePage()
    {
        var season = await AddSeason("Winter");
        await Write(season.SeasonID);
        await RulesService().PublishCurrentAsync(season.SeasonID, true);

        var rules = await Tools().GetSeasonRules(season.SeasonID);
        var relative = await Tools(new ToolCaller(null, []) { RelativeLinks = true }).GetSeasonRules();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((rules.SeasonName, rules.IsPublished, rules.Note), Is.EqualTo(("Winter", true, (string?)null)));
            Assert.That(rules.Text, Is.EqualTo("# Part one\n\nTest text"));
            Assert.That(rules.Link, Is.EqualTo($"https://grif.test/season/{season.SeasonID}/rules"));
            Assert.That(relative.Link, Is.EqualTo($"/season/{season.SeasonID}/rules"), "The site's own chat gets paths");
        }
    }

    [Test]
    public async Task GetSeasonRules_SaysSoWhenThereAreNone_OrOnlyADraft_ExceptToStaff()
    {
        var season = await AddSeason("Winter");
        var none = await Tools().GetSeasonRules(season.SeasonID);
        await Write(season.SeasonID);

        var draftForAnyone = await Tools().GetSeasonRules(season.SeasonID);
        var draftForStaff = await Tools(new ToolCaller(5, Staff)).GetSeasonRules(season.SeasonID);
        var draftInPublic = await Tools(new ToolCaller(5, Staff) { InPublic = true }).GetSeasonRules(season.SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((none.Text, none.Note), Is.EqualTo(((string?)null, SeasonRulesTools.NoRulesYet)));
            Assert.That((draftForAnyone.Text, draftForAnyone.Note), Is.EqualTo(((string?)null, SeasonRulesTools.NoRulesYet)), "Rules in draft are staff's alone");
            Assert.That((draftForStaff.Text, draftForStaff.IsPublished, draftForStaff.Note), Is.EqualTo(("# Part one\n\nTest text", false, (string?)SeasonRulesTools.DraftNote)));
            Assert.That(draftInPublic.Text, Is.Null, "A reply the channel reads is the public's, whoever asks");
        }
    }

    [Test]
    public async Task GetSeasonRules_WithNoSeasonNamed_MeansTheCurrentOne_AndASeasonNotAnnouncedIsNoSeasonToThePublic()
    {
        var season = await AddSeason("Winter");
        var hidden = await AddSeason("Hidden", announced: false);
        await Write(season.SeasonID);
        await RulesService().PublishCurrentAsync(season.SeasonID, true);

        var current = await Tools().GetSeasonRules();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(current.SeasonID, Is.EqualTo(season.SeasonID), "The hidden season is none to the public");
            Assert.That(() => Tools().GetSeasonRules(hidden.SeasonID), Throws.TypeOf<ToolException>());
            Assert.That(() => Tools().GetSeasonRules(season.SeasonID + 99), Throws.TypeOf<ToolException>());
            Assert.That((await Tools(new ToolCaller(5, Staff)).GetSeasonRules(hidden.SeasonID)).SeasonName, Is.EqualTo("Hidden"));
        }
    }

    [Test]
    public async Task PublishSeasonRules_PublishesAndTakesBack_ForStaff_AndRefusesWhatTheSiteRefuses()
    {
        var season = await AddSeason("Winter");
        CommissionerTools StaffTools(ToolCaller caller) => new(caller, Seasons(), new SeasonVisibility(Db, _time), null!, null!, null!, null!, null!, null!, null!, null!, RulesService(), null!);
        var none = await Assert.ThrowsAsync<ToolException>(() => StaffTools(new ToolCaller(5, Staff)).PublishSeasonRules(seasonID: season.SeasonID));
        await Write(season.SeasonID);

        var published = await StaffTools(new ToolCaller(5, Staff)).PublishSeasonRules(seasonID: season.SeasonID);
        var publishedNow = (await RulesService().GetAsync(season.SeasonID, staff: false)).IsPublished;
        var back = await StaffTools(new ToolCaller(5, Staff)).PublishSeasonRules(publish: false, seasonID: season.SeasonID);
        var asPlayer = await Assert.ThrowsAsync<ToolException>(() => StaffTools(new ToolCaller(6, ["Player"])).PublishSeasonRules(seasonID: season.SeasonID));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(none!.Message, Is.EqualTo("This season has no rules yet: write them first."));
            Assert.That((published, publishedNow), Is.EqualTo(("The rules are published.", true)));
            Assert.That(back, Does.Contain("draft again"));
            Assert.That(asPlayer!.Message, Does.Contain("commissioner"));
            Assert.That((await RulesService().GetAsync(season.SeasonID, staff: false)).IsPublished, Is.False);
        }
    }

    private SeasonRulesCommandsHandler Handler()
        => new(new DiscordCaller(Db), new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new SeasonVisibility(Db, _time)), Seasons(), RulesService(), _urls);

    [Test]
    public async Task Show_GivesTheRulesToTheChannel_AsAnEmbedLinkingToThePage_AndSaysWhenThereAreNone()
    {
        var withRules = await AddSeason("Winter");
        var without = await AddSeason("Spring");
        await Write(withRules.SeasonID);
        await RulesService().PublishCurrentAsync(withRules.SeasonID, true);
        var shown = new CommandContextRecorder();
        var none = new CommandContextRecorder();

        await Handler().Show(shown.Context, "Winter");
        await Handler().Show(none.Context, "Spring");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown.DeferredPublicly(), Is.True);
            Assert.That((shown.Embed().Title, shown.Embed().Url), Is.EqualTo(("Winter rules", $"https://grif.test/season/{withRules.SeasonID}/rules")));
            Assert.That(shown.Embed().Description, Is.EqualTo("# Part one\n\nTest text"));
            Assert.That(none.Embed().Description, Is.EqualTo($"Spring {SeasonRulesCommandsHandler.NoRulesYet}"));
            Assert.That(without.SeasonID, Is.Not.EqualTo(withRules.SeasonID));
        }
    }

    [Test]
    public async Task Show_AnUnknownSeason_IsToldSo_AndNothingIsShown()
    {
        var discord = new CommandContextRecorder();

        await Handler().Show(discord.Context, "No such season");

        Assert.That(discord.Content(), Is.EqualTo(CommandLookups.NoSuchSeason));
    }

    [Test]
    public async Task Publish_IsStaffs_AndTakesTheRulesBackToADraft_ForTheirEyesAlone()
    {
        var season = await AddSeason("Winter");
        await Write(season.SeasonID);
        await AddUser(42, "Staffer", "Commissioner");
        await AddUser(43, "Player", "Player");
        var staff = new CommandContextRecorder(42);
        var back = new CommandContextRecorder(42);
        var player = new CommandContextRecorder(43);

        await Handler().Publish(player.Context, "Winter", publish: true);
        var publishedByPlayer = (await RulesService().GetAsync(season.SeasonID, staff: false)).IsPublished;
        await Handler().Publish(staff.Context, "Winter", publish: true);
        var published = (await RulesService().GetAsync(season.SeasonID, staff: false)).IsPublished;
        await Handler().Publish(back.Context, "Winter", publish: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(player.Content(), Is.EqualTo(DiscordCaller.MissingRole(DiscordCaller.Roles.Staff)));
            Assert.That((publishedByPlayer, published), Is.EqualTo((false, true)));
            Assert.That(staff.DeferredPublicly(), Is.False);
            Assert.That(staff.Content(), Is.EqualTo($"Winter's rules are published: https://grif.test/season/{season.SeasonID}/rules"));
            Assert.That(back.Content(), Is.EqualTo("Winter's rules are a draft again: only staff see them."));
            Assert.That((await RulesService().GetAsync(season.SeasonID, staff: false)).IsPublished, Is.False);
        }
    }

    [Test]
    public async Task Publish_ASeasonStaffCannotFind_IsToldSo()
    {
        await AddUser(42, "Staffer", "Sysadmin");
        var discord = new CommandContextRecorder(42);

        await Handler().Publish(discord.Context, "No such season", publish: true);

        Assert.That(discord.Content(), Is.EqualTo(CommandLookups.NoSuchSeason));
    }

    [Test]
    public void TheTools_AreForTheirRoles_AndAreOnTheChatsShortList()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GrifTools.RolesByName["get_season_rules"], Is.Empty, "The rules page is open to everyone");
            Assert.That(GrifTools.RolesByName["publish_season_rules"], Is.EquivalentTo(Staff));
            Assert.That(GrifTools.IsReadOnlyTool("get_season_rules"), Is.True);
            Assert.That(GrifTools.IsReadOnlyTool("publish_season_rules"), Is.False, "A read-only token can't publish");
            Assert.That(GrifTools.Chat, Does.Contain("get_season_rules"));
            Assert.That(GrifTools.Chat, Does.Not.Contain("publish_season_rules"), "Staff's tools are for private chats");
        }
    }

    [Test]
    public void Shown_CutsALongTextAtAParagraph_WithALinkToTheRest()
    {
        var paragraph = new string('a', 1000);
        var text = string.Join("\n\n", Enumerable.Repeat(paragraph, 5));

        var shown = SeasonRulesCommandsHandler.Shown(text, "https://grif.test/season/1/rules");
        var uncut = SeasonRulesCommandsHandler.Shown(paragraph, "https://grif.test/season/1/rules");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown, Does.EndWith("\n\n…\n[Read all of the rules](https://grif.test/season/1/rules)"));
            Assert.That(shown.Split("\n\n").Take(2), Is.All.EqualTo(paragraph), "Whole paragraphs");
            Assert.That(shown, Has.Length.LessThan(4096));
            Assert.That(uncut, Is.EqualTo(paragraph));
        }
    }

    private const string Rest = "\n\n…\n[Read all of the rules](https://grif.test/season/1/rules)";

    [Test]
    public void Shown_NeverCutsInsideALink_OrAMark_AndCutsAtAWord()
    {
        var link = "[" + string.Join(' ', Enumerable.Repeat("link", 40)) + "](https://grif.test/a/long/address)";
        var inLink = new string('a', 2850) + " " + link + " and the rest of it";
        var inBold = new string('a', 2900) + " **" + string.Join(' ', Enumerable.Repeat("bold", 40)) + "** after";
        var inItalic = new string('a', 2900) + " *" + string.Join(' ', Enumerable.Repeat("slanted", 40)) + "* after";
        var words = string.Join(' ', Enumerable.Repeat("word", 800));

        var cutLink = SeasonRulesCommandsHandler.Shown(inLink, "https://grif.test/season/1/rules");
        var cutBold = SeasonRulesCommandsHandler.Shown(inBold, "https://grif.test/season/1/rules");
        var cutWords = SeasonRulesCommandsHandler.Shown(words, "https://grif.test/season/1/rules");
        var cutItalic = SeasonRulesCommandsHandler.Shown(inItalic, "https://grif.test/season/1/rules");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cutLink, Is.EqualTo(new string('a', 2850) + Rest), "The whole link waits for the page");
            Assert.That(cutBold, Is.EqualTo(new string('a', 2900) + Rest), "No bold left open");
            Assert.That(cutWords, Does.EndWith("word" + Rest), "At a word, not in one");
            Assert.That(cutItalic, Is.EqualTo(new string('a', 2900) + Rest), "No italic left open");
            Assert.That(cutWords, Has.Length.LessThanOrEqualTo(SeasonRulesCommandsHandler.ShownLimit + Rest.Length));
        }
    }

    [Test]
    public void Shown_CutsAtAParagraph_ALongTextThatBeginsWithABareAddressHoldingMarks()
    {
        var address = "https://example.com/a*b[c]_d";
        var link = "{\"type\":\"link\",\"attrs\":{\"href\":\"" + address + "\"}}";
        var paragraph = new string('a', 1000);
        var blocks = new List<string> { "{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"" + address + "\",\"marks\":[" + link + "]}]}" };
        blocks.AddRange(Enumerable.Repeat("{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"" + paragraph + "\"}]}", 5));
        var markdown = RichTextMarkdown.From("{\"type\":\"doc\",\"content\":[" + string.Join(',', blocks) + "]}");

        var shown = SeasonRulesCommandsHandler.Shown(markdown, "https://grif.test/season/1/rules");

        Assert.That(shown, Does.StartWith("https://example.com/a%2Ab%5Bc%5D%5Fd\n\n" + paragraph + "\n\n" + paragraph).And.EndWith(Rest));
    }

    [Test]
    public void Shown_KeepsALinkThatEndsBeforeTheCut_AndEscapedMarksAreNotMarks()
    {
        var text = "[first](https://grif.test/a) \\* not bold " + new string('b', 2000) + " " + new string('c', 2000);

        var shown = SeasonRulesCommandsHandler.Shown(text, "https://grif.test/season/1/rules");

        Assert.That(shown, Does.StartWith("[first](https://grif.test/a) \\* not bold " + new string('b', 2000)).And.EndWith(Rest));
    }

    [Test]
    public void Shown_CutsATextWithNoParagraphs_AtTheLimit_NeverInsideAnEmoji()
    {
        var text = new string('a', SeasonRulesCommandsHandler.ShownLimit - 1) + "🔨" + new string('b', 100);

        var shown = SeasonRulesCommandsHandler.Shown(text, "https://grif.test/season/1/rules");

        Assert.That(shown, Does.StartWith(new string('a', SeasonRulesCommandsHandler.ShownLimit - 1) + "\n\n…"));
    }
}
