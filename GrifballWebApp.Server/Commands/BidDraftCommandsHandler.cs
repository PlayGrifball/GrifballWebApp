using System.Globalization;
using DiscordInterface.Generated;
using DiscordInterfaces;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Server.Extensions;
using Microsoft.Extensions.Caching.Hybrid;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

namespace GrifballWebApp.Server.Commands;

/// <summary>What /admin draft settings changes: what is left out stays as it is.</summary>
public sealed record DraftSettingsChange(DraftType? Type = null, int? Money = null, int? TeamSize = null, int? LowestBid = null, int? LowestRaise = null,
    double? BidMinutes = null);

/// <summary>
/// The bid draft on Discord, through the site's service (<see cref="BidDraftService"/>): /draft board and /draft bid, the draft
/// channel's menus and Bid buttons (a form that asks how much), and staff's /admin draft. A refusal's message is the service's,
/// replied by the interaction pipeline.
/// </summary>
public class BidDraftCommandsHandler
{
    public const string NoSuchPlayer = "I found no single player of this draft for that: pick one from the list.";
    public const string NoSuchCaptain = "I found no single captain of this draft for that: pick one from the list.";
    public const string NotANumber = "A bid is a whole number, like 120.";
    public const string AmountInput = "amount";
    private const int AmountMaxLength = 7;

    private readonly DiscordCaller _caller;
    private readonly CommandLookups _lookups;
    private readonly BidDraftService _bids;
    private readonly UrlService _urls;
    private readonly HybridCache _cache;

    /// <summary>How long an option's choices use the board they have: each letter typed asks again.</summary>
    private static readonly HybridCacheEntryOptions ForAFewSeconds = new() { Expiration = TimeSpan.FromSeconds(5), LocalCacheExpiration = TimeSpan.FromSeconds(5) };

    public BidDraftCommandsHandler(DiscordCaller caller, CommandLookups lookups, BidDraftService bids, UrlService urls, HybridCache cache)
    {
        _cache = cache;
        _caller = caller;
        _lookups = lookups;
        _bids = bids;
        _urls = urls;
    }

    /// <summary>The board of the season named (else the next to start); null when it isn't drafted by bids, the caller told so.</summary>
    private async Task<BidDraftDto?> BoardFor(IDiscordInteractionContext context, string? season, SeasonViewer viewer)
    {
        if (await _lookups.SeasonFor(context, season, SeasonPurpose.Upcoming, viewer) is not int id)
            return null;
        var board = await _bids.BoardAsync(id);
        if (board is null)
            await context.Reply(BidDraftService.NotABidDraft + ".");
        return board;
    }

    /// <summary>Someone a command's option may name: a player still up, or a captain.</summary>
    internal sealed record Choice(int PersonID, string Name, int? Bid = null, int? TeamID = null);

    private static List<Choice> Players(BidDraftDto? board) => [.. board?.Players.Select(p => new Choice(p.PersonID, p.Name, p.HighestBid)) ?? []];
    private static List<Choice> Captains(BidDraftDto? board) => [.. board?.Teams.Select(t => new Choice(t.CaptainID, t.CaptainName, TeamID: t.TeamID)) ?? []];

