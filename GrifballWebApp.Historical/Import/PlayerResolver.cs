using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.Queries;

namespace GrifballWebApp.Historical.Import;

/// <summary>How a historical gamertag was matched to a user.</summary>
public enum ResolvedBy
{
    /// <summary>The Xbox account (XUID) of a Waypoint match row, linked to the user.</summary>
    Xuid,
    /// <summary>Sheet rows or titles imported before under the same gamertag (a re-run, or a placeholder merged since).</summary>
    EarlierRows,
    /// <summary>An Xbox account's gamertag history covering the season.</summary>
    GamertagHistory,
    /// <summary>An account's current gamertag, with no rename known after the season began.</summary>
    CurrentGamertag,
    /// <summary>A placeholder (historical:&lt;gamertag&gt;) made before.</summary>
    Placeholder,
    /// <summary>A placeholder made now.</summary>
    NewPlaceholder,
}

public readonly record struct Resolution(int UserId, ResolvedBy By);

/// <summary>
/// Finds the user a gamertag of a historical season belongs to, for when that season began (<c>windowStart</c>): a gamertag is matched to the account that had it then, never to an account only because it holds
/// the gamertag now. In order:
/// <list type="number">
/// <item>A Waypoint row's XUID: the user linked to that Xbox account.</item>
/// <item>The user of this season's sheet rows, titles or awards imported before under that gamertag: a re-run (also after a
/// commissioner moved them to another user).</item>
/// <item>XboxGamertagHistory: an account that still had the gamertag when the season began (its LastSeen is not
/// before it), when no other account's history also can.</item>
/// <item>An account whose current gamertag it is, when no rename of that account is known after the season began.</item>
/// <item>Steps 3 and 4 again for a modern gamertag as Xbox shows it, "Name#1234" (a sheet copied the Xbox form), by the
/// name Halo writes it under, "Name1234": only Xbox accounts, by their dates, never another season's rows or a placeholder
/// (an old classic gamertag "Name1234" is likely somebody else).</item>
/// <item>The user of the archive's other seasons' sheet rows, titles or awards under the gamertag (the same player, as far as
/// is known; a placeholder a commissioner merged into an account keeps being found).</item>
/// <item>The placeholder for the gamertag, by its user name.</item>
/// </list>
/// Otherwise it creates the placeholder: IsDummyUser, UserName "historical:{gamertag}" (unique, as NormalizedUserName is,
/// and a name no sign-up can take), DisplayName the gamertag, linked to the Xbox account when the row has one that no
/// user holds, so the player claims it by setting their gamertag.
/// </summary>
internal sealed class PlayerResolver
{
    private readonly IApplicationDbContext _context;
    private readonly DateTime _windowStart;
    private readonly int _seasonId;
    private readonly int? _matchmakingSeasonId;
    private readonly Dictionary<string, Resolution> _byGamertag = new();
    private readonly HistoricalProvenanceLog? _provenance;

    /// <param name="context">The database the players are looked up in and their placeholders created in.</param>
    /// <param name="seasonId">The season being imported; 0 for a matchmaking season (<paramref name="matchmakingSeasonId"/>).</param>
    /// <param name="windowStart">When the imported games' window starts: a gamertag the player had then (not renamed since) is theirs.</param>
    /// <param name="matchmakingSeasonId">The matchmaking season being imported, when <paramref name="seasonId"/> is 0.</param>
    /// <param name="provenance">Where the placeholders it makes are noted as made from (the cell of the gamertag that made each).</param>
    public PlayerResolver(IApplicationDbContext context, int seasonId, DateTime windowStart, int? matchmakingSeasonId = null, HistoricalProvenanceLog? provenance = null)
    {
        _provenance = provenance;
        _context = context;
        _seasonId = seasonId;
        _matchmakingSeasonId = matchmakingSeasonId;
        _windowStart = windowStart;
    }

    public int DummiesCreated { get; private set; }
    /// <summary>Gamertags more than one account's history claims for the season: left to a placeholder.</summary>
    public List<string> Ambiguous { get; } = [];

