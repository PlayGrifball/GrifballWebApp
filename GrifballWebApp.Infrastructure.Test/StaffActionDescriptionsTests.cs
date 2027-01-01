using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Audit;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// What each domain event the staff audit log keeps says: its action name, subject, one-line summary and site link, from what the
/// event's aggregate carries (a name when it has one, else the ID) and never from the database.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class StaffActionDescriptionsTests
{
    private static readonly DateTime At = new(2026, 12, 2, 18, 30, 0, DateTimeKind.Utc);

    private static Season Winter() => Season.Seed(seasonName: "Winter", seasonID: 12);
    private static Team Alpha() => Team.Seed(teamName: "Alpha", seasonID: 12, teamID: 40);
    private static Team Beta() => Team.Seed(teamName: "Beta", seasonID: 12, teamID: 41);

    [Test]
    public void SignupEvents_NameThePlayerByIDAndTheSeason_AndLinkToItsSignups()
    {
        var signup = SeasonSignup.Seed(Winter());
        var unloaded = SeasonSignup.Seed(7, 9);

        StaffActionEntry[] entries =
        [
            StaffActionDescriptions.Of(new PlayerSignedUp(signup, ByStaff: true)),
            StaffActionDescriptions.Of(new SignupChanged(signup, ByStaff: true)),
            StaffActionDescriptions.Of(new SignupWithdrawn(unloaded, ByStaff: true)),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries.Select(e => e.Action), Is.EqualTo(new List<string> { "Signup added", "Signup changed", "Signup withdrawn" }));
            Assert.That(entries[0].Summary, Is.EqualTo("User #0 added to the signups of Winter"));
            Assert.That(entries[2].Summary, Is.EqualTo("User #9 withdrawn from the signups of Season 7 (can sign up again)"));
            Assert.That(entries[2].Subject, Is.EqualTo("signup:7:9"));
            Assert.That(entries[2].Link, Is.EqualTo("/season/7/signups"));
        }
    }

    [Test]
    public void TheSignupWithdrawalsChoice_IsInTheAuditLog_AndSoIsLiftingIt()
    {
        var signup = SeasonSignup.Seed(Winter());
        var withdrawal = SignupWithdrawal.Seed(12, 9);

        StaffActionEntry[] entries =
        [
            StaffActionDescriptions.Of(new SignupWithdrawn(signup, ByStaff: true, CannotSignUpAgain: true)),
            StaffActionDescriptions.Of(new SignupWithdrawn(signup, ByStaff: true, CannotSignUpAgain: false)),
            StaffActionDescriptions.Of(new SignupWithdrawalLifted(withdrawal)),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries[0].Summary, Does.Contain("can't sign up again"));
            Assert.That(StaffActionDescriptions.Of(new SignupWithdrawn(signup, ByStaff: true, CannotSignUpAgain: true, Reason: "No show to two games")).Summary, Does.Contain("reason: No show to two games"));
            Assert.That(entries[1].Summary, Does.Contain("can sign up again"));
            Assert.That((entries[2].Action, entries[2].Summary), Is.EqualTo(("Signup allowed again", "User #9 allowed to sign up for Season 12 again")));
        }
    }

    [Test]
    public void AWithdrawalsWholeReason_SurvivesIntoTheAuditLogsRow_OfTheLongestAllowed()
    {
        var signup = SeasonSignup.Seed(Winter());
        var reason = new string('r', SignupWithdrawal.MaxReasonLength - 1) + "!";

        var entry = StaffActionDescriptions.Of(new SignupWithdrawn(signup, ByStaff: true, CannotSignUpAgain: true, Reason: reason));
        var row = StaffAction.Record(7, At, entry.Action, entry.Summary, entry.Link);

        Assert.That(row.Summary, Does.EndWith(reason + ")"), "the row holds the reason whole, to its last character");
    }

    [Test]
    public void SeasonEvents_NameTheSeason_AndLinkToIt()
    {
        var season = Winter();
        var announced = Winter();
        announced.Announce(At, At);
        var locked = Season.Seed(seasonName: "Winter", seasonID: 12, captainsLocked: true);
        var scheduled = Winter();
        scheduled.Schedule(At.AddDays(-30), At.AddDays(-20), At.AddDays(-10), At, At.AddDays(30));

        StaffActionEntry[] entries =
        [
            StaffActionDescriptions.Of(new SeasonCreated(season)),
            StaffActionDescriptions.Of(new SeasonEdited(season)),
            StaffActionDescriptions.Of(new SeasonAnnounced(season)),
            StaffActionDescriptions.Of(new SeasonAnnounced(announced)),
            StaffActionDescriptions.Of(new SeasonScheduled(scheduled)),
            StaffActionDescriptions.Of(new SeasonAwardsChanged(season)),
            StaffActionDescriptions.Of(new SeasonAwardsPublished(season, ["MVP", "Best Duo"], [])),
            StaffActionDescriptions.Of(new SeasonChampionsChanged(season)),
            StaffActionDescriptions.Of(new SeasonTimeslotsChanged(season)),
            StaffActionDescriptions.Of(new CaptainsLockChanged(locked)),
            StaffActionDescriptions.Of(new CaptainsLockChanged(season)),
            StaffActionDescriptions.Of(new SeasonCopiedFrom(season)),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries.Select(e => e.Action), Is.EqualTo(new List<string>
            {
                "Season created", "Season edited", "Season announced", "Season announced", "Season scheduled", "Season awards changed", "Season awards published",
                "Season champions changed", "Season timeslots changed", "Captains lock changed", "Captains lock changed", "Season copied from",
            }));
            Assert.That(entries.Select(e => e.Link), Is.All.EqualTo("/season/12"));
            Assert.That(entries.Select(e => e.Subject), Is.All.EqualTo("season:12"));
            Assert.That(entries[0].Summary, Is.EqualTo("Winter"));
            Assert.That(entries[2].Summary, Is.EqualTo("Winter: not public"));
            Assert.That(entries[3].Summary, Is.EqualTo("Winter: public from 2026-12-02 18:30 UTC"));
            Assert.That(entries[4].Summary, Does.StartWith("Winter: ").And.Contain("2026-12-02 18:30 UTC to 2027-01-01 18:30 UTC"));
            Assert.That(entries[9].Summary, Is.EqualTo("Winter: captains locked"));
            Assert.That(entries[10].Summary, Is.EqualTo("Winter: captains unlocked"));
        }
    }

    [Test]
    public void AwardVoting_IsToldByWhatChanged_AndNeverByAVote()
    {
        var season = Winter();
        var entries = new[] { AwardVotingChange.SetUp, AwardVotingChange.Opened, AwardVotingChange.ClosingChanged, AwardVotingChange.Closed, AwardVotingChange.Reopened }
            .Select(change => StaffActionDescriptions.Of(new AwardVotingChanged(season, change))).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries.Select(e => e.Action), Is.EqualTo(new List<string> { "Award voting set up", "Award voting opened", "Award voting closing time changed", "Award voting closed", "Award voting reopened" }));
            Assert.That(entries.Select(e => e.Subject), Is.All.EqualTo("season:12"));
            Assert.That(entries.Select(e => e.Link), Is.All.EqualTo("/season/12"));
        }
    }

    [Test]
    public void SeasonRulesEvents_SayWhatHappenedToWhichSeasonsRules_AndLinkToThem()
    {
        var rules = SeasonRules.Draft(12, """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Test"}]}]}""");

        StaffActionEntry[] entries =
        [
            StaffActionDescriptions.Of(new SeasonRulesChanged(rules, SeasonRulesChange.Written)),
            StaffActionDescriptions.Of(new SeasonRulesChanged(rules, SeasonRulesChange.Published)),
            StaffActionDescriptions.Of(new SeasonRulesChanged(rules, SeasonRulesChange.Unpublished)),
            StaffActionDescriptions.Of(new SeasonRulesChanged(rules, SeasonRulesChange.CopiedFrom, 9)),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries.Select(e => e.Action), Is.EqualTo(new List<string>
            {
                "Season rules written", "Season rules published", "Season rules unpublished", "Season rules copied",
            }));
            Assert.That(entries.Select(e => e.Summary), Is.EqualTo(new List<string>
            {
                "Season 12: rules written", "Season 12: rules published", "Season 12: rules taken back to a draft", "Season 12: rules copied from season 9",
            }));
            Assert.That(entries.Select(e => e.Subject), Is.All.EqualTo("seasonrules:12"));
            Assert.That(entries.Select(e => e.Link), Is.All.EqualTo("/season/12/rules"));
        }
    }

    [Test]
    public void ASeasonWithoutAName_IsItsID()
        => Assert.That(StaffActionDescriptions.Of(new SeasonEdited(Season.Seed(seasonName: " ", seasonID: 7))).Summary, Is.EqualTo("Season 7"));

    [Test]
    public void TeamEvents_NameTheTeam_AndLinkToItsPage()
    {
        var team = Alpha();
        var beta = Beta();

        StaffActionEntry[] entries =
        [
            StaffActionDescriptions.Of(new TeamFormed(team)),
            StaffActionDescriptions.Of(new TeamRenamed(team)),
            StaffActionDescriptions.Of(new TeamCaptainChanged(team)),
            StaffActionDescriptions.Of(new TeamRosterChanged(team, [1, 2, 3])),
            StaffActionDescriptions.Of(new TeamRosterChanged(team, [1])),
            StaffActionDescriptions.Of(new TeamDisbanded(team, [1, 2])),
            StaffActionDescriptions.Of(new PlayerDrafted(team, 5, 2, 9)),
            StaffActionDescriptions.Of(new PlayerUndrafted(team, 5, 9)),
            StaffActionDescriptions.Of(new PickMoved(team, team, 5, 3, 9, 9)),
            StaffActionDescriptions.Of(new PickMoved(team, beta, 5, 3, 9, 8)),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries.Select(e => e.Action), Is.EqualTo(new List<string>
            {
                "Team formed", "Team renamed", "Team captain changed", "Team roster changed", "Team roster changed", "Team disbanded",
                "Player drafted", "Player undrafted", "Pick moved", "Pick moved",
            }));
            Assert.That(entries[..9].Where((_, i) => i != 5).Select(e => e.Link), Is.All.EqualTo("/season/12/team/40"));
            Assert.That(entries[5].Link, Is.EqualTo("/season/12"), "A disbanded team has no page left: the season's");
            Assert.That(entries[9].Link, Is.EqualTo("/season/12/team/41"), "A pick traded away is on the page of the team it went to");
            Assert.That(entries.Select(e => e.Summary), Is.EqualTo(new List<string>
            {
                "Alpha", "Now Alpha", "Alpha: no captain", "Alpha: 3 players changed", "Alpha: 1 player changed", "Alpha with 2 players",
                "User #5 to Alpha in round 2", "User #5 off Alpha", "User #5 to round 3 of Alpha", "User #5 from Alpha to Beta, round 3",
            }));
            Assert.That(entries.Select(e => e.Subject), Is.EqualTo(new List<string>
            {
                "team:40", "team:40", "team:40", "team:40", "team:40", "team:40",
                "team:40:user:5", "team:40:user:5", "team:40:user:5", "team:41:user:5",
            }), "A player's own subject, so two picks of one commit are two entries");
        }
    }

    [TestCase(RosterLeave.Traded, "traded")]
    [TestCase(RosterLeave.QuitSeasonEarly, "quit the season early")]
    [TestCase(RosterLeave.Banned, "banned")]
    [TestCase(RosterLeave.RemovedByStaff, "removed by staff")]
    public void RosterChanges_NameThePlayer_TheTeam_AndWhyTheyLeft(RosterLeave why, string said)
    {
        var joined = StaffActionDescriptions.Of(new PlayerJoinedTeam(Alpha(), 5, RosterJoin.AddedByStaff));
        var left = StaffActionDescriptions.Of(new PlayerLeftTeam(Alpha(), 5, why));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((joined.Action, joined.Summary, joined.Link, joined.Subject),
                Is.EqualTo(("Player joined a team", "User #5 to Alpha", "/season/12/team/40", "team:40:user:5")));
            Assert.That((left.Action, left.Summary, left.Link), Is.EqualTo(("Player left a team", $"User #5 off Alpha: {said}", "/season/12/team/40")));
        }
    }

    [Test]
    public void APlayerAddedSinceAnEarlierTime_SaysWhen()
        => Assert.That(StaffActionDescriptions.Of(new PlayerJoinedTeam(Alpha(), 5, RosterJoin.AddedByStaff, new DateTime(2026, 11, 29, 18, 30, 0, DateTimeKind.Utc))).Summary,
            Is.EqualTo("User #5 to Alpha, since 2026-11-29 18:30 UTC"));

    [Test]
    public void APlayerTakenOffSinceAnEarlierTime_SaysWhen()
        => Assert.That(StaffActionDescriptions.Of(new PlayerLeftTeam(Alpha(), 5, RosterLeave.Banned, new DateTime(2026, 11, 29, 18, 30, 0, DateTimeKind.Utc))).Summary,
            Is.EqualTo("User #5 off Alpha: banned, since 2026-11-29 18:30 UTC"));

    [Test]
    public void ATeamWithoutAName_IsItsID()
        => Assert.That(StaffActionDescriptions.Of(new TeamFormed(Team.Seed(teamName: "", seasonID: 12, teamID: 41))).Summary, Is.EqualTo("Team 41"));

    [Test]
    public void MatchEvents_NameTheTeams_WhenTheyAreLoaded_AndLinkToTheMatch()
    {
        var season = Winter();
        var alpha = Alpha();
        var beta = Beta();
        var match = SeasonMatch.Seed(season, alpha, beta, scheduledTime: At);
        match.SeasonMatchID = 55;
        var bare = SeasonMatch.Seed(12, null, null);
        bare.SeasonMatchID = 56;

        StaffActionEntry[] entries =
        [
            StaffActionDescriptions.Of(new SeasonMatchCreated(match)),
            StaffActionDescriptions.Of(new SeasonMatchCanceled(match)),
            StaffActionDescriptions.Of(new SeasonMatchScheduled(match)),
            StaffActionDescriptions.Of(new SeasonMatchScheduled(bare)),
            StaffActionDescriptions.Of(new SeasonMatchTeamsChanged(match)),
            StaffActionDescriptions.Of(new SeasonMatchDecided(match, SeasonMatchDecision.Forfeit)),
            StaffActionDescriptions.Of(new SeasonMatchReopened(match)),
            StaffActionDescriptions.Of(new SeasonMatchResultChanged(bare)),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries.Select(e => e.Action), Is.EqualTo(new List<string>
            {
                "Match created", "Match canceled", "Match scheduled", "Match scheduled", "Match teams changed", "Match decided", "Match reopened", "Match result changed",
            }));
            Assert.That(entries.Select(e => e.Summary), Is.EqualTo(new List<string>
            {
                "Match 55: Alpha vs Beta", "Match 55: Alpha vs Beta", "Match 55: Alpha vs Beta at 2026-12-02 18:30 UTC", "Match 56 unscheduled",
                "Match 55: Alpha vs Beta", "Match 55: Alpha vs Beta by forfeit", "Match 55: Alpha vs Beta", "Match 56",
            }));
            Assert.That(entries.Select(e => e.Link), Is.EqualTo(new List<string>
            {
                "/seasonmatch/55", "/season/12", "/seasonmatch/55", "/seasonmatch/56", "/seasonmatch/55", "/seasonmatch/55", "/seasonmatch/55", "/seasonmatch/56",
            }));
            Assert.That(entries.Select(e => e.Subject), Is.EqualTo(new List<string> { "match:55", "match:55", "match:55", "match:56", "match:55", "match:55", "match:55", "match:56" }));
        }
    }

    [Test]
    public void ARescheduleChange_SaysItsStatus_AndLinksToItsMatch()
    {
        var reschedule = MatchReschedule.Request(55, null, At, "a game", 7, At);

        var entry = StaffActionDescriptions.Of(new RescheduleChanged(reschedule));

        Assert.That((entry.Action, entry.Summary, entry.Link), Is.EqualTo(("Reschedule changed", "Reschedule of match 55 is pending", "/seasonmatch/55")));
    }

    [Test]
    public void AMerge_NamesTheUsersByID_NeverByTheirLoginNames()
    {
        var merge = UserMerge.Record(At, MergeTrigger.Manual, 3, null, 1, "login-of-source", 2, "login-of-target", "{}", 0, 0, 0);

        var merged = StaffActionDescriptions.Of(new UserMergeChanged(merge));
        merge.Undo(At.AddHours(1), 3, null);
        var undone = StaffActionDescriptions.Of(new UserMergeChanged(merge));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((merged.Action, merged.Summary, merged.Link), Is.EqualTo(("Users merged", "User #1 merged into User #2", "/usermanagement/merges")));
            Assert.That((undone.Action, undone.Summary, undone.Link), Is.EqualTo(("Merge undone", "Merge of User #1 into User #2 undone", "/usermanagement/merges")));
        }
    }

    [Test]
    public void AGamertagClaim_SaysItsStatus_AndLinksToTheClaims()
    {
        var claim = GamertagClaim.Suggest(GamertagClaimKind.SetGamertag, 1234, "Some Tag", "sometag", 9);
        var pending = StaffActionDescriptions.Of(new GamertagClaimChanged(claim));
        claim.Approve(3, At);
        var approved = StaffActionDescriptions.Of(new GamertagClaimChanged(claim));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((pending.Action, pending.Summary, pending.Link), Is.EqualTo(("Gamertag claim pending", "Claim of Some Tag is pending", "/usermanagement/claims")));
            Assert.That((approved.Action, approved.Summary), Is.EqualTo(("Gamertag claim approved", "Claim of Some Tag is approved")));
        }
    }

    [Test]
    public void StatFlagEvents_LinkToTheFlags()
    {
        var flag = StatFlag.Found(StatFlagRule.ScoreDoesNotMatchGoals, null, 8, null, 5, "The score is off", At);

        StaffActionEntry[] entries =
        [
            StaffActionDescriptions.Of(new StatFlagCleared(flag)),
            StaffActionDescriptions.Of(new StatFlagDismissed(flag)),
            StaffActionDescriptions.Of(new StatFlagReopened(flag)),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries.Select(e => e.Action), Is.EqualTo(new List<string> { "Stat flag cleared", "Stat flag dismissed", "Stat flag reopened" }));
            Assert.That(entries.Select(e => e.Link), Is.All.EqualTo("/stat-flags"));
            Assert.That(entries.Select(e => e.Summary), Is.All.EqualTo("Flag 0: The score is off"));
        }
    }

    [Test]
    public void AUserChange_LinksToTheirProfile_ByTheDisplayNameOrTheID()
    {
        var named = User.Seed(userName: "login-name", displayName: "Shown Name", id: 31);
        var unnamed = User.Seed(userName: "login-name", id: 32);

        var withName = StaffActionDescriptions.Of(new UserChanged(named));
        var withoutName = StaffActionDescriptions.Of(new UserChanged(unnamed));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((withName.Action, withName.Summary, withName.Link, withName.Subject), Is.EqualTo(("User changed", "Shown Name", "/profile/31", "user:31")));
            Assert.That(withoutName.Summary, Is.EqualTo("User #32"), "Never the login name");
        }
    }

    [Test]
    public void UsersNamed_AreTheOnesTheMoreSpecificEventsOfACommitName()
    {
        var team = Alpha();
        var merge = UserMerge.Record(At, MergeTrigger.Manual, 3, null, 1, null, 2, null, "{}", 0, 0, 0);
        var claim = GamertagClaim.FromDiscordMatch(10, null, "Tag", "tag", 11);
        var season = new TradeSeason(Season.Seed(seasonName: "Winter", seasonID: 5).WithDates(At.AddDays(-30), At.AddDays(-20), At.AddDays(-15), At.AddDays(-10), At.AddDays(30)), RostersOpen: true, ReachedPlayoffs: false, At);
        var trade = Trade.Offer(season, TradingTeam("Reds", 10, 30, 31), 31, TradingTeam("Blues", 20, 32, 33), 33, 30).Trade!;
        var flag = StatFlag.Found(StatFlagRule.ScoreDoesNotMatchGoals, null, 8, null, 12, "r", At);
        var flagWithoutPlayer = StatFlag.Found(StatFlagRule.ScoreDoesNotMatchGoals, null, 9, null, null, "r", At);
        IDomainEvent[] commit =
        [
            new PlayerDrafted(team, 20, 1, null), new PlayerUndrafted(team, 21, null), new PickMoved(team, team, 22, 1, null, null),
            new TeamRosterChanged(team, [23, 24]), new TeamDisbanded(team, [25]), new UserMergeChanged(merge), new GamertagClaimChanged(claim),
            new StatFlagCleared(flag), new StatFlagDismissed(flag), new StatFlagReopened(flagWithoutPlayer), new SeasonEdited(Winter()),
            new PlayerJoinedTeam(team, 26, RosterJoin.AddedByStaff), new PlayerLeftTeam(team, 27, RosterLeave.Banned),
            new TradeChanged(trade),
        ];

        var named = StaffActionDescriptions.UsersNamed(commit);

        Assert.That(named, Is.EquivalentTo(new List<int> { 20, 21, 22, 23, 24, 25, 26, 27, 31, 33, 1, 2, 10, 11, 12 }));

        static Team TradingTeam(string name, int teamID, int captain, int player)
        {
            var trading = Team.Drafted(5, name, captain, 1);
            trading.TeamID = teamID;
            trading.SetCaptain(captain);
            trading.Draft(player);
            return trading;
        }
    }
}
