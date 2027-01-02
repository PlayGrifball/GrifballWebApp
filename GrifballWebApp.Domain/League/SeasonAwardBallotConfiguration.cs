using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.League;

public class SeasonAwardBallotConfiguration : IEntityTypeConfiguration<SeasonAwardBallot>
{
    public void Configure(EntityTypeBuilder<SeasonAwardBallot> entity)
    {
        entity.ToTable("SeasonAwardBallots", "Event", tb => tb.IsTemporal());
        entity.HasKey(e => e.SeasonAwardBallotID);
        entity.Property(e => e.Name).HasMaxLength(SeasonAward.NameMaxLength).IsRequired();

        // A part of its season: set up and counted only through it
        entity.HasOne(e => e.Season)
            .WithMany(s => s.Ballots)
            .HasForeignKey(e => e.SeasonID)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasIndex(e => new { e.SeasonID, e.Name }).IsUnique();
    }
}

public class SeasonAwardVoteConfiguration : IEntityTypeConfiguration<SeasonAwardVote>
{
    public void Configure(EntityTypeBuilder<SeasonAwardVote> entity)
    {
        entity.ToTable("SeasonAwardVotes", "Event", tb =>
        {
            // Like every table, with its history: the database keeps it, no page, API, reply or tool shows it
            tb.IsTemporal();
            // One choice: a player or a team
            tb.HasCheckConstraint("CK_Event_SeasonAwardVotes_PlayerOrTeam",
                "(CandidateUserID IS NOT NULL AND CandidateTeamID IS NULL) OR (CandidateUserID IS NULL AND CandidateTeamID IS NOT NULL)");
        });
        entity.HasKey(e => e.SeasonAwardVoteID);

        // Its ballot's: the season cascades to its ballots, which cascade to their votes (one path)
        entity.HasOne(e => e.Ballot)
            .WithMany(b => b.Votes)
            .HasForeignKey(e => e.SeasonAwardBallotID)
            .OnDelete(DeleteBehavior.Cascade);

        // Restrict: a merge moves a voter's and a candidate's votes before the user goes (Season.MergeVotes)
        entity.HasOne(e => e.Voter).WithMany().HasForeignKey(e => e.VoterUserID).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(e => e.CandidateUser).WithMany().HasForeignKey(e => e.CandidateUserID).OnDelete(DeleteBehavior.Restrict).IsRequired(false);
        entity.HasOne(e => e.CandidateTeam).WithMany().HasForeignKey(e => e.CandidateTeamID).OnDelete(DeleteBehavior.NoAction).IsRequired(false);

        entity.HasIndex(e => new { e.SeasonAwardBallotID, e.VoterUserID }).IsUnique();
        entity.HasIndex(e => e.CandidateUserID);
        entity.HasIndex(e => e.CandidateTeamID);
    }
}
