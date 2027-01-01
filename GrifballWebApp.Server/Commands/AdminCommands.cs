using DiscordInterfaces;
using GrifballWebApp.Domain.League;
using NetCord.Services.ApplicationCommands;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// NetCord entry point for /admin: wraps the context and hands off to <see cref="AdminCommandsHandler"/>, which holds each
/// command to its endpoint's role. Keep logic out of here, it is only tested end to end (DiscordTransportTests).
/// </summary>
[SlashCommand("admin", "Commissioner and sysadmin actions (only you see the replies)")]
public class AdminCommands : ApplicationCommandModule<ApplicationCommandContext>
{
    private const string MatchDescription = "The match (search by team)";
    private const string SeasonDescription = "The season (default: the current one)";
    /// <summary>Making matches or a bracket replaces the ones there: never a season by default.</summary>
    private const string RebuiltSeasonDescription = "The season (its matches not played yet are replaced)";
    private const string UpcomingSeasonDescription = "The season (default: the next to start)";
    private readonly AdminCommandsHandler _handler;

    public AdminCommands(AdminCommandsHandler handler)
    {
        _handler = handler;
    }

    [SubSlashCommand("dashboard", "Where a season is, what it still needs, and what waits for staff")]
    public Task Dashboard([SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
        => _handler.Dashboard(Context.ToDiscordContext(), season);

    [SubSlashCommand("overdue", "Matches overdue to be played")]
    public Task Overdue() => _handler.Overdue(Context.ToDiscordContext());

    [SubSlashCommand("medals", "Refresh the Halo medals")]
    public Task Medals() => _handler.RefreshMedals(Context.ToDiscordContext());

    [SubSlashCommand("match", "Season match results")]
    public class Match : ApplicationCommandModule<ApplicationCommandContext>
    {
        private readonly AdminCommandsHandler _handler;

        public Match(AdminCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("report", "Report a Halo game as one of the match's")]
        public Task Report(
            [SlashCommandParameter(Description = MatchDescription, AutocompleteProviderType = typeof(StaffSeasonMatchAutocomplete))] string match,
            [SlashCommandParameter(Name = "match_id", Description = "The game's Halo match ID (default: asked in a form)")] string? gameID = null,
            [SlashCommandParameter(Description = "The series game it replaces (default: none)")] int replaces = 0)
            => _handler.ReportGame(Context.ToDiscordContext(), match, gameID, replaces > 0 ? replaces : null);

        [SubSlashCommand("forfeit", "Forfeit the match")]
        public Task Forfeit(
            [SlashCommandParameter(Description = MatchDescription, AutocompleteProviderType = typeof(StaffSeasonMatchAutocomplete))] string match,
            [SlashCommandParameter(Description = "Who forfeits")] ForfeitSide side)
            => _handler.Forfeit(Context.ToDiscordContext(), match, side);

        [SubSlashCommand("undo", "Undo the match's result")]
        public Task Undo([SlashCommandParameter(Description = MatchDescription, AutocompleteProviderType = typeof(StaffSeasonMatchAutocomplete))] string match)
            => _handler.UndoResult(Context.ToDiscordContext(), match);

        [SubSlashCommand("time", "Schedule the match")]
        public Task Time(
            [SlashCommandParameter(Description = MatchDescription, AutocompleteProviderType = typeof(StaffSeasonMatchAutocomplete))] string match,
            [SlashCommandParameter(Description = "The time in UTC, like 2026-11-20 20:00 (default: asked in a form)")] string? time = null)
            => _handler.SetTime(Context.ToDiscordContext(), match, time);
    }

    [SubSlashCommand("season", "Season setup")]
    public class Season : ApplicationCommandModule<ApplicationCommandContext>
    {
        private readonly AdminCommandsHandler _handler;

        public Season(AdminCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("generate", "Make the season's matches (refused once any is played)")]
        public Task Generate(
            [SlashCommandParameter(Description = RebuiltSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string season,
            [SlashCommandParameter(Name = "home_matches", Description = "Home matches per team")] int homeMatchesPerTeam,
            [SlashCommandParameter(Name = "best_of", Description = "Games per match")] int bestOf)
            => _handler.GenerateMatches(Context.ToDiscordContext(), season, homeMatchesPerTeam, bestOf);
    }

    [SubSlashCommand("rules", "A season's rules (write them on the site)")]
    public class Rules : ApplicationCommandModule<ApplicationCommandContext>
    {
        private readonly SeasonRulesCommandsHandler _handler;

        public Rules(SeasonRulesCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("publish", "Show the season's rules to everyone")]
        public Task Publish([SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Publish(Context.ToDiscordContext(), season, publish: true);

        [SubSlashCommand("unpublish", "Take the season's rules back to a draft only staff see")]
        public Task Unpublish([SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Publish(Context.ToDiscordContext(), season, publish: false);
    }

    [SubSlashCommand("bracket", "Playoff brackets")]
    public class Bracket : ApplicationCommandModule<ApplicationCommandContext>
    {
        private readonly AdminCommandsHandler _handler;

        public Bracket(AdminCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("create", "Make the season's bracket (refused once any of it is played)")]
        public Task Create(
            [SlashCommandParameter(Description = RebuiltSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string season,
            [SlashCommandParameter(Description = "Teams in the bracket")] int participants,
            [SlashCommandParameter(Name = "best_of", Description = "Games per match")] int bestOf,
            [SlashCommandParameter(Name = "double_elimination", Description = "Double elimination (default: asked in a form)")] bool? doubleElimination = null)
            => _handler.CreateBracket(Context.ToDiscordContext(), season, participants, doubleElimination, bestOf);

        [SubSlashCommand("seed", "Seed the bracket by the standings")]
        public Task Seed([SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.SeedBracket(Context.ToDiscordContext(), season);
    }

    [SubSlashCommand("draft", "The draft: its captains, and a bid draft's rules and bids")]
    public class Draft : ApplicationCommandModule<ApplicationCommandContext>
    {
        private readonly AdminCommandsHandler _handler;

        private readonly BidDraftCommandsHandler _bids;

        public Draft(AdminCommandsHandler handler, BidDraftCommandsHandler bids)
        {
            _handler = handler;
            _bids = bids;
        }

        [SubSlashCommand("settings", "How the season is drafted: in turns or by bids, and a bid draft's rules")]
        public Task Settings(
            [SlashCommandParameter(Description = "In turns (snake) or by bids (default: as it is)")] DraftType? type = null,
            [SlashCommandParameter(Description = "Each team's money, unless you set another for it")] int? money = null,
            [SlashCommandParameter(Name = "team_size", Description = "Players a team buys up to, its captain counted")] int? teamSize = null,
            [SlashCommandParameter(Name = "lowest_bid", Description = "The lowest bid on a player")] int? lowestBid = null,
            [SlashCommandParameter(Name = "lowest_raise", Description = "The least a bid must add to the last")] int? lowestRaise = null,
            [SlashCommandParameter(Name = "bid_minutes", Description = "How many minutes the highest bid must stand to win")] double? bidMinutes = null,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _bids.Settings(Context.ToDiscordContext(), season, new DraftSettingsChange(type, money, teamSize, lowestBid, lowestRaise, bidMinutes));

        [SubSlashCommand("money", "Set a team's money in a bid draft")]
        public Task Money(
            [SlashCommandParameter(Description = "The team's captain", AutocompleteProviderType = typeof(DraftCaptainAutocomplete))] string captain,
            [SlashCommandParameter(Description = "The team's money (default: the season's amount)")] int? money = null,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _bids.SetMoney(Context.ToDiscordContext(), season, captain, money);

        [SubSlashCommand("value", "Set what a player is worth in a bid draft")]
        public Task Value(
            [SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(DraftPlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "Their value: the lowest bid on them (default: none)")] int? value = null,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _bids.SetValue(Context.ToDiscordContext(), season, player, value);

        [SubSlashCommand("fill-values", "Give players with no value half of what was paid for them in the league's last bid draft")]
        public Task FillValues(
            [SlashCommandParameter(Description = "Save them (default: only show them)")] bool save = false,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _bids.FillValues(Context.ToDiscordContext(), season, save);

        [SubSlashCommand("remove-bid", "Take the highest bid on a player away")]
        public Task RemoveBid(
            [SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(DraftPlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _bids.RemoveBid(Context.ToDiscordContext(), season, player);

        [SubSlashCommand("end-bidding", "End the bidding: the captains pick the players left in turn")]
        public Task EndBidding([SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _bids.EndBidding(Context.ToDiscordContext(), season, ended: true);

        [SubSlashCommand("reopen-bidding", "Open the bidding again")]
        public Task ReopenBidding([SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _bids.EndBidding(Context.ToDiscordContext(), season, ended: false);

        [SubSlashCommand("lock", "Lock the captains")]
        public Task Lock([SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.LockCaptains(Context.ToDiscordContext(), season, @lock: true);

        [SubSlashCommand("unlock", "Unlock the captains")]
        public Task Unlock([SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.LockCaptains(Context.ToDiscordContext(), season, @lock: false);
    }

    [SubSlashCommand("signup", "A player's season signup, also after signups close")]
    public class Signup : ApplicationCommandModule<ApplicationCommandContext>
    {
        private const string PlayerDescription = "The player";
        private readonly AdminCommandsHandler _handler;

        public Signup(AdminCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("add", "Sign a player up (a form asks for their choices)")]
        public Task Add(
            [SlashCommandParameter(Description = PlayerDescription, AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.SignupAdd(Context.ToDiscordContext(), season, player);

        [SubSlashCommand("edit", "Correct a player's signup (a form shows their choices)")]
        public Task Edit(
            [SlashCommandParameter(Description = PlayerDescription, AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.SignupEdit(Context.ToDiscordContext(), season, player);

        [SubSlashCommand("allow", "Let a player sign up again (lifts a withdrawal that said they can't)")]
        public Task Allow(
            [SlashCommandParameter(Description = PlayerDescription, AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.SignupAllow(Context.ToDiscordContext(), season, player);

        [SubSlashCommand("withdraw", "Withdraw a player's signup (refused for a player already on a team)")]
        public Task Withdraw(
            [SlashCommandParameter(Description = PlayerDescription, AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null,
            [SlashCommandParameter(Name = "signup_again", Description = "They can sign up again (default: no, not this season)")] bool signupAgain = false,
            [SlashCommandParameter(Description = "Why, shown to the player (optional, up to 300 characters)", MaxLength = Domain.League.SignupWithdrawal.MaxReasonLength)] string? reason = null)
            => _handler.SignupWithdraw(Context.ToDiscordContext(), season, player, signupAgain, reason);
    }

    [SubSlashCommand("roster", "A team's roster, once its draft is over or its season has started")]
    public class Roster : ApplicationCommandModule<ApplicationCommandContext>
    {
        private const string TeamDescription = "The team";
        private readonly RosterCommandsHandler _handler;

        public Roster(RosterCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("add", "Add a player (not a sub) to a team. While the draft is on, this closes the draft board for good")]
        public Task Add(
            [SlashCommandParameter(Description = TeamDescription, AutocompleteProviderType = typeof(TeamAutocomplete))] string team,
            [SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "When they joined in UTC, like 2026-11-20 20:00, if they played already (default: now)")] string? joined = null)
            => _handler.Add(Context.ToDiscordContext(), team, player, joined);

        [SubSlashCommand("remove", "Take a player off a team. While the draft is on, this closes the draft board for good")]
        public Task Remove(
            [SlashCommandParameter(Description = TeamDescription, AutocompleteProviderType = typeof(TeamAutocomplete))] string team,
            [SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "Why they leave")] RosterRemoveReason reason,
            [SlashCommandParameter(Description = "When they left in UTC, like 2026-11-20 20:00, if earlier (default: now)")] string? left = null)
            => _handler.Remove(Context.ToDiscordContext(), team, player, reason, left);

        [SubSlashCommand("captain", "Make another of a team's players its captain")]
        public Task Captain(
            [SlashCommandParameter(Description = TeamDescription, AutocompleteProviderType = typeof(TeamAutocomplete))] string team,
            [SlashCommandParameter(Description = "The new captain", AutocompleteProviderType = typeof(PlayerAutocomplete))] string player)
            => _handler.Captain(Context.ToDiscordContext(), team, player);
    }

    [SubSlashCommand("schedule", "Schedule recommendations")]
    public class Schedule : ApplicationCommandModule<ApplicationCommandContext>
    {
        private readonly AdminCommandsHandler _handler;

        public Schedule(AdminCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("show", "The latest recommendation")]
        public Task Show([SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.ScheduleShow(Context.ToDiscordContext(), season);

        [SubSlashCommand("run", "Work out a new recommendation")]
        public Task Run([SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.ScheduleRun(Context.ToDiscordContext(), season);

        [SubSlashCommand("apply", "Schedule the matches as recommended")]
        public Task Apply([SlashCommandParameter(Description = "The recommendation's number")] int recommendation)
            => _handler.ScheduleApply(Context.ToDiscordContext(), recommendation);
    }

    [SubSlashCommand("halo", "Halo data (sysadmins)")]
    public class Halo : ApplicationCommandModule<ApplicationCommandContext>
    {
        private readonly AdminCommandsHandler _handler;

        public Halo(AdminCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("pull", "Pull a Halo game's stats")]
        public Task Pull([SlashCommandParameter(Name = "match_id", Description = "The game's Halo match ID")] string gameID)
            => _handler.HaloPull(Context.ToDiscordContext(), gameID);
    }

    [SubSlashCommand("jobs", "Background jobs (sysadmins)")]
    public class Jobs : ApplicationCommandModule<ApplicationCommandContext>
    {
        private const string JobDescription = "The job, as group/name";
        private readonly AdminCommandsHandler _handler;

        public Jobs(AdminCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("list", "The jobs and their state")]
        public Task List() => _handler.Jobs(Context.ToDiscordContext());

        [SubSlashCommand("run", "Run a job now")]
        public Task Run([SlashCommandParameter(Description = JobDescription)] string job)
            => _handler.Job(Context.ToDiscordContext(), job, pause: null);

        [SubSlashCommand("pause", "Pause or resume a job")]
        public Task Pause(
            [SlashCommandParameter(Description = JobDescription)] string job,
            [SlashCommandParameter(Description = "Pause it (false resumes it; default: asked in a form)")] bool? paused = null)
            => _handler.PauseJob(Context.ToDiscordContext(), job, paused);
    }

    [SubSlashCommand("claims", "Gamertag claims (sysadmins)")]
    public class Claims : ApplicationCommandModule<ApplicationCommandContext>
    {
        private const string ClaimDescription = "The claim's number";
        private readonly AdminCommandsHandler _handler;

        public Claims(AdminCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("list", "Pending claims")]
        public Task List() => _handler.Claims(Context.ToDiscordContext());

        [SubSlashCommand("approve", "Approve a claim")]
        public Task Approve([SlashCommandParameter(Description = ClaimDescription)] int claim)
            => _handler.DecideClaim(Context.ToDiscordContext(), claim, approve: true, reason: null);

        [SubSlashCommand("reject", "Reject a claim")]
        public Task Reject(
            [SlashCommandParameter(Description = ClaimDescription)] int claim,
            [SlashCommandParameter(Description = "Why, for the claimant (default: asked in a form)")] string? reason = null)
            => _handler.DecideClaim(Context.ToDiscordContext(), claim, approve: false, reason);
    }

    [SubSlashCommand("lateleague", "Late League matches and queue")]
    public class LateLeague : ApplicationCommandModule<ApplicationCommandContext>
    {
        private const string ActiveMatch = "The active match (search by player)";
        private readonly LateLeagueStaffCommandsHandler _handler;

        public LateLeague(LateLeagueStaffCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("end", "End an active match with a winner (counts as a game played, with no box score)")]
        public Task End(
            [SlashCommandParameter(Description = ActiveMatch, AutocompleteProviderType = typeof(StaffLateLeagueMatchAutocomplete))] string match,
            [SlashCommandParameter(Description = "The side that won")] Domain.LateLeague.MatchedSide winner)
            => _handler.EndMatch(Context.ToDiscordContext(), match, winner);

        [SubSlashCommand("cancel", "Call an active match off (nobody wins)")]
        public Task Cancel(
            [SlashCommandParameter(Description = ActiveMatch, AutocompleteProviderType = typeof(StaffLateLeagueMatchAutocomplete))] string match,
            [SlashCommandParameter(Description = "Put its players back at the front of the queue (default: no)")] bool requeue = false)
            => _handler.CancelMatch(Context.ToDiscordContext(), match, requeue);

        [SubSlashCommand("swap", "Swap two players of an active match between its sides")]
        public Task Swap(
            [SlashCommandParameter(Description = ActiveMatch, AutocompleteProviderType = typeof(StaffLateLeagueMatchAutocomplete))] string match,
            [SlashCommandParameter(Description = "A player of the match", AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "A player on the other side", AutocompleteProviderType = typeof(PlayerAutocomplete))] string other)
            => _handler.SwapPlayers(Context.ToDiscordContext(), match, player, other);

        [SubSlashCommand("queue-add", "Add a player to the queue (as joining: a gamertag, no match, not banned)")]
        public Task QueueAdd([SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(PlayerAutocomplete))] string player)
            => _handler.QueueAdd(Context.ToDiscordContext(), player);

        [SubSlashCommand("queue-remove", "Take a player off the queue")]
        public Task QueueRemove([SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(PlayerAutocomplete))] string player)
            => _handler.QueueRemove(Context.ToDiscordContext(), player);

        [SubSlashCommand("queue-clear", "Take everyone off the queue")]
        public Task QueueClear() => _handler.QueueClear(Context.ToDiscordContext());
    }

    [SubSlashCommand("strike", "Late League strikes and queue bans")]
    public class Strike : ApplicationCommandModule<ApplicationCommandContext>
    {
        private const string PlayerDescription = "The player";
        private readonly LateLeagueStaffCommandsHandler _handler;

        public Strike(LateLeagueStaffCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("give", "Give a player a strike, with a ban from the queue or without")]
        public Task Give(
            [SlashCommandParameter(Description = PlayerDescription, AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "Why (they see it when they try to queue)")] string reason,
            [SlashCommandParameter(Description = "Ban from the queue for this many hours (default: none)", MinValue = 0, MaxValue = Domain.LateLeague.PlayerStrike.MaxBanHours)] int hours = 0,
            [SlashCommandParameter(Description = "Ban from the queue for this many days (default: none)", MinValue = 0, MaxValue = Domain.LateLeague.PlayerStrike.MaxBanDays)] int days = 0,
            [SlashCommandParameter(Name = "until_lifted", Description = "Ban from the queue until staff lift it (default: no)")] bool untilLifted = false)
            => _handler.GiveStrike(Context.ToDiscordContext(), player, reason, hours, days, untilLifted);

        [SubSlashCommand("lift", "Lift the bans in force on a player")]
        public Task Lift([SlashCommandParameter(Description = PlayerDescription, AutocompleteProviderType = typeof(PlayerAutocomplete))] string player)
            => _handler.LiftBan(Context.ToDiscordContext(), player);

        [SubSlashCommand("list", "A player's strikes")]
        public Task List([SlashCommandParameter(Description = PlayerDescription, AutocompleteProviderType = typeof(PlayerAutocomplete))] string player)
            => _handler.ListStrikes(Context.ToDiscordContext(), player);
    }

    [SubSlashCommand("rating", "Late League MMR")]
    public class Rating : ApplicationCommandModule<ApplicationCommandContext>
    {
        private readonly LateLeagueStaffCommandsHandler _handler;

        public Rating(LateLeagueStaffCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("adjust", "Move a player's MMR up or down (wins, losses and streaks stay)")]
        public Task Adjust(
            [SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "MMR to add (negative takes away)", MinValue = -Domain.Players.User.MaxMmrAdjustment, MaxValue = Domain.Players.User.MaxMmrAdjustment)] int change,
            [SlashCommandParameter(Description = "Why (kept in their history)")] string reason)
            => _handler.AdjustRating(Context.ToDiscordContext(), player, change, reason);
    }

    [SubSlashCommand("awards", "The awards of a season")]
    public class Awards : ApplicationCommandModule<ApplicationCommandContext>
    {
        private const string AwardDescription = "The award's name";
        private readonly AwardCommandsHandler _handler;

        public Awards(AwardCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("list", "The season's awards, drafts too, and what its leaders could be given")]
        public Task List([SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.List(Context.ToDiscordContext(), season);

        [SubSlashCommand("give", "Give an award as a draft only staff see")]
        public Task Give(
            [SlashCommandParameter(Description = AwardDescription)] string name,
            [SlashCommandParameter(Description = "The winners: players' gamertags or teams' names, separated by commas")] string winners,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null,
            [SlashCommandParameter(Description = "What it is worth, if anything (a record's value, a place)")] string? value = null)
            => _handler.Give(Context.ToDiscordContext(), season, name, winners, value);

        [SubSlashCommand("remove", "Take an award staff gave away")]
        public Task Remove(
            [SlashCommandParameter(Description = AwardDescription)] string name,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Remove(Context.ToDiscordContext(), season, name);

        [SubSlashCommand("publish", "Show drafts on the season's page and the winners' profiles")]
        public Task Publish(
            [SlashCommandParameter(Description = "The award (default: every draft)")] string? name = null,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Publish(Context.ToDiscordContext(), season, name);

        [SubSlashCommand("withdraw", "Take published awards back to drafts")]
        public Task Withdraw(
            [SlashCommandParameter(Description = "The award (default: all of staff's)")] string? name = null,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Withdraw(Context.ToDiscordContext(), season, name);

        [SubSlashCommand("vote-add", "Put an award to the players' vote, before voting opens")]
        public Task VoteAdd(
            [SlashCommandParameter(Description = AwardDescription)] string name,
            [SlashCommandParameter(Description = "Who can win it: Player or Team")] string winner,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.BallotAdd(Context.ToDiscordContext(), season, name, winner);

        [SubSlashCommand("vote-remove", "Take an award off the ballot, before voting opens")]
        public Task VoteRemove(
            [SlashCommandParameter(Description = AwardDescription)] string name,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.BallotRemove(Context.ToDiscordContext(), season, name);

        [SubSlashCommand("open", "Open the players' voting on the awards put to the vote")]
        public Task Open(
            [SlashCommandParameter(Description = "Hours until voting closes", MinValue = 1, MaxValue = 24 * 60)] int hours,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Open(Context.ToDiscordContext(), season, hours);

        [SubSlashCommand("closing", "Change when open voting closes")]
        public Task Closing(
            [SlashCommandParameter(Description = "Hours from now until voting closes", MinValue = 1, MaxValue = 24 * 60)] int hours,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Closing(Context.ToDiscordContext(), season, hours);

        [SubSlashCommand("reopen", "Open closed voting again: the votes are kept and counted again")]
        public Task Reopen(
            [SlashCommandParameter(Description = "Hours from now until voting closes", MinValue = 24, MaxValue = 24 * 60)] int hours,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null,
            [SlashCommandParameter(Description = "True to confirm, when winners of the vote are announced already")] bool confirm = false)
            => _handler.Reopen(Context.ToDiscordContext(), season, hours, confirm);

        [SubSlashCommand("close", "Close open voting now and count it: the winners become drafts")]
        public Task Close(
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null,
            [SlashCommandParameter(Description = "True to confirm: the votes are counted now (the vote can be reopened later)")] bool confirm = false)
            => _handler.Close(Context.ToDiscordContext(), season, confirm);
    }

    [SubSlashCommand("lowpriority", "Late League low priority")]
    public class LowPriority : ApplicationCommandModule<ApplicationCommandContext>
    {
        private readonly LowPriorityCommandsHandler _handler;

        public LowPriority(LowPriorityCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("set", "Put a player on low priority for some games (going on it forfeits a game), or take them off it")]
        public Task Set(
            [SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "Games to play on it (0 takes them off)", MinValue = 0, MaxValue = Domain.Players.User.MaxLowPriorityGames)] int games)
            => _handler.Set(Context.ToDiscordContext(), player, games);

        [SubSlashCommand("list", "Who is on low priority")]
        public Task List() => _handler.List(Context.ToDiscordContext());
    }
}
