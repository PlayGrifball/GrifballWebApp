using GrifballWebApp.Domain.League;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The model as the database had it before AddStaffSeasonAwards: Seasons without the award voting's times and ballots, awards without
/// GivenByStaff and IsDraft. A migration test that seeds a database migrated to before it writes its seasons through this, as the model
/// of the day did; today's model would insert columns that are not there yet. Its own context type, so its own cached model.
/// </summary>
internal sealed class BeforeStaffSeasonAwardsContext(DbContextOptions<GrifballContext> options) : GrifballContext(options)
{
    /// <summary>On the same database as <paramref name="context"/>.</summary>
    public static BeforeStaffSeasonAwardsContext On(GrifballContext context)
        => new(TestDatabase.Options(context.Database.GetConnectionString()!).Options);

    public static void IgnoreStaffSeasonAwards(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Season>().Ignore(s => s.AwardVotingOpenedAt);
        modelBuilder.Entity<Season>().Ignore(s => s.AwardVotingClosesAt);
        modelBuilder.Entity<Season>().Ignore(s => s.AwardVotingClosedAt);
        modelBuilder.Entity<Season>().Ignore(s => s.AwardVotingReopenedAt);
        modelBuilder.Entity<SeasonAward>().Ignore(a => a.FromVote);
        modelBuilder.Entity<Season>().Ignore(s => s.Ballots);
        modelBuilder.Entity<SeasonAward>().Ignore(a => a.GivenByStaff);
        modelBuilder.Entity<SeasonAward>().Ignore(a => a.IsDraft);
        modelBuilder.Ignore<SeasonAwardVote>();
        modelBuilder.Ignore<SeasonAwardBallot>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        IgnoreStaffSeasonAwards(modelBuilder);
    }
}
