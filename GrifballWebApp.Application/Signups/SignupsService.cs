using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Queries;

namespace GrifballWebApp.Application.Signups;

public class SignupsService
{
    private readonly IApplicationDbContext _context;
    private readonly TimeProvider _time;
    private readonly IDatabaseLocks? _locks;
    private readonly IOutbox? _outbox;

    /// <param name="grifballContext">The database.</param>
    /// <param name="time">The clock (the system's when none).</param>
    /// <param name="locks">Staff's changes take the season's draft lock with it, as the draft's own changes do (none: nothing is locked, for a caller with no draft to race).</param>
    /// <param name="outbox">Where the private message to a player is queued when staff change their signup (none: nobody is told).</param>
    public SignupsService(IApplicationDbContext grifballContext, TimeProvider? time = null, IDatabaseLocks? locks = null, IOutbox? outbox = null)
    {
        _time = time ?? TimeProvider.System;
        _context = grifballContext;
        _locks = locks;
        _outbox = outbox;
    }
    public Task<List<SignupResponseDto>> GetSignups(int seasonID, CancellationToken ct = default)
    {
        return _context.SeasonSignups
            .Where(signup => signup.SeasonID == seasonID)
            .Select(x => new SignupResponseDto()
            {
                SeasonID = seasonID,
                UserID = x.UserID,
                PersonName = UserNames.Pick(x.User.XboxUser!.Gamertag, x.User.DiscordUser!.DiscordUsername, x.User.DisplayName, x.User.UserName),
                Timestamp = x.Timestamp,
                TeamName = x.TeamName,
                WillCaptain = x.WillCaptain,
                RequiresAssistanceDrafting = x.RequiresAssistanceDrafting,
                Region = x.User.Region != null ? x.User.Region.RegionName : null,
            }).AsNoTracking().AsSplitQuery().ToListAsync(ct);
    }
    /// <summary>The timeslot in the viewer's time zone: its time moved by the offset, and its day with it when that crosses midnight.</summary>
    private static void Shift(TimeslotDto item, TimeSpan offset)
    {
        item.Time = item.Time.Add(offset, out var wrappedDays);
        item.DayOfWeek = (DayOfWeek)MathMod((int)item.DayOfWeek + wrappedDays, 7);
    }

    private static int MathMod(int a, int b)
    {
        return (Math.Abs(a * b) + a) % b;
    }

    /// <summary>Whether the season takes signups now (<see cref="Season.SignupsOpenAt"/>).</summary>
    public Task<bool> SignupsAreOpen(int seasonID, CancellationToken ct = default)
        => _context.Seasons.Where(x => x.SeasonID == seasonID).AnyAsync(Season.SignupsOpenAt(_time.GetUtcNow().UtcDateTime), ct);

    public async Task<TimeslotDto[]> GetTimeslots(int seasonID, int offset, int userID, CancellationToken ct = default)
    {
        // The player's timeslots, read through their signup
        var chosen = (await _context.SeasonSignups
            .Where(SeasonSignup.Of(seasonID, userID))
            .SelectMany(x => x.SignupAvailability.Select(a => a.AvailabilityOptionID))
            .ToListAsync(ct)).ToHashSet();

        var timeslots = await _context.Seasons.Timeslots()
            .Where(x => x.SeasonID == seasonID)
            .Select(x => x.AvailabilityOption)
            .Select(x => new TimeslotDto()
            {
                OptionID = x.AvailabilityOptionID,
                DayOfWeek = x.DayOfWeek,
                Time = x.Time,
            }).ToArrayAsync(ct);

        var offsetTimespan = TimeSpan.FromMinutes(offset);

        foreach (var item in timeslots)
        {
            item.IsChecked = chosen.Contains(item.OptionID);
            Shift(item, offsetTimespan);
        }

        timeslots = timeslots.OrderBy(x => x.DayOfWeek).ToArray();
        return timeslots;
    }

