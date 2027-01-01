using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.Queries;

namespace GrifballWebApp.Application.Teams;

public class TeamService
{
    private readonly IApplicationDbContext _context;
    private readonly IDatabaseLocks _locks;
    private readonly TimeProvider _time;

    public TeamService(IApplicationDbContext context, IDatabaseLocks locks, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _locks = locks;
        _context = context;
    }

    public Task<List<TeamResponseDto>> GetTeams(int seasonID, CancellationToken ct = default)
    {
        return _context.Teams
            .AsNoTracking()
            .AsSplitQuery()
            .Where(team => team.SeasonID == seasonID)
            .OrderBy(team => team.Captain.DraftCaptainOrder)
            .Select(ModelRules.Inline((Team team) => new TeamResponseDto()
            {
                TeamID = team.TeamID,
                TeamName = team.TeamName,
                Captain = new CaptainDto()
                {
                    PersonID = team.Captain.User.Id,
                    Name = UserNames.Pick(team.Captain.User.XboxUser!.Gamertag, team.Captain.User.DiscordUser!.DiscordUsername, team.Captain.User.DisplayName, team.Captain.User.UserName),
                    Order = team.Captain.DraftCaptainOrder,
                    Region = team.Captain.User.Region != null ? team.Captain.User.Region.RegionName : null,
                },
                Players = team.Apply(Team.PicksOf)
                    // Those with no round of their own last, so the rounds shown are the picks' places
                    .OrderBy(tp => tp.DraftRound == null || tp.JoinedBy == RosterJoin.Traded || tp.JoinedBy == RosterJoin.AddedByStaff)
                    .ThenBy(tp => tp.DraftRound)
                    .Select(tp => new PlayerDto()
                    {
                        Name = UserNames.Pick(tp.User.XboxUser!.Gamertag, tp.User.DiscordUser!.DiscordUsername, tp.User.DisplayName, tp.User.UserName),
                        PersonID = tp.UserID,
                        Pick = tp.DraftPick, // TODO: Investigate removing this prop
                        Round = tp.DraftRound,
                        WinningBid = tp.WinningBid,
                        Region = tp.User.Region != null ? tp.User.Region.RegionName : null,
                    })
                    .ToList(),
            }))
            .ToListAsync(ct);
    }

    public Task<List<PlayerDto>> GetPlayerPool(int seasonID, CancellationToken ct = default)
    {
        return _context.SeasonSignups
            .AsNoTracking()
            .AsSplitQuery()
            // Filter only approved signups this season
            .Where(signup => signup.SeasonID == seasonID)
            // A bid draft leaves out who signed up after it was over
            .Where(SeasonSignup.InTheDraft)
            // Only care about the person
            .Select(signup => signup.User)
            // Filter out any people that are already on a team for this season
            .Where(person => !_context.Teams.Rosters().Where(tp => tp.Team.SeasonID == seasonID).Any(tp => tp.UserID == person.Id))
            .Select(person => new PlayerDto()
            {
                PersonID = person.Id,
                Name = UserNames.Pick(person.XboxUser!.Gamertag, person.DiscordUser!.DiscordUsername, person.DisplayName, person.UserName),
                Region = person.Region != null ? person.Region.RegionName : null,
            })
            .ToListAsync(ct);
    }

    /// <summary>The season's bid draft as its board shows it; null for a season drafted in turns.</summary>
    public Task<BidDraftDto?> GetBidDraft(int seasonID, CancellationToken ct = default) => new BidDraftService(_context, _locks, _time).BoardAsync(seasonID, ct);