    /// <param name="rawGamertag">The gamertag as the archive writes it.</param>
    /// <param name="xboxUserId">The Xbox account of a Waypoint match row; null for a sheet's gamertag.</param>
    /// <param name="ct"></param>
    /// <param name="origin">The cell the gamertag is in: a placeholder made for it is noted as made from there.</param>
    public async Task<Resolution> Resolve(string rawGamertag, long? xboxUserId, CancellationToken ct, ArchiveOrigin? origin = null)
    {
        var gamertag = HistoricalKeys.CleanGamertag(rawGamertag);
        var normalized = HistoricalKeys.Normalize(gamertag);

        if (xboxUserId is not null)
            return await ResolveXuid(gamertag, xboxUserId.Value, origin, ct);

        if (_byGamertag.TryGetValue(normalized, out var cached))
            return cached;
        var found = await Find(gamertag, normalized, origin, ct);
        var resolution = found ?? new Resolution(await CreateDummy(gamertag, null, origin,
            "no account, earlier row, gamertag history or placeholder of the season has the gamertag", ct), ResolvedBy.NewPlaceholder);
        _byGamertag[normalized] = resolution;
        return resolution;
    }

    /// <summary>
    /// A Waypoint row: the XUID's user. An XUID nobody holds takes the placeholder of a gamertag its history (or its
    /// current gamertag, under the same date rule) gives for the season, or a new placeholder linked to it.
    /// </summary>
    private async Task<Resolution> ResolveXuid(string gamertag, long xboxUserId, ArchiveOrigin? origin, CancellationToken ct)
    {
        var xboxUser = await _context.XboxUsers.Include(x => x.User).WithPastGamertags().FirstOrDefaultAsync(x => x.XboxUserID == xboxUserId, ct);
        if (xboxUser?.User is not null)
            return new Resolution(xboxUser.User.Id, ResolvedBy.Xuid);

        var tags = new List<string>();
        if (xboxUser is not null)
        {
            tags.AddRange(xboxUser.PastGamertags.Where(Overlaps).Select(h => h.Gamertag));
            if (xboxUser.LastRenamedAt is not DateTime renamed || renamed <= _windowStart)
                tags.Add(xboxUser.Gamertag);
        }

        foreach (var tag in tags.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var placeholder = await PlaceholderOf(tag, ct);
            // Someone signs in with the account: the player's placeholder stays theirs, untied, rather than a second one made
            if (placeholder is { XboxUserID: null } && !await _context.CanGivePlaceholder(placeholder, User.XboxLoginProvider, xboxUserId, ct))
                return new Resolution(placeholder.Id, ResolvedBy.Placeholder);
            // A placeholder tied to an account already is another account's (refused)
            if (placeholder is not null && await _context.CanGivePlaceholder(placeholder, User.XboxLoginProvider, xboxUserId, ct)
                && placeholder.TieToXbox(xboxUserId) is XboxTie.Tied)
            {
                await _context.SaveChangesAsync(ct);
                _provenance?.Changed(placeholder, origin, $"Tied to Xbox account {xboxUserId}: a Waypoint match row has it, and its gamertag history gives {tag} for the season");
                return new Resolution(placeholder.Id, ResolvedBy.Placeholder);
            }
        }
        return new Resolution(await CreateDummy(gamertag, xboxUser, origin,
            $"a Waypoint match row has Xbox account {xboxUserId}, which no user or placeholder holds", ct), ResolvedBy.NewPlaceholder);
    }

    private async Task<Resolution?> Find(string gamertag, string normalized, ArchiveOrigin? origin, CancellationToken ct)
    {
        // A re-run of this season: whoever its rows under the gamertag are (also after a commissioner moved them)
        var sameSeason = await EarlierRows(gamertag, thisSeason: true, ct);
        if (sameSeason is not null)
            return new Resolution(sameSeason.Value, ResolvedBy.EarlierRows);

        var found = await FromAccounts(gamertag, normalized, origin, ct);
        // A modern gamertag as Xbox shows it ("Name#1234"): Halo writes it "Name1234". Only an Xbox account that had it
        // then, by the same date rules: an old classic gamertag "Name1234" (another season's rows, its placeholder) is
        // likely somebody else, since suffixes only came with modern gamertags
        if (found is null && HistoricalKeys.HaloForm(gamertag) is { } halo)
            found = await FromAccounts(halo, HistoricalKeys.Normalize(halo), origin, ct, reportAs: gamertag);
        if (found is not null)
            return found;

        // No account had it then, as far as is known: the archive's other seasons under the gamertag are the same player
        var otherSeasons = await EarlierRows(gamertag, thisSeason: false, ct);
        if (otherSeasons is not null)
            return new Resolution(otherSeasons.Value, ResolvedBy.EarlierRows);

        var placeholder = await PlaceholderOf(gamertag, ct);
        return placeholder is null ? null : new Resolution(placeholder.Id, ResolvedBy.Placeholder);
    }

