using DiscordInterfaces;
using GrifballWebApp.Domain.League;
using NetCord.Services.ApplicationCommands;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// NetCord entry point for /admin: wraps the context and hands off to <see cref="AdminCommandsHandler"/>, which holds each
/// command to its endpoint's role. Keep logic out of here, it is only tested end to end (DiscordTransportTests).
/// </summary>
[SlashCommand("admin", "Staff actions (only you see the replies)")]
public class AdminCommands : ApplicationCommandModule<ApplicationCommandContext>
{
    private const string MatchDescription = "The match (search by team)";
    private const string SeasonDescription = "Default: the current one";
    /// <summary>Making matches or a bracket replaces the ones there: never a season by default.</summary>
    private const string RebuiltSeasonDescription = "Its unplayed matches are replaced";
    private const string UpcomingSeasonDescription = "Default: the next to start";
    private readonly AdminCommandsHandler _handler;

    public AdminCommands(AdminCommandsHandler handler)
    {
        _handler = handler;
    }

    [SubSlashCommand("dashboard", "A season's state, needs and staff to-dos")]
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
            [SlashCommandParameter(Name = "match_id", Description = "Halo match ID (default: a form)")] string? gameID = null,
            [SlashCommandParameter(Description = "Series game it replaces")] int replaces = 0)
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
            [SlashCommandParameter(Description = "UTC, like 2026-11-20 20:00 (or a form)")] string? time = null)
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

        [SubSlashCommand("generate", "Make matches (not once any is played)")]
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

        [SubSlashCommand("publish", "Show the rules to everyone")]
        public Task Publish([SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Publish(Context.ToDiscordContext(), season, publish: true);

        [SubSlashCommand("unpublish", "Make the rules a staff-only draft")]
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

        [SubSlashCommand("create", "Make the bracket (not once played)")]
        public Task Create(
            [SlashCommandParameter(Description = RebuiltSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string season,
            [SlashCommandParameter(Description = "Teams in the bracket")] int participants,
            [SlashCommandParameter(Name = "best_of", Description = "Games per match")] int bestOf,
            [SlashCommandParameter(Name = "double_elimination", Description = "Default: asked in a form")] bool? doubleElimination = null)
            => _handler.CreateBracket(Context.ToDiscordContext(), season, participants, doubleElimination, bestOf);

        [SubSlashCommand("seed", "Seed the bracket by the standings")]
        public Task Seed([SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.SeedBracket(Context.ToDiscordContext(), season);
    }

    [SubSlashCommand("draft", "Draft captains, rules and bids")]
    public class Draft : ApplicationCommandModule<ApplicationCommandContext>
    {
        private readonly AdminCommandsHandler _handler;

        private readonly BidDraftCommandsHandler _bids;

        public Draft(AdminCommandsHandler handler, BidDraftCommandsHandler bids)
        {
            _handler = handler;
            _bids = bids;
        }

        [SubSlashCommand("settings", "Turns or bids, and a bid draft's rules")]
        public Task Settings(
            [SlashCommandParameter(Description = "In turns (snake) or by bids")] DraftType? type = null,
            [SlashCommandParameter(Description = "Money for each team")] int? money = null,
            [SlashCommandParameter(Name = "team_size", Description = "Team size, captain included")] int? teamSize = null,
            [SlashCommandParameter(Name = "lowest_bid", Description = "The lowest bid on a player")] int? lowestBid = null,
            [SlashCommandParameter(Name = "lowest_raise", Description = "Smallest raise on a bid")] int? lowestRaise = null,
            [SlashCommandParameter(Name = "bid_minutes", Description = "Minutes a top bid stands to win")] double? bidMinutes = null,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _bids.Settings(Context.ToDiscordContext(), season, new DraftSettingsChange(type, money, teamSize, lowestBid, lowestRaise, bidMinutes));

        [SubSlashCommand("money", "Set a team's money in a bid draft")]
        public Task Money(
            [SlashCommandParameter(Description = "The team's captain", AutocompleteProviderType = typeof(DraftCaptainAutocomplete))] string captain,
            [SlashCommandParameter(Description = "Default: the season's amount")] int? money = null,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _bids.SetMoney(Context.ToDiscordContext(), season, captain, money);

        [SubSlashCommand("value", "Set what a player is worth in a bid draft")]
        public Task Value(
            [SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(DraftPlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "The lowest bid on them")] int? value = null,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _bids.SetValue(Context.ToDiscordContext(), season, player, value);

        [SubSlashCommand("fill-values", "Value players with none at half their last bid draft price")]
        public Task FillValues(
            [SlashCommandParameter(Description = "Save, not just show")] bool save = false,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _bids.FillValues(Context.ToDiscordContext(), season, save);

        [SubSlashCommand("remove-bid", "Take the highest bid on a player away")]
        public Task RemoveBid(
            [SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(DraftPlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _bids.RemoveBid(Context.ToDiscordContext(), season, player);

        [SubSlashCommand("end-bidding", "End bidding: captains pick the rest")]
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

    [SubSlashCommand("signup", "Players' signups, even after close")]
    public class Signup : ApplicationCommandModule<ApplicationCommandContext>
    {
        private const string PlayerDescription = "The player";
        private readonly AdminCommandsHandler _handler;

        public Signup(AdminCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("add", "Sign a player up (opens a form)")]
        public Task Add(
            [SlashCommandParameter(Description = PlayerDescription, AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.SignupAdd(Context.ToDiscordContext(), season, player);

        [SubSlashCommand("edit", "Correct a signup (opens a form)")]
        public Task Edit(
            [SlashCommandParameter(Description = PlayerDescription, AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.SignupEdit(Context.ToDiscordContext(), season, player);

        [SubSlashCommand("allow", "Let a withdrawn player sign up again")]
        public Task Allow(
            [SlashCommandParameter(Description = PlayerDescription, AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.SignupAllow(Context.ToDiscordContext(), season, player);

        [SubSlashCommand("withdraw", "Withdraw a signup (not once on a team)")]
        public Task Withdraw(
            [SlashCommandParameter(Description = PlayerDescription, AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = UpcomingSeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null,
            [SlashCommandParameter(Name = "signup_again", Description = "Let them sign up again")] bool signupAgain = false,
            [SlashCommandParameter(Description = "Why, shown to the player", MaxLength = Domain.League.SignupWithdrawal.MaxReasonLength)] string? reason = null)
            => _handler.SignupWithdraw(Context.ToDiscordContext(), season, player, signupAgain, reason);
    }

    [SubSlashCommand("roster", "Team rosters, after the draft")]
    public class Roster : ApplicationCommandModule<ApplicationCommandContext>
    {
        private const string TeamDescription = "The team";
        private readonly RosterCommandsHandler _handler;

        public Roster(RosterCommandsHandler handler)
        {
            _handler = handler;
        }

        [SubSlashCommand("add", "Add a player, not a sub (closes a running draft board for good)")]
        public Task Add(
            [SlashCommandParameter(Description = TeamDescription, AutocompleteProviderType = typeof(TeamAutocomplete))] string team,
            [SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "Join time, UTC like 2026-11-20 20:00")] string? joined = null)
            => _handler.Add(Context.ToDiscordContext(), team, player, joined);

        [SubSlashCommand("remove", "Remove a player (closes a running draft board for good)")]
        public Task Remove(
            [SlashCommandParameter(Description = TeamDescription, AutocompleteProviderType = typeof(TeamAutocomplete))] string team,
            [SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "Why they leave")] RosterRemoveReason reason,
            [SlashCommandParameter(Description = "Leave time, UTC like 2026-11-20 20:00")] string? left = null)
            => _handler.Remove(Context.ToDiscordContext(), team, player, reason, left);

        [SubSlashCommand("captain", "Change a team's captain")]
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

        [SubSlashCommand("end", "End a match with a winner (no box score)")]
        public Task End(
            [SlashCommandParameter(Description = ActiveMatch, AutocompleteProviderType = typeof(StaffLateLeagueMatchAutocomplete))] string match,
            [SlashCommandParameter(Description = "The side that won")] Domain.LateLeague.MatchedSide winner)
            => _handler.EndMatch(Context.ToDiscordContext(), match, winner);

        [SubSlashCommand("cancel", "Call an active match off (nobody wins)")]
        public Task Cancel(
            [SlashCommandParameter(Description = ActiveMatch, AutocompleteProviderType = typeof(StaffLateLeagueMatchAutocomplete))] string match,
            [SlashCommandParameter(Description = "Requeue its players at the front")] bool requeue = false)
            => _handler.CancelMatch(Context.ToDiscordContext(), match, requeue);

        [SubSlashCommand("swap", "Swap two players of an active match between its sides")]
        public Task Swap(
            [SlashCommandParameter(Description = ActiveMatch, AutocompleteProviderType = typeof(StaffLateLeagueMatchAutocomplete))] string match,
            [SlashCommandParameter(Description = "A player of the match", AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "A player on the other side", AutocompleteProviderType = typeof(PlayerAutocomplete))] string other)
            => _handler.SwapPlayers(Context.ToDiscordContext(), match, player, other);

        [SubSlashCommand("queue-add", "Add a player to the queue")]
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

        [SubSlashCommand("give", "Give a strike, with or without a ban")]
        public Task Give(
            [SlashCommandParameter(Description = PlayerDescription, AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "Why (the player sees it)")] string reason,
            [SlashCommandParameter(Description = "Hours banned from the queue", MinValue = 0, MaxValue = Domain.LateLeague.PlayerStrike.MaxBanHours)] int hours = 0,
            [SlashCommandParameter(Description = "Days banned from the queue", MinValue = 0, MaxValue = Domain.LateLeague.PlayerStrike.MaxBanDays)] int days = 0,
            [SlashCommandParameter(Name = "until_lifted", Description = "Ban until staff lift it")] bool untilLifted = false)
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

        [SubSlashCommand("adjust", "Change a player's MMR, not their record")]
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

        [SubSlashCommand("list", "Awards, drafts and suggestions")]
        public Task List([SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.List(Context.ToDiscordContext(), season);

        [SubSlashCommand("give", "Give an award as a draft only staff see")]
        public Task Give(
            [SlashCommandParameter(Description = AwardDescription)] string name,
            [SlashCommandParameter(Description = "Gamertags or team names, comma-separated")] string winners,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null,
            [SlashCommandParameter(Description = "A record's value or a place")] string? value = null)
            => _handler.Give(Context.ToDiscordContext(), season, name, winners, value);

        [SubSlashCommand("remove", "Take an award staff gave away")]
        public Task Remove(
            [SlashCommandParameter(Description = AwardDescription)] string name,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Remove(Context.ToDiscordContext(), season, name);

        [SubSlashCommand("publish", "Make draft awards public")]
        public Task Publish(
            [SlashCommandParameter(Description = "Default: every draft")] string? name = null,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Publish(Context.ToDiscordContext(), season, name);

        [SubSlashCommand("withdraw", "Take published awards back to drafts")]
        public Task Withdraw(
            [SlashCommandParameter(Description = "Default: all of staff's")] string? name = null,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Withdraw(Context.ToDiscordContext(), season, name);

        [SubSlashCommand("vote-add", "Add to the ballot, before voting opens")]
        public Task VoteAdd(
            [SlashCommandParameter(Description = AwardDescription)] string name,
            [SlashCommandParameter(Description = "Who can win it: Player or Team")] string winner,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.BallotAdd(Context.ToDiscordContext(), season, name, winner);

        [SubSlashCommand("vote-remove", "Take off the ballot, before voting opens")]
        public Task VoteRemove(
            [SlashCommandParameter(Description = AwardDescription)] string name,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.BallotRemove(Context.ToDiscordContext(), season, name);

        [SubSlashCommand("open", "Open the players' voting")]
        public Task Open(
            [SlashCommandParameter(Description = "Hours until voting closes", MinValue = 1, MaxValue = 24 * 60)] int hours,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Open(Context.ToDiscordContext(), season, hours);

        [SubSlashCommand("closing", "Change when open voting closes")]
        public Task Closing(
            [SlashCommandParameter(Description = "Hours from now", MinValue = 1, MaxValue = 24 * 60)] int hours,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
            => _handler.Closing(Context.ToDiscordContext(), season, hours);

        [SubSlashCommand("reopen", "Reopen voting; votes are kept")]
        public Task Reopen(
            [SlashCommandParameter(Description = "Hours from now", MinValue = 24, MaxValue = 24 * 60)] int hours,
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null,
            [SlashCommandParameter(Description = "Confirm, if winners are announced")] bool confirm = false)
            => _handler.Reopen(Context.ToDiscordContext(), season, hours, confirm);

        [SubSlashCommand("close", "Close voting; winners become drafts")]
        public Task Close(
            [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null,
            [SlashCommandParameter(Description = "Confirm counting the votes now")] bool confirm = false)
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

        [SubSlashCommand("set", "Set low priority games (going on forfeits a game)")]
        public Task Set(
            [SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(PlayerAutocomplete))] string player,
            [SlashCommandParameter(Description = "Games to play (0 takes them off)", MinValue = 0, MaxValue = Domain.Players.User.MaxLowPriorityGames)] int games)
            => _handler.Set(Context.ToDiscordContext(), player, games);

        [SubSlashCommand("list", "Who is on low priority")]
        public Task List() => _handler.List(Context.ToDiscordContext());
    }
}