    /// <summary>The one of <paramref name="all"/> picked ("id:12") or named: the exact name, else the only one that has it.</summary>
    internal static Choice? Named(List<Choice> all, string input)
    {
        var name = input.Trim();
        if (name.StartsWith(CommandLookups.ChoicePrefix, StringComparison.Ordinal))
            return int.TryParse(name[CommandLookups.ChoicePrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? all.Find(p => p.PersonID == id) : null;
        var exact = all.FindAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        var found = exact.Count > 0 ? exact : all.FindAll(p => p.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        return found.Count == 1 ? found[0] : null;
    }

    /// <summary>The captains' money, and the open bids.</summary>
    public async Task Board(IDiscordInteractionContext context, string? season)
    {
        await context.Defer(ephemeral: false);
        if (await BoardFor(context, season, SeasonViewer.Public) is not { } board)
            return;
        var teams = board.Teams.ToDictionary(t => t.TeamID, t => t.TeamName);
        var money = board.Teams.OrderByDescending(t => t.Left)
            .Select(t => $"{t.TeamName} · {t.Left} left of {t.Budget} · {(t.PlacesLeft == 1 ? "1 place" : $"{t.PlacesLeft} places")}").ToList();
        var bids = board.Players.Where(p => p.HighestBid is not null).OrderBy(p => p.EndsAt)
            .Select(p => $"{p.Name} · {p.HighestBid} by {teams.GetValueOrDefault(p.TeamID ?? 0, "a team")}"
                + (p.EndsAt is { } at ? $" · won <t:{new DateTimeOffset(at, TimeSpan.Zero).ToUnixTimeSeconds()}:R>" : " · paused")).ToList();
        var embed = CommandReplies.Embed("Bid draft", _urls.Draft(board.SeasonID), StageName(board));
        embed.Fields =
        [
            new EmbedFieldProperties().WithName("Captains").WithValue(CommandReplies.FieldLines(money, "No captains yet.")),
            new EmbedFieldProperties().WithName("Open bids").WithValue(CommandReplies.FieldLines(bids, "No open bids.")),
        ];
        await context.Reply(embed);
    }

    private static string StageName(BidDraftDto board) => board.Stage switch
    {
        BidDraftStage.Waiting => "The captains aren't locked: the draft hasn't started, or is paused.",
        BidDraftStage.Bidding => "The players are up for bids.",
        BidDraftStage.PickingTheRest => $"The bidding is over: {board.Teams.Find(t => t.CaptainID == board.OnDeckCaptainID)?.TeamName ?? "a team"} is on deck to pick from the players left.",
        _ => "The draft is over.",
    };

    /// <summary>A bid: the caller's own, or, staff, <paramref name="captain"/>'s.</summary>
    public async Task Bid(IDiscordInteractionContext context, string player, int amount, string? captain, string? season)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } user
            || await BoardFor(context, season, SeasonVisibility.For(user.Roles)) is not { } board)
            return;
        if (Named(Players(board), player) is not { } up)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        var captainID = user.UserID;
        if (captain is not null)
        {
            if (Named(Captains(board), captain) is not { } named)
            {
                await context.Reply(NoSuchCaptain);
                return;
            }
            captainID = named.PersonID;
        }
        await Place(context, board.SeasonID, up.PersonID, amount, captainID, user.UserID);
    }

    private async Task Place(IDiscordInteractionContext context, int seasonID, int playerID, int amount, int captainID, int userID)
        => await context.Reply(await _bids.BidAsync(seasonID, new PlaceBidDto { PersonID = playerID, Amount = amount, CaptainID = captainID }, userID) + ".");

    /// <summary>A player picked from the draft channel's menu, or a bid's Bid button: the form that asks how much.</summary>
    public async Task OpenBidForm(IDiscordInteractionContext context, int seasonID, int playerID)
    {
        if (await _caller.RequireBeforeResponding(context, DiscordCaller.Roles.Anyone) is null)
            return;
        // Only this player: Discord gives a form three seconds to open
        if (await _bids.PlayerUpAsync(seasonID, playerID) is not { } player)
        {
            await context.EphemeralResponse(await _bids.SignedUpLateAsync(seasonID, playerID) ? BidDraftService.SignedUpLate : "The bidding on this player is over.");
            return;
        }
        // Discord's limits: a title and a label of 45 characters
        var title = $"Bid on {player.Name}";
        await context.Interaction.SendResponseAsync(InteractionCallback.Modal(new ModalProperties(DiscordModalsContants.DraftBidWithParams(seasonID, playerID), title[..Math.Min(title.Length, 45)])
        {
            new LabelProperties($"Your bid ({player.LowestBid} or more)", new TextInputProperties(AmountInput, TextInputStyle.Short) { Required = true, MaxLength = AmountMaxLength }),
        }));
    }