    /// <summary>
    /// The Xbox account that had the gamertag when the season began: by its gamertag history (<see cref="FromHistory"/>),
    /// else by its current gamertag with no rename known since. <paramref name="reportAs"/>: the spelling an ambiguous
    /// history is reported under (the sheet's), when the gamertag looked up is another form of it.
    /// </summary>
    private async Task<Resolution?> FromAccounts(string gamertag, string normalized, ArchiveOrigin? origin, CancellationToken ct, string? reportAs = null)
    {
        var fromHistory = await FromHistory(gamertag, normalized, origin, ct, reportAs);
        if (fromHistory is not null)
            return fromHistory;

        // Compared normalized (trimmed, inner whitespace collapsed; case by collation and upper-casing): the spaces are
        // taken out in SQL to find the candidates, then the normalized forms compared
        var compact = gamertag.Replace(" ", "");
        var current = (await _context.XboxUsers.Where(x => x.Gamertag.Replace(" ", "") == compact && x.User != null)
                // Of accounts sharing the gamertag, the one Halo still resolves; a flagged account alone is still who had it
                .UnlessAnotherHoldsTheGamertag(_context)
                .Select(x => new { x.XboxUserID, x.Gamertag, UserId = x.User!.Id }).ToListAsync(ct))
            .OrderBy(x => x.XboxUserID)
            .FirstOrDefault(x => HistoricalKeys.Normalize(x.Gamertag) == normalized);
        if (current is not null)
        {
            var renamed = (await _context.XboxUsers.WithPastGamertags().FirstAsync(x => x.XboxUserID == current.XboxUserID, ct)).LastRenamedAt;
            if (renamed is null || renamed <= _windowStart)
                return new Resolution(current.UserId, ResolvedBy.CurrentGamertag);
        }
        return null;
    }

