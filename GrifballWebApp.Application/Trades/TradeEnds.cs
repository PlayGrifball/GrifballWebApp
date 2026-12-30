using System.Linq.Expressions;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Trades;

/// <summary>What a change of a season's teams does to their trades, in that change's own save, by those who make it.</summary>
internal static class TradeEnds
{
    /// <summary>A team has another captain now: its open trades are closed, as both captains no longer agree (<see cref="Trade.CaptainReplaced"/>).</summary>
    public static async Task CaptainReplacedAsync(IApplicationDbContext context, int teamID, DateTime at, CancellationToken ct)
    {
        foreach (var trade in await WithTeams(context).Where(Trade.Open).Where(t => t.TeamID == teamID || t.OtherTeamID == teamID).ToListAsync(ct))
            trade.CaptainReplaced(at);
    }

    /// <summary>The trades <paramref name="which"/> go, as a team of theirs does: a trade is between two teams.</summary>
    public static async Task RemoveAsync(IApplicationDbContext context, Expression<Func<Trade, bool>> which, CancellationToken ct)
    {
        var trades = await context.Trades.Where(which).ToListAsync(ct);
        foreach (var trade in trades)
            trade.Remove();
        context.Trades.RemoveRange(trades);
    }

    private static IQueryable<Trade> WithTeams(IApplicationDbContext context) => context.Trades.Include(t => t.Team).Include(t => t.OtherTeam);
}