    /// <returns>The new team's name when adding a captain (the signup's team name, or "&lt;name&gt;'s Team"); null for a resort.</returns>
    public async Task<string?> AddCaptain(CaptainPlacementDto dto, bool resortOnly, CancellationToken ct = default)
    {
        using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await LockSeasonDraft(dto.SeasonID, ct);
        await ThrowIfCaptainsLocked(dto.SeasonID, ct);
        await ThrowIfDraftOver(dto.SeasonID, ct);
        // Grab the season's captained teams, in the captains' order
        var captainedTeams = await CaptainedTeams(dto.SeasonID, ct);

        // also need check that we are not adding after teams are locked in
        var team = captainedTeams.FirstOrDefault(t => t.IsCaptainedBy(dto.PersonID));

        if (resortOnly is false)
        {
            // If we are only doing a resort then the captain should not already exist
            if (team is not null)
                throw new TeamServiceException("Player is already a captain");

            var signup = await _context.SeasonSignups
                .Where(SeasonSignup.Of(dto.SeasonID, dto.PersonID))
                .FirstOrDefaultAsync(ct);

            if (signup is null)
                throw new TeamServiceException("Player is not signed up");

            // Also need to make sure they are not on another team
            var isAlreadyOnTeam = await _context.Teams.Rosters().AnyAsync(x => x.Team.SeasonID == dto.SeasonID && x.UserID == dto.PersonID, ct);
            if (isAlreadyOnTeam)
                throw new TeamServiceException("Player is already on a team");

            await MakeCaptainOfBidDraft(dto.SeasonID, dto.PersonID, ct);

            // The name the signup asked for, else "<name>'s Team"; either way unique in the season (a unique index)
            var teamName = signup.TeamNameAtDraft(await PersonName(dto.PersonID, ct));
            var teamNameTaken = await _context.Teams.AnyAsync(x => x.TeamName == teamName && x.SeasonID == dto.SeasonID, ct);
            if (teamNameTaken)
                teamName = $"{Truncate(teamName, TeamNameMaxLength - 5)} {Guid.NewGuid().ToString()[..4]}"; // Add a random suffix to make it unique

            team = Team.Drafted(dto.SeasonID, Truncate(teamName, TeamNameMaxLength), dto.PersonID, dto.OrderNumber, _time.GetUtcNow().UtcDateTime);
            _context.Teams.Add(team);
            // The captain is one of the roster, which is saved with the team first (each points at the other)
            await _context.SaveChangesAsync(ct);
            team.SetCaptain(dto.PersonID);
            await _context.SaveChangesAsync(ct);

            // TODO: make sure order number is valid
            captainedTeams.Insert(dto.OrderNumber - 1, team);
        }
        else // If we are doing a resort
        {
            if (team is null)
                throw new TeamServiceException("Player is not a captain");

            captainedTeams.Remove(team);
            // TODO: make sure order number is valid
            captainedTeams.Insert(dto.OrderNumber - 1, team);
        }

        foreach (var (index, item) in captainedTeams.Select((item, index) => (index, item)))
        {
            item.OrderCaptain(index + 1);
        }

        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        // The pages watching the draft hear of it once committed (TeamFormed, TeamCaptainChanged: LiveUpdatesHandler)
        return resortOnly ? null : team.TeamName;
    }

    /// <summary>A player of a bid draft who becomes a captain: what they are worth goes, and an open bid on them (the draft is paused), as no one buys a captain.</summary>
    private async Task MakeCaptainOfBidDraft(int seasonID, int userID, CancellationToken ct)
    {
        if (await _context.BidDraftBoardAsync(seasonID, ct) is { } bids)
            bids.Draft.MakeCaptain(userID);
    }

