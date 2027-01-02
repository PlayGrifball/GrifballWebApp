using GrifballWebApp.Domain.League;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The model as the database had it before AddBidDrafts: Seasons without DraftType, Teams without their draft money, and TeamPlayers and
/// FormerTeamPlayers without WinningBid. A migration
/// test that seeds a database migrated to before then writes its seasons and rosters through this
/// (<see cref="BeforeSeasonSourceLinksContext"/> for an older one).
/// </summary>
internal sealed class BeforeBidDraftsContext(DbContextOptions<GrifballContext> options) : GrifballContext(options)
{
    /// <summary>On the same database as <paramref name="context"/>.</summary>
    public static BeforeBidDraftsContext On(GrifballContext context)
        => new(TestDatabase.Options(context.Database.GetConnectionString()!).Options);

    public static void IgnoreBidDrafts(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Season>().Ignore(s => s.DraftType);
        modelBuilder.Entity<Team>().Ignore(t => t.DraftMoney).Ignore(t => t.DraftMoneyToCheck);
        modelBuilder.Entity<TeamPlayer>().Ignore(p => p.WinningBid);
        modelBuilder.Entity<FormerTeamPlayer>().Ignore(p => p.WinningBid);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        IgnoreBidDrafts(modelBuilder);
        // And than the staff's season awards and their voting (AddStaffSeasonAwards)
        BeforeStaffSeasonAwardsContext.IgnoreStaffSeasonAwards(modelBuilder);
    }
}
