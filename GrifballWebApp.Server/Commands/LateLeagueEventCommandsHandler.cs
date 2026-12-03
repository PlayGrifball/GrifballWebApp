using DiscordInterface.Generated;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.LateLeague;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// /lateleague event: a Late League event's top players. Open to everyone, as the events' page is. The NetCord module only
/// wraps its context and calls this.
/// </summary>
public class LateLeagueEventCommandsHandler
{
    public const string NoSuchEvent = "I found no single Late League event for that: pick one from the list.";
    public const string NoEventsYet = "There are no Late League events yet.";
    private const int Top = 10;

    private readonly LateLeagueEventService _events;
    private readonly UrlService _urls;

    public LateLeagueEventCommandsHandler(LateLeagueEventService events, UrlService urls)
    {
        _events = events;
        _urls = urls;
    }

    /// <summary>An event's top players; with none named, the current event, else the latest.</summary>
    public async Task Event(IDiscordInteractionContext context, string? lateLeagueEvent)
    {
        await context.Defer(ephemeral: false);
        var id = string.IsNullOrWhiteSpace(lateLeagueEvent) ? await _events.GetDefaultEventIDAsync() : await Resolve(lateLeagueEvent.Trim());
        if (id is null)
        {
            await context.Reply(string.IsNullOrWhiteSpace(lateLeagueEvent) ? NoEventsYet : NoSuchEvent);
            return;
        }
        if (await _events.GetAsync(id.Value) is not { } detail)
        {
            await context.Reply(NoSuchEvent);
            return;
        }

        var e = detail.Event;
        var lines = detail.Standings.Where(x => x.Rank is not null).Take(Top)
            .Select(x => $"{x.Rank}. {x.Gamertag.LinkMarkdown(_urls.Profile(x.UserID))} · {LateLeagueEventText.FormatValue(e.Metric, x.Value)} · {x.Wins}-{x.Losses}")
            .ToList();
        var head = $"{e.StartsAt.DiscordTimeEmbed()} to {e.EndsAt.DiscordTimeEmbed()} · {LateLeagueEventText.Ranks(e)} · {LateLeagueEventText.MinimumGames(e.MinGames)}\n\n";
        await context.Reply(CommandReplies.Embed(e.Name, _urls.LateLeagueEvent(e.LateLeagueEventID),
            CommandReplies.Lines(lines, "Nobody is ranked yet.", head: head)));
    }

    /// <summary>The event typed or picked: a pick (its ID, "id:12") or digits are the ID; a name is the exact one, else the only one
    /// whose name has it. Null when there is no single such event.</summary>
    private async Task<int?> Resolve(string input)
    {
        var digits = input.StartsWith(CommandLookups.ChoicePrefix, StringComparison.Ordinal) ? input[CommandLookups.ChoicePrefix.Length..] : input;
        var list = await _events.ListAsync();
        var all = list.Current.Concat(list.Upcoming).Concat(list.Past).ToList();
        if (int.TryParse(digits, out var id) && all.Any(x => x.LateLeagueEventID == id))
            return id;
        var exact = all.Where(x => string.Equals(x.Name, input, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1)
            return exact[0].LateLeagueEventID;
        var contains = all.Where(x => x.Name.Contains(input, StringComparison.OrdinalIgnoreCase)).ToList();
        return contains.Count == 1 ? contains[0].LateLeagueEventID : null;
    }
}

/// <summary>The choices for /lateleague event's option: the events that have started, the current ones first.</summary>
public class LateLeagueEventAutocomplete : IAutocompleteProvider<AutocompleteInteractionContext>
{
    private readonly LateLeagueEventService _events;

    public LateLeagueEventAutocomplete(LateLeagueEventService events)
    {
        _events = events;
    }

    public async ValueTask<IEnumerable<ApplicationCommandOptionChoiceProperties>?> GetChoicesAsync(ApplicationCommandInteractionDataOption option,
        AutocompleteInteractionContext context)
        => (await _events.AutocompleteAsync(option.Value)).Select(x =>
            new ApplicationCommandOptionChoiceProperties(CommandLookups.ChoiceName(x.Name), CommandLookups.ChoiceValue(x.LateLeagueEventID))).ToList();
}