    public async Task RemoveCaptain(RemoveCaptainDto dto, CancellationToken ct = default)
    {
        using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await LockSeasonDraft(dto.SeasonID, ct);
        await ThrowIfCaptainsLocked(dto.SeasonID, ct);
        await ThrowIfDraftOver(dto.SeasonID, ct);
        // Grab the season's captained teams, in the captains' order
        var captainedTeams = await CaptainedTeams(dto.SeasonID, ct);

        var team = captainedTeams.FirstOrDefault(t => t.IsCaptainedBy(dto.PersonID));

        if (team is null)
            throw new TeamServiceException("Player is not a captain");

        // Voting that is open, or an award that names the team, keeps it; votes already counted go with it
        if (await TeamRemoval.WhyNotAsync(_context, dto.SeasonID, [team.TeamID], "this team", ct) is { } why)
            throw new TeamServiceException(why);
        await TeamRemoval.DropVotesAsync(_context, dto.SeasonID, [team.TeamID], ct);

        captainedTeams.Remove(team);

        // A bid draft paused with a bid of the team's open: the bid goes with the team
        var bids = await _context.BidDraftBoardAsync(dto.SeasonID, ct);
        bids?.Draft.RemoveBidsOf(team.TeamID);
        var bought = team.TeamPlayers.Any(p => p.WinningBid is not null);

        // The captain leaves the roster (no captain then), and the team goes with them
        await _context.Teams.WithRoster().Where(t => t.TeamID == team.TeamID).LoadAsync(ct);
        await Trades.TradeEnds.RemoveAsync(_context, t => t.TeamID == team.TeamID || t.OtherTeamID == team.TeamID, ct);
        team.RemovePlayer(dto.PersonID);
        await _context.SaveChangesAsync(ct);
        team.Disband();
        _context.Teams.Remove(team);
        // The players it bought are up again
        if (bids is not null)
            (bids with { Teams = [.. bids.Teams.Where(t => t.TeamID != team.TeamID)] }).AfterAPickLeft(wasBidding: true, bought);

        foreach (var (index, item) in captainedTeams.Select((item, index) => (index, item)))
        {
            item.OrderCaptain(index + 1);
        }

        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task RemovePlayerFromTeam(RemovePlayerFromTeamRequestDto dto, CancellationToken ct = default)
    {
        using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await LockSeasonDraft(dto.SeasonID, ct);
        await ThrowIfDraftOver(dto.SeasonID, ct);
        var team = await CaptainsTeam(seasonID: dto.SeasonID, captainID: dto.CaptainID, ct);
        var bids = await _context.BidDraftBoardAsync(dto.SeasonID, ct);
        var wasBidding = bids?.IsBidding is true;
        var bought = team?.PlayerOf(dto.PersonID)?.WinningBid is not null;

        // The pick goes, and the picks after it move up a round
        var result = team?.Undraft(dto.PersonID);
        if (result is TeamRosterResult.FormerCaptain)
            throw new TeamServiceException(FormerCaptain);
        if (result is TeamRosterResult.JoinedAfterTheDraft)
            throw new TeamServiceException(NotAPick);
        if (result is not TeamRosterResult.Done)
            throw new TeamServiceException("Player is not on this team");
        bids?.AfterAPickLeft(wasBidding, bought);

        // The draft channel hears of it in the same transaction (the event's DraftDiscordPosts, before it commits)
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Drafts the player onto the captain's team. <paramref name="onDeckOnly"/>: the pick is from an on-deck menu, which is
    /// refused (a commissioner's too) once that captain is no longer on deck.
    /// </summary>
    public async Task AddPlayerToTeam(AddPlayerToTeamRequestDto dto, int requestorId, bool onDeckOnly = false, CancellationToken ct = default)
    {
        using var transaction = await _context.Database.BeginTransactionAsync(ct);
        // One pick at a time per season: without it two picks of one player (or two picks in one turn) both pass the
        // checks below before either is saved.
        await LockSeasonDraft(dto.SeasonID, ct);
        await ThrowIfDraftOver(dto.SeasonID, ct);

        var isPlayerAlreadyOnTeam = await _context.Teams.Rosters().AnyAsync(x => x.Team.SeasonID == dto.SeasonID && x.UserID == dto.PersonID, ct);
        if (isPlayerAlreadyOnTeam)
            throw new TeamServiceException("This player is already on a team");
        var hasPlayerSignedUp = await _context.SeasonSignups.AnyAsync(SeasonSignup.Of(dto.SeasonID, dto.PersonID), ct);
        if (!hasPlayerSignedUp)
            throw new TeamServiceException("This player has not signed up");
        if (!await _context.SeasonSignups.Where(SeasonSignup.Of(dto.SeasonID, dto.PersonID)).AnyAsync(SeasonSignup.InTheDraft, ct))
            throw new TeamServiceException(BidDraftService.SignedUpLate);

        var team = await CaptainsTeam(seasonID: dto.SeasonID, captainID: dto.CaptainID, ct) ?? throw new TeamServiceException("Team not found");

        // A menu is for the captain on deck when it was posted: one from an earlier pick would put the player on that team.
        // Checked here, under the season's draft lock, so two picks from one menu can't both pass it.
        if (onDeckOnly && await OnDeck(dto.SeasonID, ct) is { } current && !current.IsCaptainedBy(dto.CaptainID))
            throw new TeamServiceException($"that menu is from an earlier pick: it is {await CaptainName(current, ct)}'s turn now, so pick from the latest on-deck message.");

        // The board's Pick button: a board not reloaded yet would give a team two picks in a row
        if (dto.OnDeckOnly is true)
            await RefuseUnlessOnDeck(dto, ct);

        // Need check that player is captain and is their turn
        var isStaff = await _context.IsStaffAsync(requestorId, ct);

        var bids = await _context.BidDraftBoardAsync(dto.SeasonID, ct);
        if (bids?.Draft.OpenBidOn(dto.PersonID) is not null)
            throw new TeamServiceException("There is an open bid on this player");

        // Make sure it is valid for this person to be making this request
        if (isStaff is false)
            await RefuseUnlessTheirPick(team, dto.SeasonID, requestorId, bids, ct);
        RefuseWithoutAPlace(team, bids);

        // Always added at the end, or round 1 (a player on a team of the season was refused above)
        team.Draft(dto.PersonID, _time.GetUtcNow().UtcDateTime);
        bids?.EndIfNoOneCanBid();

        // The draft channel hears of it in the same transaction (the event's DraftDiscordPosts, before it commits)
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Refuses a pick made for a captain's turn once it isn't theirs any more, whoever makes it.</summary>
    private async Task RefuseUnlessOnDeck(AddPlayerToTeamRequestDto dto, CancellationToken ct)
    {
        var onDeck = await OnDeck(dto.SeasonID, ct) ?? throw new TeamServiceException("No one is on deck now");
        if (!onDeck.IsCaptainedBy(dto.CaptainID))
            throw new TeamServiceException($"It is {await CaptainName(onDeck, ct)}'s turn to pick now");
    }

    /// <summary>Refuses a pick that isn't <paramref name="requestorId"/>'s to make: not their team, the draft not on, or not their turn.</summary>
    private async Task RefuseUnlessTheirPick(Team team, int seasonID, int requestorId, BidDraftBoard? bids, CancellationToken ct)
    {
        if (bids?.Stage is BidDraftStage.Bidding)
            throw new TeamServiceException("The players are up for bids: bid on this player instead");

        var isCaptain = team.IsCaptainedBy(requestorId);

        if (isCaptain is false)
        {
            throw new TeamServiceException("You cannot make picks on behalf of another captain unless you are a commissioner or sysadmin");
        }

        // Captains pick once the draft order is set; a commissioner or sysadmin may place a player any time.
        if (await AreCaptainsLocked(seasonID, ct) is false)
            throw new TeamServiceException("The draft has not started: the captains are not locked yet");

        Team onDeck = await OnDeck(seasonID, ct) ?? throw new TeamServiceException("Failed to find on deck team");

        if (!onDeck.IsCaptainedBy(requestorId))
            throw new TeamServiceException($"It is not your turn to pick: it is {await CaptainName(onDeck, ct)}'s.");
    }

    /// <summary>In a bid draft, refuses one more player for a team whose players and open bids fill its places.</summary>
    private static void RefuseWithoutAPlace(Team team, BidDraftBoard? bids)
    {
        if (bids?.Draft.HasPlace(team, bids.Teams) is false)
            throw new TeamServiceException("That team has no place left: its players and open bids fill them all");
    }

    /// <summary>The name the app shows for <paramref name="team"/>'s captain (gamertag, Discord name or display name).</summary>
    public async Task<string> CaptainName(Team team, CancellationToken ct = default)
        => await _context.Users.Where(u => u.Id == team.Captain.UserID).Select(User.Named).Select(n => n.Name).FirstOrDefaultAsync(ct) ?? "another captain";

    /// <summary>The id of the team <paramref name="captainID"/> captains in the season; 0 when none.</summary>
    public Task<int> CaptainsTeamID(int seasonID, int captainID, CancellationToken ct = default)
    {
        return _context.Teams
            .Where(t => t.SeasonID == seasonID)
            .Where(Team.CaptainedBy(captainID))
            .Select(t => t.TeamID)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<Team?> OnDeck(int seasonId, CancellationToken ct)
    {
        // No one picks while a bid draft's players are up for bids; the captains pick who is left over after it
        if (await _context.BidDraftBoardAsync(seasonId, ct) is { } bids)
            return bids.OnDeck;
        return await _context.Teams.Include(t => t.Captain).PickOrder(seasonId).FirstOrDefaultAsync(ct);
    }

    public async Task MovePlayerToTeam(MovePlayerToTeamRequestDto dto, CancellationToken ct = default)
    {
        using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await LockSeasonDraft(dto.SeasonID, ct);
        await ThrowIfDraftOver(dto.SeasonID, ct);
        var team = await CaptainsTeam(seasonID: dto.SeasonID, captainID: dto.NewCaptainID, ct);

        TeamRosterResult result;
        BidDraftBoard? bids = null;
        var wasBidding = false;
        var bought = false;
        // If we are moving between teams
        if (dto.NewCaptainID != dto.PreviousCaptainID)
        {
            var oldTeam = await CaptainsTeam(seasonID: dto.SeasonID, captainID: dto.PreviousCaptainID, ct);
            if (oldTeam is null || !oldTeam.Picks.Any(tp => tp.UserID == dto.PersonID))
                throw new TeamServiceException("Player was not on that team");
            if (team is null)
                throw new TeamServiceException("New team does not exist");
            bids = await _context.BidDraftBoardAsync(dto.SeasonID, ct);
            wasBidding = bids?.IsBidding is true;
            RefuseWithoutAPlace(team, bids);
            var price = oldTeam.PlayerOf(dto.PersonID)?.WinningBid;
            bought = price is not null;
            if (price is int cost && bids?.Draft.CanAfford(team, cost) is false)
                throw new TeamServiceException($"That team can't afford this player, bought for {cost}");

            // The old team's picks after it move up a round, and it goes in at the round given
            result = oldTeam.TradePick(dto.PersonID, team, dto.RoundNumber);
        }
        else // otherwise Inter-team move
        {
            result = team?.MovePick(dto.PersonID, dto.RoundNumber) ?? TeamRosterResult.NotOnTeam;
        }

        if (result is TeamRosterResult.FormerCaptain)
            throw new TeamServiceException(FormerCaptain);
        if (result is TeamRosterResult.JoinedAfterTheDraft)
            throw new TeamServiceException(NotAPick);
        if (result is TeamRosterResult.RoundOutOfRange)
            throw new TeamServiceException("Round number is out of range");
        if (result is not TeamRosterResult.Done)
            throw new TeamServiceException("Player is not on that team");
        bids?.AfterAPickLeft(wasBidding, bought);

        // The draft channel hears of it in the same transaction (the event's DraftDiscordPosts, before it commits)
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Locks the season's row until the transaction ends, so that changes to one season's draft run one at a time and
    /// each one's checks see the one before it. Reading the row this way writes nothing (no history). SQLite needs no
    /// lock: its transactions start IMMEDIATE (Microsoft.Data.Sqlite's default), holding the whole file's write lock
    /// from the start, so one season's changes, and every other write, already run one at a time. What the context read
    /// before is read again.
    /// </summary>
    private Task LockSeasonDraft(int seasonID, CancellationToken ct) => _context.LockSeasonDraftAsync(_locks, seasonID, ct);

    /// <summary>Captains can't be added, moved or removed once they are locked (the draft order is set): unlock them first.</summary>
    private async Task ThrowIfCaptainsLocked(int seasonID, CancellationToken ct)
    {
        if (await AreCaptainsLocked(seasonID, ct))
            throw new TeamServiceException("Captains are locked for this season. Unlock them to change the captains");
    }

    private const string NotAPick = "That player joined the team after the draft: change that on the team's page (Change roster)";

    /// <summary>
    /// The draft board is only for the draft: its changes keep nothing of who was on a team, so once the draft is over (<see cref="RosterRules"/>)
    /// rosters are changed on the team's page (<see cref="RosterService"/>), which does: a game stays with the team it was played for.
    /// </summary>
    private async Task ThrowIfDraftOver(int seasonID, CancellationToken ct)
    {
        var ending = await DraftEnding(seasonID, ct);
        if (ending is not DraftEnd.Running)
            throw new TeamServiceException(Over(ending));
    }

    /// <summary>What a change of the draft is told once it is over, by how it ended.</summary>
    internal static string Over(DraftEnd ending) => ending switch { DraftEnd.Reopenable => DraftOver, DraftEnd.Archive => DraftOverArchive, _ => DraftOverForGood };

    /// <summary>What the draft board says once the draft is over, when unlocking the captains would reopen it.</summary>
    public const string DraftOver = "The draft is over, so the draft board no longer changes teams. A commissioner adds a player, takes one off or changes the captain on the team's page (Change roster). To fix a pick, unlock the captains first: that works until a game is reported or a roster is changed there";

    /// <summary>What the draft board says once the draft is over for good (a game is reported, a roster was changed, or the season is from the archive): unlocking the captains doesn't reopen it.</summary>
    public const string DraftOverForGood = "The draft is over for good, so the draft board no longer changes teams. A commissioner adds a player, takes one off or changes the captain on the team's page (Change roster)";

    /// <summary>Whether the season's draft is over now: the draft board is closed and staff change rosters instead (<see cref="RosterRules.DraftIsOverAsync"/>).</summary>
    public Task<bool> IsDraftOver(int seasonID, CancellationToken ct = default)
        => RosterRules.DraftIsOverAsync(_context, seasonID, _time.GetUtcNow().UtcDateTime, ct);

    /// <summary>How the season's draft stands (<see cref="RosterRules"/>): running, or over, and whether unlocking the captains would reopen it.</summary>
    public Task<DraftEnd> DraftEnding(int seasonID, CancellationToken ct = default)
        => RosterRules.DraftEndAsync(_context, seasonID, _time.GetUtcNow().UtcDateTime, ct);

    /// <summary>What the draft board says of a season from the archive: staff can't change its rosters on the team's page either.</summary>
    public const string DraftOverArchive = "This season is from the archive: its rosters are those of its sheets, so the draft board changes no team";

    /// <summary>What the draft board says of the captain before a change of captain: no pick, so not the board's to move or take back.</summary>
    public const string FormerCaptain = "That player was the team's captain before a change of captain: change the roster on the team's page (Change roster)";

    /// <summary>A person's name as the draft shows it (<see cref="GetTeams"/>, <see cref="UserNames.Pick"/>).</summary>
    private async Task<string> PersonName(int userID, CancellationToken ct)
    {
        return await _context.Users
            .Where(u => u.Id == userID)
            .Select(u => UserNames.Pick(u.XboxUser!.Gamertag, u.DiscordUser!.DiscordUsername, u.DisplayName, u.UserName))
            .FirstOrDefaultAsync(ct) ?? "";
    }

    // Signups can't have a longer team name (SignupsController), so this only cuts a generated "Name's Team", one with
    // the uniqueness suffix, or a name signed up before that check.
    private const int TeamNameMaxLength = global::GrifballWebApp.Domain.League.Team.TeamNameMaxLength;

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    /// <summary>The team <paramref name="captainID"/> captains in the season, with its roster; null when none.</summary>
    private Task<Team?> CaptainsTeam(int seasonID, int captainID, CancellationToken ct = default)
    {
        return _context.Teams
            .WithRoster()
            .Where(t => t.SeasonID == seasonID)
            .Where(Team.CaptainedBy(captainID))
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>The season's teams with a captain (their captain's row loaded), in the captains' order.</summary>
    private Task<List<Team>> CaptainedTeams(int seasonID, CancellationToken ct)
    {
        return _context.Teams
            .Include(t => t.Captain)
            .Where(t => t.SeasonID == seasonID && t.Captain != null)
            .OrderBy(t => t.Captain.DraftCaptainOrder)
            .ToListAsync(ct);
    }

    /// <summary>Locks or unlocks the captains. What a bid draft's staff are told before locking (<see cref="BidDraft.CheckBeforeLocking"/>), as lines; none otherwise.</summary>
    public async Task<IReadOnlyList<string>> LockCaptains(int seasonID, bool @lock, CancellationToken ct = default)
    {
        // A bid draft's players won by now are sold before it is paused
        await new BidDraftService(_context, _locks, _time).SellDueAsync(seasonID, ct);
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await LockSeasonDraft(seasonID, ct);
        var season = await _context.Seasons
            .Where(s => s.SeasonID == seasonID)
            .FirstOrDefaultAsync(ct);

        if (season == null)
            throw new TeamServiceException("Season does not exist");

        // What staff are told before locking a bid draft, in numbers; locking is allowed all the same
        IReadOnlyList<string> warnings = [];
        if (@lock && !season.CaptainsLocked && season.DraftType is DraftType.Bid && await _context.ReadBidDraftBoardAsync(seasonID, ct) is { } before)
            warnings = before.CheckBeforeLocking(await _context.NamesOfAsync(before.Pool(), ct));

        // Locked again while locked: a bid draft's open bids keep their time
        var changes = season.CaptainsLocked != @lock;
        season.LockCaptains(@lock);
        // The draft channel hears of it in the same transaction (the event's DraftDiscordPosts, before it commits)
        await _context.SaveChangesAsync(ct);

        // Unlocked, a bid draft is paused: its open bids' time stops, and starts over once locked again
        if (changes && season.DraftType is DraftType.Bid && await _context.BidDraftBoardAsync(seasonID, ct) is { } bids)
        {
            if (@lock)
                bids.Draft.Resume(_time.GetUtcNow().UtcDateTime);
            else
                bids.Draft.Pause();
            bids.EndIfNoOneCanBid();
            await _context.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return warnings;
    }

    public async Task<bool> AreCaptainsLocked(int seasonID, CancellationToken ct = default)
    {
        if (!await _context.Seasons.Where(s => s.SeasonID == seasonID).AnyAsync(ct))
            throw new TeamServiceException("Season does not exist");

        return await _context.Seasons
            .Where(s => s.SeasonID == seasonID)
            .Select(s => s.CaptainsLocked)
            .FirstOrDefaultAsync(ct);
    }
}


public class TeamServiceException : Exception
{
    public TeamServiceException(string message) : base(message)
    {
    }
    public TeamServiceException(string message, Exception innerException) : base(message, innerException)
    {
    }
}