    /// <summary>The form's answer: a bid for the caller's own team.</summary>
    public async Task SaveBid(IDiscordModalInteractionContext context, int seasonID, int playerID)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } user)
            return;
        if (!int.TryParse(ModalAnswers.Text(context.Components, AmountInput)?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
        {
            await context.Reply(NotANumber);
            return;
        }
        await Place(context, seasonID, playerID, amount, user.UserID, user.UserID);
    }

    /// <summary>The reply deferred, and whether the caller is staff.</summary>
    private async Task<bool> IsStaff(IDiscordInteractionContext context)
    {
        await context.Defer(ephemeral: true);
        return await _caller.Require(context, DiscordCaller.Roles.Staff) is not null;
    }

    public async Task Settings(IDiscordInteractionContext context, string? season, DraftSettingsChange change)
    {
        if (!await IsStaff(context) || await _lookups.SeasonFor(context, season, SeasonPurpose.Upcoming, SeasonViewer.Staff) is not int id)
            return;
        var now = (await _bids.SettingsAsync(id))!;
        var settings = new DraftSettingsDto
        {
            DraftType = change.Type ?? now.DraftType,
            Budget = change.Money ?? now.Budget,
            TeamSize = change.TeamSize ?? now.TeamSize,
            MinimumBid = change.LowestBid ?? now.MinimumBid,
            MinimumRaise = change.LowestRaise ?? now.MinimumRaise,
            BidSeconds = change.BidMinutes is { } minutes ? (int)Math.Round(Math.Clamp(minutes * 60, 0, int.MaxValue)) : now.BidSeconds,
        };
        await _bids.SetSettingsAsync(id, settings);
        await context.Reply(settings.DraftType is DraftType.Snake
            ? "The season is drafted in turns (snake)."
            : $"The season is drafted by bids: {settings.Budget} for each team unless you set another for it, bids from {settings.MinimumBid}, raises from {settings.MinimumRaise}, "
                + $"{settings.TeamSize} players a team, {settings.Rules.BidTime} a bid.");
    }

    /// <summary>The money of the team <paramref name="captain"/> captains; null: the season's amount.</summary>
    public async Task SetMoney(IDiscordInteractionContext context, string? season, string captain, int? money)
    {
        if (!await IsStaff(context) || await BoardFor(context, season, SeasonViewer.Staff) is not { } board)
            return;
        if (Named(Captains(board), captain) is not { TeamID: int teamID } named)
        {
            await context.Reply(NoSuchCaptain);
            return;
        }
        await _bids.SetMoneyAsync(board.SeasonID, [new TeamMoneyDto { TeamID = teamID, Money = money }]);
        await context.Reply(money is int typed ? $"{named.Name}'s team has {typed}." : $"{named.Name}'s team has the season's {board.Settings.Budget}.");
    }

    public async Task SetValue(IDiscordInteractionContext context, string? season, string player, int? value)
    {
        if (!await IsStaff(context) || await BoardFor(context, season, SeasonViewer.Staff) is not { } board)
            return;
        if (Named(Players(board), player) is not { } named)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        await _bids.SetValuesAsync(board.SeasonID, [new PlayerValueDto { PersonID = named.PersonID, Value = value }]);
        await context.Reply(value is int worth ? $"{named.Name} is worth {worth}." : $"{named.Name} has no value now.");
    }

    /// <summary>Half of what the league's last bid draft paid for the players with no value, the price beside it: shown, and with <paramref name="save"/> set as their values.</summary>
    public async Task FillValues(IDiscordInteractionContext context, string? season, bool save)
    {
        if (!await IsStaff(context) || await _lookups.SeasonFor(context, season, SeasonPurpose.Upcoming, SeasonViewer.Staff) is not int id)
            return;
        if (await (save ? _bids.FillValuesAsync(id) : _bids.LastBidDraftAsync(id)) is not { } last)
        {
            await context.Reply(BidDraftService.NoLastBidDraft + ".");
            return;
        }
        var embed = CommandReplies.Embed(save ? "Player values filled in" : "Player values to fill in", _urls.Draft(id), (save, last.Prices.Count) switch
        {
            (_, 0) => $"No player without a value was bought in {last.SeasonName}.",
            (true, _) => $"Half of what was paid for them in {last.SeasonName} is their value now.",
            _ => $"Half of what was paid for them in {last.SeasonName}. Nothing is saved yet: use the command again with save.",
        });
        embed.Fields =
        [
            new EmbedFieldProperties().WithName("Players").WithValue(CommandReplies.FieldLines([.. last.Prices.Select(p => $"{p.Name} · {p.Value} (paid {p.Price})")], "None.")),
            new EmbedFieldProperties().WithName("The captains' money then").WithValue(CommandReplies.FieldLines([.. last.Money.Select(m => $"{m.Name} · {m.Money}")], "None captained a team.")),
        ];
        await context.Reply(embed);
    }

    public async Task RemoveBid(IDiscordInteractionContext context, string? season, string player)
    {
        if (!await IsStaff(context) || await BoardFor(context, season, SeasonViewer.Staff) is not { } board)
            return;
        if (Named(Players(board), player) is not { } named)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        await _bids.RemoveBidAsync(board.SeasonID, named.PersonID);
        await context.Reply($"The bid on {named.Name} is taken away.");
    }

    public async Task EndBidding(IDiscordInteractionContext context, string? season, bool ended)
    {
        if (!await IsStaff(context) || await _lookups.SeasonFor(context, season, SeasonPurpose.Upcoming, SeasonViewer.Staff) is not int id)
            return;
        await _bids.EndBiddingAsync(id, ended);
        await context.Reply(ended ? "The bidding is over." : "The bidding is open again.");
    }

    /// <summary>
    /// The players (or captains) of a season's bid draft whose name has <paramref name="input"/>, for an option's choices: the season
    /// picked (<paramref name="season"/>), else the next to start.
    /// </summary>
    public async Task<List<ApplicationCommandOptionChoiceProperties>> Choices(string? input, ulong discordUserID, bool captains, string? season = null)
    {
        if (await _lookups.Season(season, SeasonPurpose.Upcoming, await _caller.Viewer(discordUserID)) is not int id)
            return [];
        var choices = await _cache.GetOrCreateAsync($"bid-draft-choices:{id}:{captains}",
            async ct => captains ? Captains(await _bids.BoardAsync(id, ct)) : Players(await _bids.BoardAsync(id, ct)), ForAFewSeconds);
        return [.. choices
            .Where(p => p.Name.Contains((input ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            .Take(25)
            .Select(p => new ApplicationCommandOptionChoiceProperties(
                CommandLookups.ChoiceName(p.Bid is int bid ? $"{p.Name} · {bid}" : p.Name), CommandLookups.ChoiceValue(p.PersonID)))];
    }
}

/// <summary>The choices for a bid draft's player option: those still up.</summary>
public class DraftPlayerAutocomplete(BidDraftCommandsHandler bids) : IAutocompleteProvider<AutocompleteInteractionContext>
{
    public async ValueTask<IEnumerable<ApplicationCommandOptionChoiceProperties>?> GetChoicesAsync(NetCord.ApplicationCommandInteractionDataOption option,
        AutocompleteInteractionContext context)
        => await bids.Choices(option.Value, context.User.Id, captains: false, SeasonPicked(context.Interaction.Data.Options));

    /// <summary>The season option's value among the command's options; null before one is picked.</summary>
    internal static string? SeasonPicked(IEnumerable<NetCord.ApplicationCommandInteractionDataOption> options) => RescheduleTimeAutocomplete.Find(options, "season")?.Value;
}

/// <summary>The choices for a bid draft's captain option.</summary>
public class DraftCaptainAutocomplete(BidDraftCommandsHandler bids) : IAutocompleteProvider<AutocompleteInteractionContext>
{
    public async ValueTask<IEnumerable<ApplicationCommandOptionChoiceProperties>?> GetChoicesAsync(NetCord.ApplicationCommandInteractionDataOption option,
        AutocompleteInteractionContext context)
        => await bids.Choices(option.Value, context.User.Id, captains: true, DraftPlayerAutocomplete.SeasonPicked(context.Interaction.Data.Options));
}