    public async Task<SignupResponseDto?> GetSignup(int seasonID, int offset, int userID, CancellationToken ct = default)
    {
        var timeslots = await GetTimeslots(seasonID, offset, userID, ct);

        return await _context.SeasonSignups
            .Where(SeasonSignup.Of(seasonID, userID))
            .Select(x => new SignupResponseDto()
            {
                SeasonID = seasonID,
                UserID = x.UserID,
                PersonName = UserNames.Pick(x.User.XboxUser!.Gamertag, x.User.DiscordUser!.DiscordUsername, x.User.DisplayName, x.User.UserName),
                Timestamp = x.Timestamp,
                TeamName = x.TeamName,
                WillCaptain = x.WillCaptain,
                RequiresAssistanceDrafting = x.RequiresAssistanceDrafting,
                Region = x.User.Region != null ? x.User.Region.RegionName : null,
                Timeslots = timeslots,
            }).AsNoTracking().AsSplitQuery().FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Signs the player up for the season, or changes their signup (<see cref="SeasonSignup.SignUp"/>, <see cref="SeasonSignup.Change"/>)
    /// </summary>
    /// <exception cref="Exception">Thrown when the season doesn't exist, or a timeslot chosen isn't the season's</exception>
    /// <exception cref="SignupsClosedException">Throw when season signups have been closed</exception>
    /// <exception cref="SignupNeedsGamertagException">Thrown when the player has no gamertag set (the site and Discord alike)</exception>
    public async Task UpsertSignup(SignupRequestDto dto, CancellationToken ct = default)
    {
        try
        {
            await UpsertOnce(dto, ct);
        }
        catch (DbUpdateException)
        {
            // Beaten to it by a save of the same signup (staff's add, a second tap) or one that took it away (staff's withdrawal) after it was read: once more, from what is saved now
            _context.ChangeTracker.Clear();
            // A signup made from there being none (the button, /signup with some options) leaves one that is there now as it is
            if (dto.BuiltFromNoSignup && await HasSignup(dto.SeasonID, dto.UserID, ct))
                return;
            await UpsertOnce(dto, ct);
        }
    }

    private async Task UpsertOnce(SignupRequestDto dto, CancellationToken ct)
    {
        // Under the season's draft lock, as the picks are: the last pick and a new signup can't pass each other, so whether the draft was over is known
        await using var transaction = _locks is null ? null : await _context.Database.BeginTransactionAsync(ct);
        await LockSeason(dto.SeasonID, ct);
        // Read after the lock, and once: the lock makes the order of these times the order of the saves
        var now = _time.GetUtcNow().UtcDateTime;
        Season season = await _context.Seasons.Include(x => x.SeasonAvailability).Where(x => x.SeasonID == dto.SeasonID).FirstOrDefaultAsync(ct) ?? throw new Exception("Season does not exist");

        SeasonSignup? seasonSignup = await _context.SeasonSignups
            .Include(x => x.SignupAvailability)
            .Where(SeasonSignup.Of(dto.SeasonID, dto.UserID))
            .FirstOrDefaultAsync(ct);

        if (dto.BuiltFromNoSignup && seasonSignup is not null)
            return;

        var choices = new SignupChoices(dto.TeamName, dto.WillCaptain, dto.RequiresAssistanceDrafting,
            dto.Timeslots.Where(x => x.IsChecked).Select(x => x.OptionID).ToArray());
        var withdrawal = seasonSignup is null ? await _context.SignupWithdrawals.AsNoTracking().FirstOrDefaultAsync(SignupWithdrawal.Of(dto.SeasonID, dto.UserID), ct) : null;
        var outcome = seasonSignup is null
            ? SeasonSignup.SignUp(season, dto.UserID, now, choices, cannotSignUpAgain: withdrawal is not null)
            : seasonSignup.Change(season, now, choices);

        // Refused for a captain's team name too long first, then while signups are closed, then without a gamertag (the
        // player's, not the signup's rule), then for a timeslot
        if (outcome.Result is SignupResult.TeamNameTooLong)
            throw new SignupTeamNameTooLongException();
        if (outcome.Result is SignupResult.SignupsClosed)
            throw new SignupsClosedException();
        if (outcome.Result is SignupResult.WithdrawnByStaff)
            throw new SignupWithdrawnByStaffException(withdrawal?.Reason);
        if (!await _context.Users.AnyAsync(u => u.Id == dto.UserID && u.XboxUserID != null, ct))
            throw new SignupNeedsGamertagException();

        switch (outcome.Result)
        {
            case SignupResult.TimeslotsNotOffered:
                throw new Exception($"Cannot add options for season {dto.SeasonID}. The following are not valid {string.Join(',', outcome.RefusedTimeslots!)}");
            case SignupResult.SignedUp:
                await RememberAFinishedDraft(season, now, ct);
                _context.SeasonSignups.Add(outcome.Signup!);
                break;
        }

        await _context.SaveChangesAsync(ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);
    }

    /// <summary>A draft that is over as someone new signs up stays over (<see cref="Season.DraftEndedAt"/>): asked before the signup is saved.</summary>
    private async Task RememberAFinishedDraft(Season season, DateTime now, CancellationToken ct)
    {
        if (season.DraftEndedAt is null && await _context.Seasons.Where(x => x.SeasonID == season.SeasonID).Where(Season.DraftOverAt(now)).AnyAsync(ct))
            season.RememberDraftEnded(now);
    }

    // Staff's signups: for a chosen player, whether or not signups are open, never for an imported season

    /// <summary>What staff are told for a season the historical archive imported.</summary>
    public const string ImportedSeason = "That season was imported from the historical archive: its signups can't be changed here.";

    /// <summary>What staff are told for a player with no gamertag set.</summary>
    public const string PlayerHasNoGamertag = "That player has no gamertag set, so they can't be signed up.";

    /// <summary>
    /// The player's signup for the season as staff see it, with the season's timeslots checked where it has them (a player with
    /// no signup yet gets none checked), for the form that adds or corrects it. A timeslot the signup keeps from before the
    /// season changed its times comes too, checked and marked <see cref="TimeslotDto.NoLongerOffered"/>, so a correction keeps it
    /// unless staff take it off. Times are in the given offset in minutes, as the player's own are.
    /// </summary>
    /// <exception cref="SeasonRefusedException">Thrown (404) when there is no such season, or no such player with a gamertag</exception>
    public async Task<SignupResponseDto> GetSignupForStaff(int seasonID, int userID, int offset, CancellationToken ct = default)
    {
        if (!await _context.Seasons.AnyAsync(x => x.SeasonID == seasonID, ct))
            throw new SeasonRefusedException("There is no such season.", StatusCodes.Status404NotFound);
        if (await GetSignup(seasonID, offset, userID, ct) is not { } signup)
            signup = new SignupResponseDto { SeasonID = seasonID, UserID = userID, PersonName = await PlayerName(userID, ct), Timeslots = await GetTimeslots(seasonID, offset, userID, ct) };

        var offered = signup.Timeslots.Select(t => t.OptionID).ToHashSet();
        var kept = (await ChosenOptionIDs(seasonID, userID, ct)).Where(id => !offered.Contains(id)).ToList();
        if (kept.Count > 0)
        {
            var offsetTimespan = TimeSpan.FromMinutes(offset);
            var noLongerOffered = await _context.Availability.Where(o => kept.Contains(o.AvailabilityOptionID))
                .Select(o => new TimeslotDto { OptionID = o.AvailabilityOptionID, DayOfWeek = o.DayOfWeek, Time = o.Time, IsChecked = true, NoLongerOffered = true })
                .ToListAsync(ct);
            foreach (var item in noLongerOffered)
                Shift(item, offsetTimespan);
            signup.Timeslots = [.. signup.Timeslots, .. noLongerOffered.OrderBy(t => t.DayOfWeek)];
        }
        return signup;
    }

    /// <summary>The season's name, for a reply that says which season; "Season N" when it has none.</summary>
    public async Task<string> SeasonName(int seasonID, CancellationToken ct = default)
        => await _context.Seasons.Where(x => x.SeasonID == seasonID).Select(x => x.SeasonName).FirstOrDefaultAsync(ct) is { Length: > 0 } name ? name : $"Season {seasonID}";

    /// <summary>Whether the player has a signup for the season.</summary>
    public Task<bool> HasSignup(int seasonID, int userID, CancellationToken ct = default)
        => _context.SeasonSignups.AnyAsync(SeasonSignup.Of(seasonID, userID), ct);

    /// <summary>Whether the season was imported from the historical archive, so its signups can't be changed here.</summary>
    public Task<bool> IsImported(int seasonID, CancellationToken ct = default)
        => _context.Seasons.Where(x => x.SeasonID == seasonID).AnyAsync(Season.ImportedFromArchive, ct);

    /// <summary>
    /// Staff add a signup for the player (<see cref="SeasonSignup.AddByStaff"/>), under the season's draft lock, as the draft's own
    /// changes are. Adding them lifts a withdrawal that said they can't sign up again. Two adds at once, or one beside the player's
    /// own signup, leave one the loser: told the player is signed up already. The player is told (<see cref="PlayerNotice"/>).
    /// </summary>
    /// <exception cref="SeasonRefusedException">Thrown when the season is imported, the player is not found or already signed up, has no gamertag, or a timeslot isn't the season's</exception>
    /// <exception cref="SignupTeamNameTooLongException">Thrown for a captain's team name that is too long</exception>
    public async Task<PlayerNotice> AddSignupByStaff(SignupRequestDto dto, CancellationToken ct = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await LockSeason(dto.SeasonID, ct);
        var season = await SeasonOf(dto.SeasonID, ct);
        if (!await _context.Users.AnyAsync(u => u.Id == dto.UserID, ct))
            throw new SeasonRefusedException("There is no such player.", StatusCodes.Status404NotFound);
        if (await _context.SeasonSignups.AnyAsync(SeasonSignup.Of(dto.SeasonID, dto.UserID), ct))
            throw AlreadySignedUp();

        var now = _time.GetUtcNow().UtcDateTime;
        var outcome = SeasonSignup.AddByStaff(season, dto.UserID, now, ChoicesOf(dto));
        // The season's rules first, then the player's gamertag (the player's, not the signup's rule)
        Refuse(outcome.Result, outcome.RefusedTimeslots, dto.SeasonID);
        if (!await _context.Users.AnyAsync(u => u.Id == dto.UserID && u.XboxUserID != null, ct))
            throw new SeasonRefusedException(PlayerHasNoGamertag);

        await RememberAFinishedDraft(season, now, ct);
        _context.SeasonSignups.Add(outcome.Signup!);
        // Adding them back lifts the withdrawal that said they can't sign up again
        if (await _context.SignupWithdrawals.FirstOrDefaultAsync(SignupWithdrawal.Of(dto.SeasonID, dto.UserID), ct) is { } held)
        {
            held.Lift();
            _context.SignupWithdrawals.Remove(held);
        }
        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e is not DbUpdateConcurrencyException)
        {
            // One signup a player a season (a unique index): the player's own signup, which takes no lock, may have got in first. The
            // transaction goes (a failed statement can leave it unusable), then a look: a signup there is the answer, any other failure is real
            await transaction.RollbackAsync(ct);
            _context.ChangeTracker.Clear();
            if (await _context.SeasonSignups.AnyAsync(SeasonSignup.Of(dto.SeasonID, dto.UserID), ct))
                throw AlreadySignedUp();
            throw;
        }
        var notice = await TellThePlayer(season, dto.UserID, changed: true, SignupNoticeText.Added(SeasonLabel(season)), ct);
        await SaveAndCommit(notice, transaction, ct);
        return notice;
    }

