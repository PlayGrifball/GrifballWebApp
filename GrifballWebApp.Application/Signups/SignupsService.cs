using GrifballWebApp.Application.Database;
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
    public SignupsService(IApplicationDbContext grifballContext, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _context = grifballContext;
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
            item.Time = item.Time.Add(offsetTimespan, out var wrappedDays);
            item.DayOfWeek = (DayOfWeek)MathMod((int)item.DayOfWeek + wrappedDays, 7);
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
        var now = _time.GetUtcNow().UtcDateTime;
        Season season = await _context.Seasons.Include(x => x.SeasonAvailability).Where(x => x.SeasonID == dto.SeasonID).FirstOrDefaultAsync(ct) ?? throw new Exception("Season does not exist");

        SeasonSignup? seasonSignup = await _context.SeasonSignups
            .Include(x => x.SignupAvailability)
            .Where(SeasonSignup.Of(dto.SeasonID, dto.UserID))
            .FirstOrDefaultAsync(ct);

        var choices = new SignupChoices(dto.TeamName, dto.WillCaptain, dto.RequiresAssistanceDrafting,
            dto.Timeslots.Where(x => x.IsChecked).Select(x => x.OptionID).ToArray());
        var outcome = seasonSignup is null
            ? SeasonSignup.SignUp(season, dto.UserID, now, choices)
            : seasonSignup.Change(season, now, choices);

        // Refused for a captain's team name too long first, then while signups are closed, then without a gamertag (the
        // player's, not the signup's rule), then for a timeslot
        if (outcome.Result is SignupResult.TeamNameTooLong)
            throw new SignupTeamNameTooLongException();
        if (outcome.Result is SignupResult.SignupsClosed)
            throw new SignupsClosedException();
        if (!await _context.Users.AnyAsync(u => u.Id == dto.UserID && u.XboxUserID != null, ct))
            throw new SignupNeedsGamertagException();

        switch (outcome.Result)
        {
            case SignupResult.TimeslotsNotOffered:
                throw new Exception($"Cannot add options for season {dto.SeasonID}. The following are not valid {string.Join(',', outcome.RefusedTimeslots!)}");
            case SignupResult.SignedUp:
                _context.SeasonSignups.Add(outcome.Signup!);
                break;
        }

        await _context.SaveChangesAsync(ct);
    }

    // Staff's signups: for a chosen player, whether or not signups are open, never for an imported season

    /// <summary>What staff are told for a season the historical archive imported.</summary>
    public const string ImportedSeason = "That season was imported from the historical archive: its signups can't be changed here.";

    /// <summary>
    /// The player's signup for the season as staff see it, with the season's timeslots checked where it has them (a player with
    /// no signup yet gets none checked), for the form that adds or corrects it. Times are in the given offset in minutes, as
    /// the player's own are.
    /// </summary>
    /// <exception cref="SeasonRefusedException">Thrown (404) when there is no such season, or no such player with a gamertag</exception>
    public async Task<SignupResponseDto> GetSignupForStaff(int seasonID, int userID, int offset, CancellationToken ct = default)
    {
        if (!await _context.Seasons.AnyAsync(x => x.SeasonID == seasonID, ct))
            throw new SeasonRefusedException("There is no such season.", StatusCodes.Status404NotFound);
        if (await GetSignup(seasonID, offset, userID, ct) is { } signup)
            return signup;

        var name = await PlayerName(userID, ct);
        return new SignupResponseDto { SeasonID = seasonID, UserID = userID, PersonName = name, Timeslots = await GetTimeslots(seasonID, offset, userID, ct) };
    }

    /// <summary>Staff add a signup for the player (<see cref="SeasonSignup.AddByStaff"/>).</summary>
    /// <exception cref="SeasonRefusedException">Thrown when the season is imported, the player is not found or already signed up, or a timeslot isn't the season's</exception>
    /// <exception cref="SignupTeamNameTooLongException">Thrown for a captain's team name that is too long</exception>
    /// <exception cref="SignupNeedsGamertagException">Thrown when the player has no gamertag set</exception>
    public async Task AddSignupByStaff(SignupRequestDto dto, CancellationToken ct = default)
    {
        var season = await SeasonOf(dto.SeasonID, ct);
        if (!await _context.Users.AnyAsync(u => u.Id == dto.UserID, ct))
            throw new SeasonRefusedException("There is no such player.", StatusCodes.Status404NotFound);
        if (await _context.SeasonSignups.AnyAsync(SeasonSignup.Of(dto.SeasonID, dto.UserID), ct))
            throw new SeasonRefusedException("That player is already signed up for this season: correct their signup instead.", StatusCodes.Status409Conflict);

        var outcome = SeasonSignup.AddByStaff(season, dto.UserID, _time.GetUtcNow().UtcDateTime, ChoicesOf(dto));
        // The season's rules first, then the player's gamertag (the player's, not the signup's rule)
        Refuse(outcome.Result, outcome.RefusedTimeslots, dto.SeasonID);
        if (!await _context.Users.AnyAsync(u => u.Id == dto.UserID && u.XboxUserID != null, ct))
            throw new SignupNeedsGamertagException();

        _context.SeasonSignups.Add(outcome.Signup!);
        await _context.SaveChangesAsync(ct);
    }

    /// <summary>Staff correct the player's signup (<see cref="SeasonSignup.ChangeByStaff"/>).</summary>
    /// <exception cref="SeasonRefusedException">Thrown when the season is imported, the player has no signup, or a new timeslot isn't the season's</exception>
    /// <exception cref="SignupTeamNameTooLongException">Thrown for a captain's team name that is too long</exception>
    public async Task ChangeSignupByStaff(SignupRequestDto dto, CancellationToken ct = default)
    {
        var season = await SeasonOf(dto.SeasonID, ct);
        var signup = await SignupOf(dto.SeasonID, dto.UserID, ct);

        var outcome = signup.ChangeByStaff(season, ChoicesOf(dto));
        Refuse(outcome.Result, outcome.RefusedTimeslots, dto.SeasonID);
        await _context.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Staff withdraw the player's signup (<see cref="SeasonSignup.WithdrawByStaff"/>): the signup goes, and the player may sign up again
    /// while signups are open.
    /// </summary>
    /// <exception cref="SeasonRefusedException">Thrown when the season is imported, the player has no signup, or the player is on one of the season's teams (409: the roster change comes first)</exception>
    public async Task WithdrawSignupByStaff(int seasonID, int userID, CancellationToken ct = default)
    {
        var season = await SeasonOf(seasonID, ct);
        var signup = await SignupOf(seasonID, userID, ct);
        var onATeam = await _context.Teams.AnyAsync(t => t.SeasonID == seasonID && t.TeamPlayers.Any(p => p.UserID == userID), ct);

        Refuse(signup.WithdrawByStaff(season, onATeam), null, seasonID);
        _context.SeasonSignups.Remove(signup);
        await _context.SaveChangesAsync(ct);
    }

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
            case SignupResult.OnATeam:
                throw new SeasonRefusedException("That player is on one of the season's teams: take them off the roster first, then withdraw their signup.", StatusCodes.Status409Conflict);
        }
    }
}
