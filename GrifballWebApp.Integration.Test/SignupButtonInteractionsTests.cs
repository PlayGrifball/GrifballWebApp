using DiscordInterfaces;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Signups;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ComponentInteractions;
using User = GrifballWebApp.Domain.Players.User;
using DiscordUser = GrifballWebApp.Domain.Players.DiscordUser;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Signups;

namespace GrifballWebApp.Integration.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SignupButtonInteractionsTests
{
    private GrifballContext _context;
    private SignupButtonHandler _handler;
    private IDiscordButtonInteractionContext _discordContext;
    private FakeRestRequestHandler _rest;
    private readonly List<InteractionCallbackProperties> _callbacks = [];
    private const ulong DiscordId = 9876;
    private static readonly int[] TenThenTwo = [10, 2];

    [SetUp]
    public async Task Setup()
    {
        _context = await TestDatabase.NewGrifballContext();
        var urls = new UrlService(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["BaseUrl"] = "https://grif.test" }).Build());
        _handler = new SignupButtonHandler(_context, new SignupsService(_context), urls);
        _rest = new FakeRestRequestHandler { NoContentForAll = true };
        _discordContext = BuildContext(DiscordId).ToDiscordContext();
    }

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private ButtonInteractionContext BuildContext(ulong userId)
    {
        var json = DiscordInteractionJson.Button("signup", userId, "discorduser");
        var restClient = new RestClient(new RestClientConfiguration { RequestHandler = _rest });
        var interaction = new ButtonInteraction(json, null, (_, cb, _, _, _) =>
        {
            lock (_callbacks) _callbacks.Add(cb);
            return Task.FromResult<InteractionCallbackResponse?>(null);
        }, restClient);
        return new ButtonInteractionContext(interaction, null!);
    }

    private string LastMessage()
    {
        var cb = _callbacks.Last();
        var data = (cb as InteractionCallbackProperties<InteractionMessageProperties>)?.Data;
        Assert.That(data, Is.Not.Null);
        Assert.That(data!.Flags, Is.EqualTo(MessageFlags.Ephemeral));
        return data.Content!;
    }

    private async Task<User> AddLinkedUser(bool withGamertag = true)
    {
        var user = User.Seed(
            userName: "linked",
            discordUser: DiscordUser.FromDiscord((long)DiscordId, "discorduser"),
            xboxUser: withGamertag ? XboxUser.FromXbox(4444, "LinkedGT") : null);
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        return user;
    }

    [Test]
    public async Task Signup_NewSignup_CreatesSignupAndRepliesWithLink()
    {
        var user = await AddLinkedUser();
        var season = await SignupTestData.OpenSeason(_context);

        await _handler.Signup(_discordContext, season.SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _context.SeasonSignups.AnyAsync(s => s.SeasonID == season.SeasonID && s.UserID == user.Id), Is.True);
            Assert.That(LastMessage(), Does.StartWith("You have signed up for the season.")
                .And.EndWith($"[here](https://grif.test/login?followUp=/season/{season.SeasonID}/signupForm)"));
        }
    }

    [Test]
    public async Task Signup_SignupsClosed_SaysSo()
    {
        var user = await AddLinkedUser();
        var season = await SignupTestData.OpenSeason(_context, open: false);

        await _handler.Signup(_discordContext, season.SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LastMessage(), Is.EqualTo("Signups for this season are closed."));
            Assert.That(await _context.SeasonSignups.AnyAsync(s => s.UserID == user.Id), Is.False);
        }
    }

    [Test]
    public async Task Signup_AlreadySignedUp_RepliesWithoutDuplicating()
    {
        var user = await AddLinkedUser();
        var season = await SignupTestData.OpenSeason(_context);
        _context.SeasonSignups.Add(SeasonSignup.Seed(season.SeasonID, user.Id, timestamp: DateTime.UtcNow, teamName: "x"));
        await _context.SaveChangesAsync();

        await _handler.Signup(_discordContext, season.SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LastMessage(), Does.StartWith("You are already signed up for this season."));
            Assert.That(await _context.SeasonSignups.CountAsync(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Signup_NoGamertag_SendsTempResponseAndDeletesIt()
    {
        // Note: TempResponse waits 5s (app code) before deleting the response.
        await AddLinkedUser(withGamertag: false);
        var season = await SignupTestData.OpenSeason(_context);

        await _handler.Signup(_discordContext, season.SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LastMessage(), Is.EqualTo("You need a gamertag first: use /verify"));
            Assert.That(_rest.Requests, Has.Some.Matches<FakeRestRequestHandler.RecordedRequest>(r => r is not null && r.Method == HttpMethod.Delete && r.Path.EndsWith("/messages/@original")));
            Assert.That(await _context.SeasonSignups.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task Signup_NewSignup_OffersTheDetailsButton()
    {
        await AddLinkedUser();
        var season = await SignupTestData.OpenSeason(_context);

        await _handler.Signup(_discordContext, season.SeasonID);

        var data = ((InteractionCallbackProperties<InteractionMessageProperties>)_callbacks.Last()).Data;
        var button = data!.Components!.OfType<ActionRowProperties>().Single().OfType<ButtonProperties>().Single();
        Assert.That(button.CustomId, Is.EqualTo($"signupdetails:{season.SeasonID}"));
    }

    [Test]
    public async Task SignupDetails_OpensTheModalWithTheSeasonsTimesInWeekOrderAndTheSignupFilledIn()
    {
        var user = await AddLinkedUser();
        var season = await SignupTestData.OpenSeason(_context);
        var options = await SignupTestData.Options(_context, season, (DayOfWeek.Sunday, new TimeOnly(18, 1)), (DayOfWeek.Tuesday, new TimeOnly(20, 1)), (DayOfWeek.Monday, new TimeOnly(19, 1)));
        await new SignupsService(_context).UpsertSignup(new SignupRequestDto
        {
            SeasonID = season.SeasonID,
            UserID = user.Id,
            TeamName = "Grifs",
            WillCaptain = true,
            Timeslots = [new TimeslotDto { OptionID = options[2].AvailabilityOptionID, IsChecked = true }],
        });

        await _handler.OpenSignupDetails(_discordContext, season.SeasonID);

        var modal = ((InteractionCallbackProperties<ModalProperties>)_callbacks.Single()).Data!;
        var labels = modal.Components.OfType<LabelProperties>().ToList();
        var teamName = (TextInputProperties)labels[0].Component;
        var choices = (CheckboxGroupProperties)labels[1].Component;
        var times = (CheckboxGroupProperties)labels[2].Component;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(modal.CustomId, Is.EqualTo($"signup:{season.SeasonID}"));
            Assert.That(teamName.Value, Is.EqualTo("Grifs"));
            Assert.That(choices.Options.Select(o => (o.Value, o.Default)), Is.EqualTo(new[] { ("captain", true), ("draft_help", false) }));
            Assert.That(times.Options.Select(o => (o.Label, o.Default)), Is.EqualTo(new[] { ("Mon 19:01", true), ("Tue 20:01", false), ("Sun 18:01", false) }));
            Assert.That(times.CustomId, Is.EqualTo($"times:{options[2].AvailabilityOptionID},{options[1].AvailabilityOptionID},{options[0].AvailabilityOptionID}"));
        }
    }

    [Test]
    public async Task SignupDetails_SplitsMoreThanTenTimesIntoGroups()
    {
        await AddLinkedUser();
        var season = await SignupTestData.OpenSeason(_context);
        await SignupTestData.Options(_context, season, Enumerable.Range(0, 12).Select(i => (DayOfWeek.Monday, new TimeOnly(i, 1))).ToArray());

        await _handler.OpenSignupDetails(_discordContext, season.SeasonID);

        var modal = ((InteractionCallbackProperties<ModalProperties>)_callbacks.Single()).Data!;
        var groups = modal.Components.OfType<LabelProperties>().Skip(2).Select(l => ((CheckboxGroupProperties)l.Component).Options.Count()).ToList();
        Assert.That(groups, Is.EqualTo(TenThenTwo));
    }

    [Test]
    public async Task SignupDetails_NoGamertag_SendsTempResponseInsteadOfTheModal()
    {
        await AddLinkedUser(withGamertag: false);
        var season = await SignupTestData.OpenSeason(_context);

        await _handler.OpenSignupDetails(_discordContext, season.SeasonID);

        Assert.That(LastMessage(), Is.EqualTo("You need a gamertag first: use /verify"));
    }

    [Test]
    public async Task SignupDetails_AKeptTeamNameLongerThanTheLimit_StillFitsTheInput()
    {
        var user = await AddLinkedUser();
        var season = await SignupTestData.OpenSeason(_context);
        var longName = new string('x', GrifballWebApp.Domain.League.Team.TeamNameMaxLength + 5);
        _context.SeasonSignups.Add(SeasonSignup.Seed(season.SeasonID, user.Id, timestamp: DateTime.UtcNow, teamName: longName));
        await _context.SaveChangesAsync();

        await _handler.OpenSignupDetails(_discordContext, season.SeasonID);

        var modal = ((InteractionCallbackProperties<ModalProperties>)_callbacks.Single()).Data!;
        var teamName = (TextInputProperties)modal.Components.OfType<LabelProperties>().First().Component;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(teamName.Value, Is.EqualTo(longName));
            Assert.That(teamName.MaxLength, Is.EqualTo(longName.Length));
        }
    }

    [Test]
    public async Task SignupDetails_SignupsClosed_SaysSoInsteadOfTheModal()
    {
        await AddLinkedUser();
        var season = await SignupTestData.OpenSeason(_context, open: false);

        await _handler.OpenSignupDetails(_discordContext, season.SeasonID);

        Assert.That(LastMessage(), Is.EqualTo("Signups for this season are closed."));
    }
}