    private static SeasonRefusedException AlreadySignedUp()
        => new("That player is already signed up for this season: correct their signup instead.", StatusCodes.Status409Conflict);

    /// <summary>
    /// Staff correct the player's signup (<see cref="SeasonSignup.ChangeByStaff"/>), under the season's draft lock: a captain added at the draft
    /// reads the signup's team name under it. A timeslot the signup keeps from before the season changed its times stays when the request
    /// doesn't name it (an unticked one named is taken off on purpose). The player is told what changed, and nothing when nothing did.
    /// </summary>
    /// <exception cref="SeasonRefusedException">Thrown when the season is imported, the player has no signup, or a new timeslot isn't the season's</exception>
    /// <exception cref="SignupTeamNameTooLongException">Thrown for a captain's team name that is too long</exception>
    public async Task<PlayerNotice> ChangeSignupByStaff(SignupRequestDto dto, CancellationToken ct = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await LockSeason(dto.SeasonID, ct);
        var season = await SeasonOf(dto.SeasonID, ct);
        var signup = await SignupOf(dto.SeasonID, dto.UserID, ct);
        var before = (signup.TeamName, signup.WillCaptain, signup.RequiresAssistanceDrafting, Times: signup.SignupAvailability.Select(a => a.AvailabilityOptionID).Order().ToList());

        var named = dto.Timeslots.Select(t => t.OptionID).ToHashSet();
        var offered = season.SeasonAvailability.Select(a => a.AvailabilityOptionID).ToHashSet();
        var kept = signup.SignupAvailability.Select(a => a.AvailabilityOptionID).Where(id => !offered.Contains(id) && !named.Contains(id));
        var choices = ChoicesOf(dto);
        var outcome = signup.ChangeByStaff(season, choices with { Timeslots = [.. choices.Timeslots, .. kept] });
        Refuse(outcome.Result, outcome.RefusedTimeslots, dto.SeasonID);

        var what = new List<string>();
        if (before.TeamName != signup.TeamName)
            what.Add("your team name");
        if (before.WillCaptain != signup.WillCaptain)
            what.Add("whether you will captain");
        if (before.RequiresAssistanceDrafting != signup.RequiresAssistanceDrafting)
            what.Add("whether you need help drafting");
        if (!before.Times.SequenceEqual(signup.SignupAvailability.Select(a => a.AvailabilityOptionID).Order()))
            what.Add("the times you can play");
        await _context.SaveChangesAsync(ct);
        var notice = await TellThePlayer(season, dto.UserID, changed: what.Count > 0, what.Count > 0 ? SignupNoticeText.Changed(SeasonLabel(season), what) : "", ct);
        await SaveAndCommit(notice, transaction, ct);
        return notice;
    }

