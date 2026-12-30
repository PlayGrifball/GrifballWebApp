using System.ComponentModel;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Trades;

namespace GrifballWebApp.Application.Tools;

/// <summary>Who a tool's caller is to the trades: in a public chat, whoever asks, the public (its answer is read by all).</summary>
internal static class TradeCallers
{
    /// <summary>A step of a trade, whose refusal the model is told in its own words, wherever the tool runs.</summary>
    public static async Task<T> OrRefused<T>(Func<Task<T>> step)
    {
        try
        {
            return await step();
        }
        catch (TradeRefusedException e)
        {
            throw new ToolException(e.Message);
        }
    }

    /// <inheritdoc cref="OrRefused{T}"/>
    public static Task OrRefused(Func<Task> step) => OrRefused(async () =>
    {
        await step();
        return true;
    });

    public static TradeViewer AsTradeViewer(this ToolCaller caller)
        => caller.InPublic ? new TradeViewer(null, false) : new TradeViewer(caller.UserID, SiteRoles.IsInAnyRole(caller.Roles, SiteRoles.Staff));
}

/// <summary>A season's and a team's trades, as their pages show them to the caller.</summary>
public class TradeTools(ToolCaller caller, TradeService trades, SeasonService seasons, SeasonVisibility visibility)
{
    [Description("A season's trades, newest first: each one's ID, the two teams and players, and where it stands. Everyone sees the approved ones; "
        + "the two teams' captains and staff also see offers waiting, declined, withdrawn or rejected.")]
    public async Task<List<TradeDto>> ListSeasonTrades(
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
        => await trades.ListAsync(await StaffSeasons.SeasonOrDefault(seasons, visibility, caller, seasonID, SeasonPurpose.Current, ct), caller.AsTradeViewer(), ct);

    [Description("A team's trades, whether its season still takes any (whyClosed says why not), and, when you captain the team, the players you can offer "
        + "and those of the other teams you can ask for, with their user IDs (for offer_trade).")]
    public async Task<TeamTradesDto> GetTeamTrades([Description("The team's ID.")] int teamID, CancellationToken ct = default)
        => (await visibility.CanSeeTeam(teamID, caller.Viewer, ct) ? await trades.TeamAsync(teamID, caller.AsTradeViewer(), ct) : null)
            ?? throw new ToolException($"There is no team {teamID}: search finds teams by name.");
}

/// <summary>A captain's own actions, as their team's page has them. The service holds each to the captain of the team concerned.</summary>
[ToolRoles(SiteRoles.Player, SiteRoles.Commissioner, SiteRoles.Sysadmin)]
public class CaptainTools(ToolCaller caller, TradeService trades)
{
    [Description("Offers a trade as a team's captain: one of your players for one of another team's of the same season (get_team_trades lists both, with their user IDs). "
        + "The other captain answers it, then a commissioner decides. Not for a captain, not before the draft is over or the season has started, and not once the playoffs start.")]
    public async Task<string> OfferTrade(
        [Description("The season's ID.")] int seasonID,
        [Description("Your player's user ID.")] int playerUserID,
        [Description("The user ID of the player you want for them.")] int otherPlayerUserID,
        CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        var id = await TradeCallers.OrRefused(() => trades.OfferAsync(seasonID, new OfferTradeDto { PlayerUserID = playerUserID, OtherPlayerUserID = otherPlayerUserID }, caller.Me(), ct));
        return $"Trade {id} is offered: the other captain answers it next.";
    }

    [Description("Accepts or declines a trade offered to the team you captain (get_team_trades lists them). Accepted, a commissioner decides it next.")]
    public async Task<string> AnswerTrade(
        [Description("The trade's ID.")] int tradeID,
        [Description("True to accept, false to decline.")] bool accept,
        CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        await TradeCallers.OrRefused(() => trades.AnswerAsync(tradeID, accept, caller.Me(), ct));
        return accept ? "Accepted: a commissioner decides it next." : "Declined.";
    }

    [Description("Takes back a trade the team you captain offered, until it is decided.")]
    public async Task<string> WithdrawTrade([Description("The trade's ID.")] int tradeID, CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        await TradeCallers.OrRefused(() => trades.WithdrawAsync(tradeID, caller.Me(), ct));
        return "Withdrawn.";
    }
}
