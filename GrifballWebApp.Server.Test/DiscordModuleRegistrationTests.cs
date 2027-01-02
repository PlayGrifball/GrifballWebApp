using NetCord.Services.ApplicationCommands;
using NetCord.Services.ComponentInteractions;

namespace GrifballWebApp.Server.Test;

/// <summary>
/// What Discord sees of the server's NetCord modules: every custom ID with its parameters and every slash command with its options,
/// read the way Program.cs registers them (AddModules on the server assembly). Pins them so moving logic out of the modules
/// (issue #42) can't rename or drop an interaction.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class DiscordModuleRegistrationTests
{
    // The server's Program by its full name: a top-level-statement app that references ASP.NET Core (GrifballWebApp.Convert,
    // through Infrastructure) gets a public Program in the global namespace, which a bare `Program` here would find first.
    private static readonly System.Reflection.Assembly ServerAssembly = typeof(GrifballWebApp.Server.Program).Assembly;

    private static readonly string[] Buttons =
    [
        "chatconfirm(String actionId, String answer) preconditions: 0",
        "chatform(String formId) preconditions: 0",
        "claimapprove(Int32 claim) preconditions: 0",
        "claimreject(Int32 claim) preconditions: 0",
        "draftbid(Int32 seasonId, Int32 playerId) preconditions: 0",
        "join_queue() preconditions: 0",
        "leave_queue() preconditions: 0",
        "page(String view, String key, Int32 page) preconditions: 0",
        "rescheduleapprove(Int32 request) preconditions: 0",
        "reschedulereject(Int32 request) preconditions: 0",
        "set_gamertag() preconditions: 0",
        "signup(Int32 seasonId) preconditions: 0",
        "signupdetails(Int32 seasonId) preconditions: 0",
        "tradeaccept(Int32 trade) preconditions: 0",
        "tradeapprove(Int32 trade) preconditions: 0",
        "tradedecline(Int32 trade) preconditions: 0",
        "tradereject(Int32 trade) preconditions: 0",
        "tradewithdraw(Int32 trade) preconditions: 0",
        "voteforwinner(Int32 matchId, String winner) preconditions: 0",
    ];

    private static readonly string[] StringMenus =
    [
        "draftbid(Int32 seasonId, Int32 _) preconditions: 0",
        "draftpick(Int32 seasonId, Int32 captainId, Int32 _) preconditions: 0",
        "playerview(Int32 userId) preconditions: 0",
        "seasonstat(Int32 seasonId) preconditions: 0",
        "seasonview(String view) preconditions: 0",
        "votetokick(Int32 matchId) preconditions: 0",
    ];

    private static readonly string[] UserCommandNames = ["Profile", "Pull games", "Set gamertag"];

    private static readonly string[] Modals =
    [
        "bracket_create(Int32 seasonId, Int32 participants, Int32 bestOf) preconditions: 0",
        "chatform_answers(String formId) preconditions: 0",
        "claim_reject(Int32 claim) preconditions: 0",
        "draftbid(Int32 seasonId, Int32 playerId) preconditions: 0",
        "job_pause(String job) preconditions: 0",
        "match_pull(Int32 matchId) preconditions: 0",
        "match_report(Int32 matchId) preconditions: 0",
        "match_time(Int32 matchId) preconditions: 0",
        "reschedule_decide(Int32 request) preconditions: 0",
        "reschedule_request(Int32 matchId) preconditions: 0",
        "set_gamertag_for(UInt64 targetDiscordUserId, String targetUsername) preconditions: 0",
        "set_region() preconditions: 0",
        "signup(Int32 seasonId) preconditions: 0",
        "staff_signup_add(Int32 seasonId, Int32 userId) preconditions: 0",
        "staff_signup_edit(Int32 seasonId, Int32 userId) preconditions: 0",
        "trade_reject(Int32 trade) preconditions: 0",
    ];

    private static List<string> ComponentInteractions<TContext>() where TContext : IComponentInteractionContext
    {
        var service = new ComponentInteractionService<TContext>();
        service.AddModules(ServerAssembly);
        return service.GetComponentInteractions()
            .Select(x => $"{x.Key}({string.Join(", ", x.Value.Parameters.Select(p => $"{p.Type.Name} {p.Name}{(p.IsOptional ? $" = {p.DefaultValue ?? "null"}" : "")}"))})"
                + $" preconditions: {x.Value.Preconditions.Count}")
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    [Test]
    public void Buttons_Should_KeepTheirCustomIdsAndParameters()
    {
        Assert.That(ComponentInteractions<ButtonInteractionContext>(), Is.EqualTo(Buttons));
    }

    [Test]
    public void StringMenus_Should_KeepTheirCustomIdsAndParameters()
    {
        Assert.That(ComponentInteractions<StringMenuInteractionContext>(), Is.EqualTo(StringMenus));
    }

    [Test]
    public void Modals_Should_KeepTheirCustomIdsAndParameters()
    {
        Assert.That(ComponentInteractions<ModalInteractionContext>(), Is.EqualTo(Modals));
    }

    [Test]
    public void UserCommands_Should_KeepTheirNames()
    {
        var service = new ApplicationCommandService<UserCommandContext>();
        service.AddModules(ServerAssembly);

        Assert.That(service.GetCommands().Select(c => c.Name).Order(StringComparer.Ordinal), Is.EqualTo(UserCommandNames));
    }

    private static string Describe(string name, string description, IEnumerable<SlashCommandParameter<ApplicationCommandContext>> parameters, string extra)
        => $"{name} \"{description}\" {extra}"
            + string.Concat(parameters.Select(p =>
                $" [{p.Name}: {p.Type.Name}{(p.IsOptional ? $" = {p.DefaultValue ?? "null"}" : "")} \"{p.Description}\""
                + $" autocomplete: {p.AutocompleteProviderType?.Name ?? "none"}, preconditions: {p.Preconditions.Count}]"));

    /// <summary>A group's subcommands, nested groups' too, each as one line with the group's permissions (Discord sets them per top-level command).</summary>
    private static IEnumerable<string> SubCommands(string prefix, string permissions, IReadOnlyDictionary<string, ISubSlashCommandInfo<ApplicationCommandContext>> subCommands)
        => subCommands.Values.SelectMany(IEnumerable<string> (sub) => sub switch
        {
            SubSlashCommandInfo<ApplicationCommandContext> command => [Describe($"{prefix} {command.Name}", command.Description, command.Parameters,
                $"{permissions}, preconditions: {command.Preconditions.Count}")],
            SubSlashCommandGroupInfo<ApplicationCommandContext> group => SubCommands($"{prefix} {group.Name}", permissions, group.SubCommands),
            _ => [$"{prefix} {sub.Name}"],
        });

    [Test]
    public void SlashCommands_Should_KeepTheirNamesAndOptions()
    {
        var service = new ApplicationCommandService<ApplicationCommandContext, AutocompleteInteractionContext>();
        service.AddModules(ServerAssembly);

        var commands = service.GetCommands()
            .SelectMany(IEnumerable<string> (c) => c switch
            {
                SlashCommandInfo<ApplicationCommandContext> slash => [Describe($"/{slash.Name}", slash.Description, slash.Parameters,
                    $"permissions: {slash.DefaultGuildPermissions?.ToString() ?? "default"}, preconditions: {slash.Preconditions.Count}")],
                SlashCommandGroupInfo<ApplicationCommandContext> group => SubCommands($"/{group.Name}",
                    $"permissions: {group.DefaultGuildPermissions?.ToString() ?? "default"}", group.SubCommands),
                _ => [$"{c.Type} {c.Name}"],
            })
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.That(commands, Is.EqualTo(new[]
        {
            "/admin awards close \"Close voting; winners become drafts\" permissions: default, preconditions: 0"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]"
                + " [confirm: Boolean = False \"Confirm counting the votes now\" autocomplete: none, preconditions: 0]",
            "/admin awards closing \"Change when open voting closes\" permissions: default, preconditions: 0"
                + " [hours: Int32 \"Hours from now\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin awards give \"Give an award as a draft only staff see\" permissions: default, preconditions: 0"
                + " [name: String \"The award's name\" autocomplete: none, preconditions: 0]"
                + " [winners: String \"Gamertags or team names, comma-separated\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]"
                + " [value: String = null \"A record's value or a place\" autocomplete: none, preconditions: 0]",
            "/admin awards list \"Awards, drafts and suggestions\" permissions: default, preconditions: 0"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin awards open \"Open the players' voting\" permissions: default, preconditions: 0"
                + " [hours: Int32 \"Hours until voting closes\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin awards publish \"Make draft awards public\" permissions: default, preconditions: 0"
                + " [name: String = null \"Default: every draft\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin awards remove \"Take an award staff gave away\" permissions: default, preconditions: 0"
                + " [name: String \"The award's name\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin awards reopen \"Reopen voting; votes are kept\" permissions: default, preconditions: 0"
                + " [hours: Int32 \"Hours from now\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]"
                + " [confirm: Boolean = False \"Confirm, if winners are announced\" autocomplete: none, preconditions: 0]",
            "/admin awards vote-add \"Add to the ballot, before voting opens\" permissions: default, preconditions: 0"
                + " [name: String \"The award's name\" autocomplete: none, preconditions: 0]"
                + " [winner: String \"Who can win it: Player or Team\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin awards vote-remove \"Take off the ballot, before voting opens\" permissions: default, preconditions: 0"
                + " [name: String \"The award's name\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin awards withdraw \"Take published awards back to drafts\" permissions: default, preconditions: 0"
                + " [name: String = null \"Default: all of staff's\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin bracket create \"Make the bracket (not once played)\" permissions: default, preconditions: 0"
                + " [season: String \"Its unplayed matches are replaced\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]"
                + " [participants: Int32 \"Teams in the bracket\" autocomplete: none, preconditions: 0]"
                + " [best_of: Int32 \"Games per match\" autocomplete: none, preconditions: 0]"
                + " [double_elimination: Nullable`1 = null \"Default: asked in a form\" autocomplete: none, preconditions: 0]",
            "/admin bracket seed \"Seed the bracket by the standings\" permissions: default, preconditions: 0"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin claims approve \"Approve a claim\" permissions: default, preconditions: 0"
                + " [claim: Int32 \"The claim's number\" autocomplete: none, preconditions: 0]",
            "/admin claims list \"Pending claims\" permissions: default, preconditions: 0",
            "/admin claims reject \"Reject a claim\" permissions: default, preconditions: 0"
                + " [claim: Int32 \"The claim's number\" autocomplete: none, preconditions: 0]"
                + " [reason: String = null \"Why, for the claimant (default: asked in a form)\" autocomplete: none, preconditions: 0]",
            "/admin dashboard \"A season's state, needs and staff to-dos\" permissions: default, preconditions: 0"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin draft end-bidding \"End bidding: captains pick the rest\" permissions: default, preconditions: 0"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin draft fill-values \"Value players with none at half their last bid draft price\" permissions: default, preconditions: 0"
                + " [save: Boolean = False \"Save, not just show\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin draft lock \"Lock the captains\" permissions: default, preconditions: 0"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin draft money \"Set a team's money in a bid draft\" permissions: default, preconditions: 0"
                + " [captain: String \"The team's captain\" autocomplete: DraftCaptainAutocomplete, preconditions: 0]"
                + " [money: Nullable`1 = null \"Default: the season's amount\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin draft remove-bid \"Take the highest bid on a player away\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: DraftPlayerAutocomplete, preconditions: 0]"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin draft reopen-bidding \"Open the bidding again\" permissions: default, preconditions: 0"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin draft settings \"Turns or bids, and a bid draft's rules\" permissions: default, preconditions: 0"
                + " [type: Nullable`1 = null \"In turns (snake) or by bids\" autocomplete: none, preconditions: 0]"
                + " [money: Nullable`1 = null \"Money for each team\" autocomplete: none, preconditions: 0]"
                + " [team_size: Nullable`1 = null \"Team size, captain included\" autocomplete: none, preconditions: 0]"
                + " [lowest_bid: Nullable`1 = null \"The lowest bid on a player\" autocomplete: none, preconditions: 0]"
                + " [lowest_raise: Nullable`1 = null \"Smallest raise on a bid\" autocomplete: none, preconditions: 0]"
                + " [bid_minutes: Nullable`1 = null \"Minutes a top bid stands to win\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin draft unlock \"Unlock the captains\" permissions: default, preconditions: 0"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin draft value \"Set what a player is worth in a bid draft\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: DraftPlayerAutocomplete, preconditions: 0]"
                + " [value: Nullable`1 = null \"The lowest bid on them\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin halo pull \"Pull a Halo game's stats\" permissions: default, preconditions: 0"
                + " [match_id: String \"The game's Halo match ID\" autocomplete: none, preconditions: 0]",
            "/admin jobs list \"The jobs and their state\" permissions: default, preconditions: 0",
            "/admin jobs pause \"Pause or resume a job\" permissions: default, preconditions: 0"
                + " [job: String \"The job, as group/name\" autocomplete: none, preconditions: 0]"
                + " [paused: Nullable`1 = null \"Pause it (false resumes it; default: asked in a form)\" autocomplete: none, preconditions: 0]",
            "/admin jobs run \"Run a job now\" permissions: default, preconditions: 0"
                + " [job: String \"The job, as group/name\" autocomplete: none, preconditions: 0]",
            "/admin lateleague cancel \"Call an active match off (nobody wins)\" permissions: default, preconditions: 0"
                + " [match: String \"The active match (search by player)\" autocomplete: StaffLateLeagueMatchAutocomplete, preconditions: 0]"
                + " [requeue: Boolean = False \"Requeue its players at the front\" autocomplete: none, preconditions: 0]",
            "/admin lateleague end \"End a match with a winner (no box score)\" permissions: default, preconditions: 0"
                + " [match: String \"The active match (search by player)\" autocomplete: StaffLateLeagueMatchAutocomplete, preconditions: 0]"
                + " [winner: MatchedSide \"The side that won\" autocomplete: none, preconditions: 0]",
            "/admin lateleague queue-add \"Add a player to the queue\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]",
            "/admin lateleague queue-clear \"Take everyone off the queue\" permissions: default, preconditions: 0",
            "/admin lateleague queue-remove \"Take a player off the queue\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]",
            "/admin lateleague swap \"Swap two players of an active match between its sides\" permissions: default, preconditions: 0"
                + " [match: String \"The active match (search by player)\" autocomplete: StaffLateLeagueMatchAutocomplete, preconditions: 0]"
                + " [player: String \"A player of the match\" autocomplete: PlayerAutocomplete, preconditions: 0]"
                + " [other: String \"A player on the other side\" autocomplete: PlayerAutocomplete, preconditions: 0]",
            "/admin lowpriority list \"Who is on low priority\" permissions: default, preconditions: 0",
            "/admin lowpriority set \"Set low priority games (going on forfeits a game)\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]"
                + " [games: Int32 \"Games to play (0 takes them off)\" autocomplete: none, preconditions: 0]",
            "/admin match forfeit \"Forfeit the match\" permissions: default, preconditions: 0"
                + " [match: String \"The match (search by team)\" autocomplete: StaffSeasonMatchAutocomplete, preconditions: 0]"
                + " [side: ForfeitSide \"Who forfeits\" autocomplete: none, preconditions: 0]",
            "/admin match report \"Report a Halo game as one of the match's\" permissions: default, preconditions: 0"
                + " [match: String \"The match (search by team)\" autocomplete: StaffSeasonMatchAutocomplete, preconditions: 0]"
                + " [match_id: String = null \"Halo match ID (default: a form)\" autocomplete: none, preconditions: 0]"
                + " [replaces: Int32 = 0 \"Series game it replaces\" autocomplete: none, preconditions: 0]",
            "/admin match time \"Schedule the match\" permissions: default, preconditions: 0"
                + " [match: String \"The match (search by team)\" autocomplete: StaffSeasonMatchAutocomplete, preconditions: 0]"
                + " [time: String = null \"UTC, like 2026-11-20 20:00 (or a form)\" autocomplete: none, preconditions: 0]",
            "/admin match undo \"Undo the match's result\" permissions: default, preconditions: 0"
                + " [match: String \"The match (search by team)\" autocomplete: StaffSeasonMatchAutocomplete, preconditions: 0]",
            "/admin medals \"Refresh the Halo medals\" permissions: default, preconditions: 0",
            "/admin overdue \"Matches overdue to be played\" permissions: default, preconditions: 0",
            "/admin rating adjust \"Change a player's MMR, not their record\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]"
                + " [change: Int32 \"MMR to add (negative takes away)\" autocomplete: none, preconditions: 0]"
                + " [reason: String \"Why (kept in their history)\" autocomplete: none, preconditions: 0]",
            "/admin roster add \"Add a player, not a sub (closes a running draft board for good)\" permissions: default, preconditions: 0"
                + " [team: String \"The team\" autocomplete: TeamAutocomplete, preconditions: 0]"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]"
                + " [joined: String = null \"Join time, UTC like 2026-11-20 20:00\" autocomplete: none, preconditions: 0]",
            "/admin roster captain \"Change a team's captain\" permissions: default, preconditions: 0"
                + " [team: String \"The team\" autocomplete: TeamAutocomplete, preconditions: 0]"
                + " [player: String \"The new captain\" autocomplete: PlayerAutocomplete, preconditions: 0]",
            "/admin roster remove \"Remove a player (closes a running draft board for good)\" permissions: default, preconditions: 0"
                + " [team: String \"The team\" autocomplete: TeamAutocomplete, preconditions: 0]"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]"
                + " [reason: RosterRemoveReason \"Why they leave\" autocomplete: none, preconditions: 0]"
                + " [left: String = null \"Leave time, UTC like 2026-11-20 20:00\" autocomplete: none, preconditions: 0]",
            "/admin rules publish \"Show the rules to everyone\" permissions: default, preconditions: 0"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin rules unpublish \"Make the rules a staff-only draft\" permissions: default, preconditions: 0"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin schedule apply \"Schedule the matches as recommended\" permissions: default, preconditions: 0"
                + " [recommendation: Int32 \"The recommendation's number\" autocomplete: none, preconditions: 0]",
            "/admin schedule run \"Work out a new recommendation\" permissions: default, preconditions: 0"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin schedule show \"The latest recommendation\" permissions: default, preconditions: 0"
                + " [season: String = null \"Default: the current one\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin season generate \"Make matches (not once any is played)\" permissions: default, preconditions: 0"
                + " [season: String \"Its unplayed matches are replaced\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]"
                + " [home_matches: Int32 \"Home matches per team\" autocomplete: none, preconditions: 0]"
                + " [best_of: Int32 \"Games per match\" autocomplete: none, preconditions: 0]",
            "/admin signup add \"Sign a player up (opens a form)\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin signup allow \"Let a withdrawn player sign up again\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin signup edit \"Correct a signup (opens a form)\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/admin signup withdraw \"Withdraw a signup (not once on a team)\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]"
                + " [season: String = null \"Default: the next to start\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]"
                + " [signup_again: Boolean = False \"Let them sign up again\" autocomplete: none, preconditions: 0]"
                + " [reason: String = null \"Why, shown to the player\" autocomplete: none, preconditions: 0]",
            "/admin strike give \"Give a strike, with or without a ban\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]"
                + " [reason: String \"Why (the player sees it)\" autocomplete: none, preconditions: 0]"
                + " [hours: Int32 = 0 \"Hours banned from the queue\" autocomplete: none, preconditions: 0]"
                + " [days: Int32 = 0 \"Days banned from the queue\" autocomplete: none, preconditions: 0]"
                + " [until_lifted: Boolean = False \"Ban until staff lift it\" autocomplete: none, preconditions: 0]",
            "/admin strike lift \"Lift the bans in force on a player\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]",
            "/admin strike list \"A player's strikes\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]",
            "/availability show \"A season's match times\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the next to start)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/draft bid \"Bid on a player\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: DraftPlayerAutocomplete, preconditions: 0]"
                + " [amount: Int32 \"Your bid\" autocomplete: none, preconditions: 0]"
                + " [captain: String = null \"Staff only: the captain the bid is for (default: you)\" autocomplete: DraftCaptainAutocomplete, preconditions: 0]"
                + " [season: String = null \"The season (default: the next to start)\" autocomplete: StaffSeasonAutocomplete, preconditions: 0]",
            "/draft board \"The captains' money and the open bids\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the next to start)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/events \"Upcoming signups, drafts and seasons\" permissions: default, preconditions: 0",
            "/help \"The bot's commands\" permissions: default, preconditions: 0"
                + " [command: String = null \"A command, like season or admin, for its parts\" autocomplete: none, preconditions: 0]",
            "/lateleague event \"A Late League event's top players\" permissions: default, preconditions: 0"
                + " [event: String = null \"The event (default: the current one, else the latest)\" autocomplete: LateLeagueEventAutocomplete, preconditions: 0]",
            "/lateleague season \"A Late League season's top players\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season's name or ID (default: the latest)\" autocomplete: none, preconditions: 0]",
            "/lateleague seasons \"The Late League seasons\" permissions: default, preconditions: 0",
            "/leaderboard rank \"A player's all-time ranks\" permissions: default, preconditions: 0"
                + " [player: String \"The player\" autocomplete: PlayerAutocomplete, preconditions: 0]"
                + " [format: LeaderboardFormat = All \"The formats counted, titles and stats (default: all)\" autocomplete: none, preconditions: 0]",
            "/leaderboard top \"The top players on a board\" permissions: default, preconditions: 0"
                + " [board: LeaderboardBoard = Rings \"The board\" autocomplete: none, preconditions: 0]"
                + " [format: LeaderboardFormat = All \"The formats counted, titles and stats (default: all)\" autocomplete: none, preconditions: 0]",
            "/match game \"A Halo game's teams and players\" permissions: default, preconditions: 0"
                + " [match_id: String \"The game's Halo match ID\" autocomplete: none, preconditions: 0]",
            "/match info \"A season match's time, result and games\" permissions: default, preconditions: 0"
                + " [match: String \"The match (search by team)\" autocomplete: SeasonMatchAutocomplete, preconditions: 0]",
            "/match pull \"Pull a season match's players' recent games from Halo (players and staff)\" permissions: default, preconditions: 0"
                + " [match: String \"The match (search by team)\" autocomplete: SeasonMatchAutocomplete, preconditions: 0]"
                + " [back_to_season_start: Nullable`1 = null \"Back to the season's start, for an old match (default: asked in a form)\" autocomplete: none, preconditions: 0]",
            "/matches \"Get recent matches\" permissions: default, preconditions: 0"
                + " [gamertag: String = null \"Gamertag to search matches for\" autocomplete: GamertagAutocomplete, preconditions: 0]",
            "/me claim \"Claim a gamertag you played under before\" permissions: default, preconditions: 0"
                + " [gamertag: String \"The past gamertag\" autocomplete: none, preconditions: 0]",
            "/me claims \"Your gamertag claims\" permissions: default, preconditions: 0",
            "/me logins \"Link or unlink your sign-ins\" permissions: default, preconditions: 0",
            "/me region \"Set your region\" permissions: default, preconditions: 0"
                + " [region: String = null \"Your region, or none to clear it (default: pick from a list)\" autocomplete: RegionAutocomplete, preconditions: 0]",
            "/player commendations \"A player's medals\" permissions: default, preconditions: 0"
                + " [player: String = null \"The player (default: you)\" autocomplete: PlayerAutocomplete, preconditions: 0]",
            "/player history \"A player's seasons and teams\" permissions: default, preconditions: 0"
                + " [player: String = null \"The player (default: you)\" autocomplete: PlayerAutocomplete, preconditions: 0]",
            "/player profile \"A player's region, record and championships\" permissions: default, preconditions: 0"
                + " [player: String = null \"The player (default: you)\" autocomplete: PlayerAutocomplete, preconditions: 0]",
            "/player pull \"Pull an Xbox account's recent games from Halo (players and staff)\" permissions: default, preconditions: 0"
                + " [gamertag: String = null \"The gamertag (default: yours)\" autocomplete: GamertagAutocomplete, preconditions: 0]",
            "/player stats \"A player's career stats by game\" permissions: default, preconditions: 0"
                + " [player: String = null \"The player (default: you)\" autocomplete: PlayerAutocomplete, preconditions: 0]",
            "/player vods \"A player's VODs\" permissions: default, preconditions: 0"
                + " [player: String = null \"The player (default: you)\" autocomplete: PlayerAutocomplete, preconditions: 0]",
            "/queue join \"Join the queue\" permissions: default, preconditions: 0",
            "/queue leave \"Leave the queue\" permissions: default, preconditions: 0",
            "/queue status \"How many are in the queue, and whether you are\" permissions: default, preconditions: 0",
            "/reschedule decide \"Approve or reject a request (staff)\" permissions: default, preconditions: 0"
                + " [request: Int32 \"The request's number, from /reschedule pending\" autocomplete: none, preconditions: 0]"
                + " [approve: Nullable`1 = null \"Approve it (false rejects it; default: asked in a form)\" autocomplete: none, preconditions: 0]"
                + " [notes: String = null \"Notes for the players\" autocomplete: none, preconditions: 0]",
            "/reschedule pending \"Requests waiting for a decision (staff)\" permissions: default, preconditions: 0",
            "/reschedule request \"Ask to move one of your matches\" permissions: default, preconditions: 0"
                + " [match: String \"Your match (search by team)\" autocomplete: RescheduleMatchAutocomplete, preconditions: 0]"
                + " [reason: String = null \"Why it needs to move (default: asked in a form)\" autocomplete: none, preconditions: 0]"
                + " [new_time: String = null \"Pick a suggested time, or type one in UTC like 2026-11-20 20:00\" autocomplete: RescheduleTimeAutocomplete, preconditions: 0]",
            "/reschedule suggest \"The best times for a match, from its season's timeslots\" permissions: default, preconditions: 0"
                + " [match: String \"The match (search by team)\" autocomplete: SeasonMatchAutocomplete, preconditions: 0]",
            "/search \"Search players, teams and seasons\" permissions: default, preconditions: 0"
                + " [query: String \"A gamertag, team or season name\" autocomplete: none, preconditions: 0]",
            "/season bracket \"A season's playoff bracket\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the current one)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/season draft \"A link to a season's live draft board\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the current one)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/season grades \"A season's player grades\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the current one)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/season info \"A season's league, dates, teams and champions\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the current one)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/season list \"The latest seasons\" permissions: default, preconditions: 0",
            "/season rules \"A season's rules\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the current one)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/season schedule \"A season's upcoming matches\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the current one)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/season signups \"Who signed up for a season\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the current one)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/season standings \"A season's team standings\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the current one)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/season stats \"A season's top players\" permissions: default, preconditions: 0"
                + " [stat: SeasonStat = Goals \"Rank players by\" autocomplete: none, preconditions: 0]"
                + " [season: String = null \"The season (default: the current one)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/signup \"Sign up for a season, or change your signup\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the next to start)\" autocomplete: SeasonAutocomplete, preconditions: 0]"
                + " [team_name: String = null \"The team name you'd use as captain (default: as it is)\" autocomplete: none, preconditions: 0]"
                + " [will_captain: Nullable`1 = null \"You'd captain a team (default: as it is)\" autocomplete: none, preconditions: 0]"
                + " [draft_help: Nullable`1 = null \"You'd like help drafting (default: as it is)\" autocomplete: none, preconditions: 0]",
            "/team history \"A team's seasons across the league's history\" permissions: default, preconditions: 0"
                + " [team: String \"The team\" autocomplete: TeamAutocomplete, preconditions: 0]",
            "/team info \"A team's season, record, captain and titles\" permissions: default, preconditions: 0"
                + " [team: String \"The team\" autocomplete: TeamAutocomplete, preconditions: 0]",
            "/team matches \"A team's matches, unplayed first\" permissions: default, preconditions: 0"
                + " [team: String \"The team\" autocomplete: TeamAutocomplete, preconditions: 0]",
            "/team roster \"A team's players\" permissions: default, preconditions: 0"
                + " [team: String \"The team\" autocomplete: TeamAutocomplete, preconditions: 0]",
            "/team vods \"A team's VODs\" permissions: default, preconditions: 0"
                + " [team: String \"The team\" autocomplete: TeamAutocomplete, preconditions: 0]",
            "/trade answer \"Accept or decline a trade offered to your team (captains)\" permissions: default, preconditions: 0"
                + " [trade: Int32 \"The trade's number, from /trade mine\" autocomplete: none, preconditions: 0]"
                + " [accept: Boolean \"Accept it (false declines it)\" autocomplete: none, preconditions: 0]",
            "/trade decide \"Approve or reject a trade (staff)\" permissions: default, preconditions: 0"
                + " [trade: Int32 \"The trade's number, from /trade pending\" autocomplete: none, preconditions: 0]"
                + " [approve: Boolean \"Approve it (false rejects it)\" autocomplete: none, preconditions: 0]"
                + " [notes: String = null \"Notes for the captains\" autocomplete: none, preconditions: 0]",
            "/trade list \"A season's trades\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the current one)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/trade mine \"Your team's open trades, to accept, decline or withdraw (captains)\" permissions: default, preconditions: 0",
            "/trade offer \"Offer one of your players for another team's (captains)\" permissions: default, preconditions: 0"
                + " [player: String \"Your player\" autocomplete: OwnTradePlayerAutocomplete, preconditions: 0]"
                + " [for: String \"The player you want\" autocomplete: OtherTradePlayerAutocomplete, preconditions: 0]",
            "/trade pending \"Trades waiting for a decision (staff)\" permissions: default, preconditions: 0",
            "/trade withdraw \"Take back a trade your team offered, until it is decided (captains)\" permissions: default, preconditions: 0"
                + " [trade: Int32 \"The trade's number, from /trade mine\" autocomplete: none, preconditions: 0]",
            "/verify \"Prove your gamertag is yours (a link to the site)\" permissions: default, preconditions: 0",
            "/voice join \"The bot joins your voice channel and answers when called by name\" permissions: default, preconditions: 0",
            "/voice leave \"The bot leaves its voice channel\" permissions: default, preconditions: 0",
            "/voice optin \"Let the bot hear you in voice channels\" permissions: default, preconditions: 0",
            "/voice optout \"Stop the bot hearing you in voice channels\" permissions: default, preconditions: 0",
            "/vote cast \"Vote on an award, or change your vote (one vote an award, until voting closes)\" permissions: default, preconditions: 0"
                + " [award: String \"The award, as /vote show lists it\" autocomplete: none, preconditions: 0]"
                + " [candidate: String \"The player (a gamertag) or the team you choose\" autocomplete: AwardCandidateAutocomplete, preconditions: 0]"
                + " [season: String = null \"The season (default: the current one)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
            "/vote show \"The awards open to your vote, and who you chose\" permissions: default, preconditions: 0"
                + " [season: String = null \"The season (default: the current one)\" autocomplete: SeasonAutocomplete, preconditions: 0]",
        }));
    }
}