    /// <summary>
    /// Staff withdraw the player's signup (<see cref="SeasonSignup.WithdrawByStaff"/>): the signup goes, with a reason for the player when staff give one (at most <see cref="SignupWithdrawal.MaxReasonLength"/> characters). With <paramref name="canSignUpAgain"/>
    /// false the player can't sign up again for this season either (<see cref="SignupWithdrawal"/>), until staff add them back or allow it.
    /// Under the season's draft lock, so a captain can't pick the player as they are withdrawn. The player is told, the choice included.
    /// </summary>
    /// <exception cref="SeasonRefusedException">Thrown when the season is imported, the player has no signup, or the player is on one of the season's teams (409: the roster change comes first)</exception>
    public async Task<PlayerNotice> WithdrawSignupByStaff(int seasonID, int userID, bool canSignUpAgain, string? reason = null, CancellationToken ct = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await LockSeason(seasonID, ct);
        var season = await SeasonOf(seasonID, ct);
        var signup = await SignupOf(seasonID, userID, ct);
        var onATeam = await _context.Teams.AnyAsync(t => t.SeasonID == seasonID && t.TeamPlayers.Any(p => p.UserID == userID), ct);

        Refuse(signup.WithdrawByStaff(season, onATeam, canSignUpAgain, reason), null, seasonID);
        var kept = SignupWithdrawal.CleanReason(reason);
        _context.SeasonSignups.Remove(signup);
        // A block can be there already (a user merge leaves a player with both): the choice made now is the one that holds
        var held = await _context.SignupWithdrawals.FirstOrDefaultAsync(SignupWithdrawal.Of(seasonID, userID), ct);
        var now = _time.GetUtcNow().UtcDateTime;
        if (canSignUpAgain)
        {
            if (held is not null)
            {
                held.Lift();
                _context.SignupWithdrawals.Remove(held);
            }
        }
        else if (held is not null)
            held.Renew(now, kept);
        else if (SignupWithdrawal.Record(season, userID, now, kept) is { } withdrawal)
            _context.SignupWithdrawals.Add(withdrawal);
        await _context.SaveChangesAsync(ct);
        await TakeOutOfTheBidDraft(seasonID, userID, ct);
        var notice = await TellThePlayer(season, userID, changed: true, SignupNoticeText.Withdrawn(SeasonLabel(season), canSignUpAgain, kept), ct);
        await SaveAndCommit(notice, transaction, ct);
        return notice;
    }

