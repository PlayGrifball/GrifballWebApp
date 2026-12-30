using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The model as the database had it before AddSeasonSourceLinks: Seasons without HistoricalSourceLinks. A migration
/// test that seeds a database migrated to before then writes its seasons through this, as the model of the day did;
/// today's model reads that column back after the insert. Its own context type, so its own cached model.
/// </summary>
internal sealed class BeforeSeasonSourceLinksContext(DbContextOptions<GrifballContext> options) : GrifballContext(options)
{
    /// <summary>On the same database as <paramref name="context"/>.</summary>
    public static BeforeSeasonSourceLinksContext On(GrifballContext context)
        => new(TestDatabase.Options(context.Database.GetConnectionString()!).Options);

    public static void IgnoreSourceLinks(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Season>().Ignore(s => s.HistoricalSourceLinks);
        // Every database this is for is older than the staff's season awards and their voting (AddStaffSeasonAwards)
        modelBuilder.Entity<Season>().Ignore(s => s.AwardVotingOpenedAt);
        modelBuilder.Entity<Season>().Ignore(s => s.AwardVotingClosesAt);
        modelBuilder.Entity<Season>().Ignore(s => s.AwardVotingClosedAt);
        modelBuilder.Entity<Season>().Ignore(s => s.Ballots);
        modelBuilder.Entity<SeasonAward>().Ignore(a => a.GivenByStaff);
        modelBuilder.Entity<SeasonAward>().Ignore(a => a.IsDraft);
        modelBuilder.Ignore<SeasonAwardVote>();
        modelBuilder.Ignore<SeasonAwardBallot>();
        // Every database this is for is older than the users' picture choice, theme and Late League low priority, which the
        // model would insert and read back
        modelBuilder.Entity<User>().Ignore(u => u.ProfilePicture);
        modelBuilder.Entity<User>().Ignore(u => u.Theme);
        modelBuilder.Entity<User>().Ignore(u => u.LowPriorityGames);
        // And than when and how a player joined a team
        modelBuilder.Entity<TeamPlayer>().Ignore(p => p.JoinedAt);
        modelBuilder.Entity<TeamPlayer>().Ignore(p => p.JoinedBy);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        IgnoreSourceLinks(modelBuilder);
    }
}
