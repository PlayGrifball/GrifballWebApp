using System.ComponentModel;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Application.Tools;

/// <summary>A season's bid draft as its board shows it: open to anyone, as the page is.</summary>
public class BidDraftTools(ToolCaller caller, SeasonService seasons, SeasonVisibility visibility, BidDraftService bids)
{
    [Description("A season's bid draft, as its draft board shows it: its rules, each team's money and places left, and the players still up "
        + "with their value, highest bid and when it wins (UTC). For a season drafted in turns (snake) it says so.")]
    public async Task<BidDraftDto> GetBidDraft(
        [Description("The season's ID; left out, the next to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        var season = await StaffSeasons.SeasonOrDefault(seasons, visibility, caller, seasonID, SeasonPurpose.Upcoming, ct);
        return await bids.BoardAsync(season, ct) ?? throw new ToolException(BidDraftService.NotABidDraft + ".");
    }
}

/// <summary>
/// A captain's bid in a bid draft, as its draft board and /draft bid make it, on the same service, whose refusal is the answer. Apart
/// from staff's tools: the chats give a player no tool that changes data, so only the MCP server has it.
/// </summary>
public class BidTools(ToolCaller caller, SeasonService seasons, SeasonVisibility visibility, BidDraftService bids)
{
    [Description("Bids on a player in a season's bid draft (get_bid_draft has the players and the lowest bid each takes): for your own team when "
        + "you are a captain, or, as a commissioner or sysadmin, for the captain named. A bid can't be taken back.")]
    [ToolRoles(SiteRoles.Player, SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> PlaceBid(
        [Description("The player's user ID.")] int personID,
        [Description("The bid.")] int amount,
        [Description("The captain's user ID the bid is for; left out, you.")] int? captainID = null,
        [Description("The season's ID; left out, the next to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        var season = await StaffSeasons.SeasonOrDefault(seasons, visibility, caller, seasonID, SeasonPurpose.Upcoming, ct);
        return await bids.BidAsync(season, new PlaceBidDto { PersonID = personID, Amount = amount, CaptainID = captainID }, caller.Me(), ct) + ".";
    }
}

/// <summary>
/// What staff do in a bid draft, as its draft board and /admin draft do it, on the same service: setting how a season is drafted and
/// what players are worth, the teams' money, taking a bid away, ending the bidding. The service's refusal is the answer.
/// </summary>
public class BidDraftActionTools(ToolCaller caller, SeasonService seasons, SeasonVisibility visibility, BidDraftService bids)
{
    private Task<int> Season(int? seasonID, CancellationToken ct) => StaffSeasons.SeasonOrDefault(seasons, visibility, caller, seasonID, SeasonPurpose.Upcoming, ct);

    [Description("Sets how a season is drafted (in turns, snake, or by bids; until the draft starts) and a bid draft's rules (while the captains are "
        + "unlocked), as the season editor does. What is left out stays as it is. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<DraftSettingsDto> SetDraftSettings(
        [Description("True for a bid draft, false for snake.")] bool? byBids = null,
        [Description("Each team's money, unless another is typed for it (set_team_money).")] int? budget = null,
        [Description("How many players a team buys up to, its captain counted.")] int? teamSize = null,
        [Description("The lowest bid on a player.")] int? minimumBid = null,
        [Description("The least a bid must add to the last.")] int? minimumRaise = null,
        [Description("How many seconds the highest bid must stand to win.")] int? bidSeconds = null,
        [Description("The season's ID; left out, the next to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        var season = await Season(seasonID, ct);
        var now = (await bids.SettingsAsync(season, ct))!;
        var type = now.DraftType;
        if (byBids is bool chosen)
            type = chosen ? DraftType.Bid : DraftType.Snake;
        var settings = new DraftSettingsDto
        {
            DraftType = type,
            Budget = budget ?? now.Budget,
            TeamSize = teamSize ?? now.TeamSize,
            MinimumBid = minimumBid ?? now.MinimumBid,
            MinimumRaise = minimumRaise ?? now.MinimumRaise,
            BidSeconds = bidSeconds ?? now.BidSeconds,
        };
        await bids.SetSettingsAsync(season, settings, ct);
        return settings;
    }

    [Description("Sets a team's money in a season's bid draft, whoever captains it: never less than it has spent and bid. Only while the captains "
        + "are unlocked, but for the amount it has, which says a new captain's money was checked. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> SetTeamMoney(
        [Description("The team's ID (get_bid_draft has the teams).")] int teamID,
        [Description("The team's money; left out, the season's amount.")] int? money = null,
        [Description("The season's ID; left out, the next to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        await bids.SetMoneyAsync(await Season(seasonID, ct), [new TeamMoneyDto { TeamID = teamID, Money = money }], ct);
        return money is int typed ? $"The team has {typed}." : "The team has the season's amount.";
    }

    [Description("Sets what a player is worth in a season's bid draft: the lowest bid on them. A captain has no value. Only while the captains are unlocked. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> SetPlayerValue(
        [Description("The player's user ID.")] int personID,
        [Description("Their value; left out, none.")] int? value = null,
        [Description("The season's ID; left out, the next to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        await bids.SetValuesAsync(await Season(seasonID, ct), [new PlayerValueDto { PersonID = personID, Value = value }], ct);
        return value is int worth ? $"The player is worth {worth}." : "The player has no value now.";
    }

    [Description("What was paid in the league's last bid draft for a season's players who have no value yet (price), the value that makes "
        + "for each (value: half the price, down to a step of the lowest raise, at least the lowest bid, at most what a team can bid first), and "
        + "what its captains had to spend then (only a hint). With save, those values are set, never over one that is set; without, nothing "
        + "changes: show both numbers first. Only while the captains are unlocked. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<LastBidDraftDto> FillPlayerValues(
        [Description("True to save the values.")] bool save = false,
        [Description("The season's ID; left out, the next to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        var season = await Season(seasonID, ct);
        return await (save ? bids.FillValuesAsync(season, ct) : bids.LastBidDraftAsync(season, ct)) ?? throw new ToolException(BidDraftService.NoLastBidDraft + ".");
    }

    [Description("Takes the highest bid on a player of a bid draft away: no bid on them then. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> RemoveBid(
        [Description("The player's user ID.")] int personID,
        [Description("The season's ID; left out, the next to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        await bids.RemoveBidAsync(await Season(seasonID, ct), personID, ct);
        return "The bid is taken away.";
    }

    [Description("Ends a bid draft's bidding, so the captains pick the players left in turn, or opens it again. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> SetBiddingEnded(
        [Description("True to end it, false to open it again.")] bool ended,
        [Description("The season's ID; left out, the next to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        await bids.EndBiddingAsync(await Season(seasonID, ct), ended, ct);
        return ended ? "The bidding is over." : "The bidding is open again.";
    }
}