    /// <summary>
    /// A withdrawn player leaves a bid draft too (<see cref="BidDraft.Withdraw"/>), under the draft lock the withdrawal holds, and the bidding
    /// ends if no one can bid on who is left. Asked once the signup is gone, so the players up no longer have them.
    /// </summary>
    private async Task TakeOutOfTheBidDraft(int seasonID, int userID, CancellationToken ct)
    {
        // A season drafted in turns has none, and one is not made for it here
        if (!await _context.BidDrafts.AnyAsync(d => d.SeasonID == seasonID, ct)
            || await _context.BidDraftBoardAsync(seasonID, ct) is not { } board)
            return;
        board.Draft.Withdraw(userID);
        board.EndIfNoOneCanBid();
        await _context.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Staff let a player sign up again for the season without adding a signup: a withdrawal that said they can't is lifted
    /// (<see cref="SignupWithdrawal.Lift"/>). The player is told.
    /// </summary>
    /// <exception cref="SeasonRefusedException">Thrown (404) when the player isn't one staff said can't sign up again</exception>
    public async Task<PlayerNotice> AllowSignupAgain(int seasonID, int userID, CancellationToken ct = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await LockSeason(seasonID, ct);
        var season = await SeasonOf(seasonID, ct);
        var held = await _context.SignupWithdrawals.FirstOrDefaultAsync(SignupWithdrawal.Of(seasonID, userID), ct)
            ?? throw new SeasonRefusedException("That player can sign up for this season already.", StatusCodes.Status404NotFound);
        held.Lift();
        _context.SignupWithdrawals.Remove(held);
        await _context.SaveChangesAsync(ct);
        var notice = await TellThePlayer(season, userID, changed: true, SignupNoticeText.Allowed(SeasonLabel(season)), ct);
        await SaveAndCommit(notice, transaction, ct);
        return notice;
    }

    /// <summary>
    /// Whether the signed-in player can't sign up again for the season (staff withdrew them and chose so). A player who has a signup by now (a user
    /// merge can leave one beside the block) is not held by it: they keep changing their signup, and nothing of the reason is shown.
    /// </summary>
    public async Task<SignupStatusDto> GetSignupStatus(int seasonID, int userID, CancellationToken ct = default)
    {
        var held = await _context.SignupWithdrawals.AsNoTracking().FirstOrDefaultAsync(SignupWithdrawal.Of(seasonID, userID), ct);
        if (held is null || await HasSignup(seasonID, userID, ct))
            return new SignupStatusDto();
        return new SignupStatusDto { CannotSignUpAgain = true, Reason = held.Reason };
    }

    /// <summary>The block staff put on the player for the season, signup or not (staff's to see: its reason is too).</summary>
    public async Task<SignupStatusDto> GetBlock(int seasonID, int userID, CancellationToken ct = default)
    {
        var held = await _context.SignupWithdrawals.AsNoTracking().FirstOrDefaultAsync(SignupWithdrawal.Of(seasonID, userID), ct);
        return new SignupStatusDto { CannotSignUpAgain = held is not null, Reason = held?.Reason };
    }

    /// <summary>The players staff withdrew from the season and chose that they can't sign up again, newest first (staff's list); one who has a signup by now is not held by it, so not listed.</summary>
    public Task<List<SignupWithdrawalDto>> GetWithdrawals(int seasonID, CancellationToken ct = default)
        => _context.SignupWithdrawals.Where(w => w.SeasonID == seasonID && !_context.SeasonSignups.Any(s => s.SeasonID == w.SeasonID && s.UserID == w.UserID))
            .OrderByDescending(w => w.Timestamp)
            .Select(w => new SignupWithdrawalDto
            {
                UserID = w.UserID,
                PersonName = UserNames.Pick(w.User.XboxUser!.Gamertag, w.User.DiscordUser!.DiscordUsername, w.User.DisplayName, w.User.UserName),
                Timestamp = w.Timestamp,
                Reason = w.Reason,
            }).AsNoTracking().ToListAsync(ct);

    private static string SeasonLabel(Season season) => string.IsNullOrWhiteSpace(season.SeasonName) ? $"Season {season.SeasonID}" : season.SeasonName;

    /// <summary>
    /// Queues the private Discord message to the player with the change (the outbox adds it to the context: nothing is sent for a change
    /// that fails, nor twice), unless nothing changed, the season isn't announced (the player can't know of it) or they have no Discord linked.
    /// </summary>
    private async Task<PlayerNotice> TellThePlayer(Season season, int userID, bool changed, string content, CancellationToken ct)
    {
        if (!changed)
            return PlayerNotice.NothingChanged;
        if (!season.IsPublicAsOf(_time.GetUtcNow().UtcDateTime))
            return PlayerNotice.SeasonNotAnnounced;
        if (_outbox is null || !await _context.Users.AnyAsync(u => u.Id == userID && u.DiscordUserID != null, ct))
            return PlayerNotice.NoDiscordLinked;
        await _outbox.EnqueueAsync(SignupNoticePayload.Kind, new SignupNoticePayload(userID, content), SignupNoticePayload.GroupOf(season.SeasonID, userID), ct);
        return PlayerNotice.Told;
    }

    /// <summary>Saves the message queued (when there is one) and commits the change with it.</summary>
    private async Task SaveAndCommit(PlayerNotice notice, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, CancellationToken ct)
    {
        if (notice is PlayerNotice.Told)
            await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private Task LockSeason(int seasonID, CancellationToken ct) => _locks?.LockSeasonRowAsync(seasonID, ct) ?? Task.CompletedTask;

    /// <summary>The timeslots the player's signup has, the season's still offering them or not; none without a signup.</summary>
    public Task<List<int>> ChosenOptionIDs(int seasonID, int userID, CancellationToken ct = default)
        => _context.SeasonSignups.Where(SeasonSignup.Of(seasonID, userID)).SelectMany(x => x.SignupAvailability.Select(a => a.AvailabilityOptionID)).ToListAsync(ct);

    private async Task<Season> SeasonOf(int seasonID, CancellationToken ct)
        => await _context.Seasons.Include(x => x.SeasonAvailability).FirstOrDefaultAsync(x => x.SeasonID == seasonID, ct)
            ?? throw new SeasonRefusedException("There is no such season.", StatusCodes.Status404NotFound);

    private async Task<SeasonSignup> SignupOf(int seasonID, int userID, CancellationToken ct)
        => await _context.SeasonSignups.Include(x => x.SignupAvailability).FirstOrDefaultAsync(SeasonSignup.Of(seasonID, userID), ct)
            ?? throw new SeasonRefusedException("That player has no signup for this season.", StatusCodes.Status404NotFound);

    private async Task<string?> PlayerName(int userID, CancellationToken ct)
        => await _context.Users.Where(u => u.Id == userID && u.XboxUserID != null)
            .Select(u => UserNames.Pick(u.XboxUser!.Gamertag, u.DiscordUser!.DiscordUsername, u.DisplayName, u.UserName))
            .FirstOrDefaultAsync(ct)
            ?? throw new SeasonRefusedException("There is no such player with a gamertag.", StatusCodes.Status404NotFound);

    private static SignupChoices ChoicesOf(SignupRequestDto dto)
        => new(dto.TeamName, dto.WillCaptain, dto.RequiresAssistanceDrafting, dto.Timeslots.Where(x => x.IsChecked).Select(x => x.OptionID).ToArray());

    /// <summary>The refusal of a staff change, as the user is told it; nothing for the results that went through.</summary>
    private static void Refuse(SignupResult result, IReadOnlyList<int>? refusedTimeslots, int seasonID)
    {
        switch (result)
        {
            case SignupResult.SeasonImported:
                throw new SeasonRefusedException(ImportedSeason);
            case SignupResult.TeamNameTooLong:
                throw new SignupTeamNameTooLongException();
            case SignupResult.TimeslotsNotOffered:
                throw new SeasonRefusedException($"Season {seasonID} doesn't offer these timeslots: {string.Join(", ", refusedTimeslots ?? [])}");
            case SignupResult.ReasonTooLong:
                throw new SeasonRefusedException($"The reason can be at most {SignupWithdrawal.MaxReasonLength} characters.");
            case SignupResult.OnATeam:
                throw new SeasonRefusedException("That player is on one of the season's teams: take them off the roster first, then withdraw their signup.", StatusCodes.Status409Conflict);
        }
    }
}