    /// <summary>The user of the sheet rows (stats, ladder), titles or awards under the gamertag, in the seasons chosen.</summary>
    private async Task<int?> EarlierRows(string gamertag, bool thisSeason, CancellationToken ct)
    {
        var fromStats = await _context.PlayerSeasonStats
            .Where(s => s.Gamertag == gamertag && (s.SeasonID == _seasonId) == thisSeason)
            .OrderBy(s => s.PlayerSeasonStatID).Select(s => (int?)s.UserID).FirstOrDefaultAsync(ct);
        if (fromStats is not null)
            return fromStats;
        var fromMatchmaking = await _context.MatchmakingPlayerStats
            .Where(s => s.Gamertag == gamertag && (s.MatchmakingSeasonID == _matchmakingSeasonId) == thisSeason)
            .OrderBy(s => s.MatchmakingPlayerStatID).Select(s => (int?)s.UserID).FirstOrDefaultAsync(ct);
        if (fromMatchmaking is not null)
            return fromMatchmaking;
        var fromLadder = await _context.MatchmakingLadderRanks
            .Where(r => r.Gamertag == gamertag && (r.MatchmakingSeasonID == _matchmakingSeasonId) == thisSeason)
            .OrderBy(r => r.MatchmakingLadderRankID).Select(r => (int?)r.UserID).FirstOrDefaultAsync(ct);
        if (fromLadder is not null)
            return fromLadder;
        var fromTitles = await _context.Seasons.Championships()
            .Where(c => c.GamertagUsed == gamertag && (c.SeasonID == _seasonId) == thisSeason)
            .OrderBy(c => c.PlayerChampionshipID).Select(c => (int?)c.UserID).FirstOrDefaultAsync(ct);
        if (fromTitles is not null)
            return fromTitles;
        // An award's winner (one only an award names, or a merge moved it)
        return await _context.Seasons.Awards()
            .Where(a => a.UserID != null && a.WinnerName == gamertag && (a.SeasonID == _seasonId) == thisSeason)
            .OrderBy(a => a.SeasonAwardID).Select(a => a.UserID).FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// The account whose history has the gamertag at a time that can include the season (see <see cref="Overlaps"/>).
    /// When more than one account's history can (a gamertag reused after its owner let go of it), none is chosen.
    /// </summary>
    private async Task<Resolution?> FromHistory(string gamertag, string normalized, ArchiveOrigin? origin, CancellationToken ct, string? reportAs = null)
    {
        var holders = await _context.XboxUsers.Where(x => x.PastGamertags.Any(h => h.NormalizedGamertag == normalized))
            .Include(x => x.User).WithPastGamertags()
            .ToListAsync(ct);
        var accounts = holders.Where(x => x.PastGamertags.Any(h => h.NormalizedGamertag == normalized && Overlaps(h)))
            .OrderBy(x => x.XboxUserID).ToList();
        if (accounts.Count == 0)
            return null;
        if (accounts.Count > 1)
        {
            Ambiguous.Add(reportAs ?? gamertag);
            return null;
        }
        var xboxUser = accounts[0];
        if (xboxUser.User is not null)
            return new Resolution(xboxUser.User.Id, ResolvedBy.GamertagHistory);
        var placeholder = await PlaceholderOf(gamertag, ct);
        if (placeholder is { XboxUserID: null } && !await _context.CanGivePlaceholder(placeholder, User.XboxLoginProvider, xboxUser.XboxUserID, ct))
            return new Resolution(placeholder.Id, ResolvedBy.GamertagHistory);
        // A placeholder tied to an account already is another account's (refused)
        if (placeholder is not null && await _context.CanGivePlaceholder(placeholder, User.XboxLoginProvider, xboxUser.XboxUserID, ct)
            && placeholder.TieToXbox(xboxUser.XboxUserID) is XboxTie.Tied)
        {
            await _context.SaveChangesAsync(ct);
            _provenance?.Changed(placeholder, origin, $"Tied to Xbox account {xboxUser.XboxUserID}: its gamertag history has {gamertag} for the season");
            return new Resolution(placeholder.Id, ResolvedBy.GamertagHistory);
        }
        return new Resolution(await CreateDummy(gamertag, xboxUser, origin,
            $"Xbox account {xboxUser.XboxUserID}'s gamertag history has it for the season, and no user or placeholder holds the account", ct), ResolvedBy.GamertagHistory);
    }

    /// <summary>
    /// Whether the account may have had the gamertag during the season: it hadn't let go of it before the season began.
    /// Only LastSeen bounds the period: FirstSeen is when the app first saw the account with it (a rename noticed, a row
    /// version, an approved season), not when the account took it, and archive seasons are usually older.
    /// </summary>
    private bool Overlaps(XboxGamertagHistory h) => h.WasHeldAt(_windowStart);

    private Task<User?> PlaceholderOf(string gamertag, CancellationToken ct) => new GamertagMatching(_context).PlaceholderAsync(gamertag, untiedOnly: false, ct);

    /// <summary>The gamertag's placeholder, made the one way placeholders are (<see cref="GamertagMatching.CreatePlaceholderAsync"/>):
    /// an Xbox account the gamertag's placeholder isn't tied to (it is another's, or the dates didn't tie it to this one)
    /// gets a placeholder of its own, named after its XUID too.</summary>
    private async Task<int> CreateDummy(string gamertag, XboxUser? xboxUser, ArchiveOrigin? origin, string why, CancellationToken ct)
    {
        var (user, created) = await new GamertagMatching(_context).CreatePlaceholderAsync(gamertag, xboxUser, ct);
        if (created)
        {
            DummiesCreated++;
            _provenance?.Created(user, origin, $"Placeholder for {gamertag}: {why}");
        }
        return user.Id;
    }
}
