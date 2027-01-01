using System.ComponentModel;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Seasons;

namespace GrifballWebApp.Application.Tools;

/// <summary>
/// The awards staff give a season (#885), as the awards editor does them, on the same service as the editor and /admin awards: give,
/// change and take away awards (drafts only staff see), put them in order, and publish them to the season's page and the winners'
/// profiles (Discord hears of it). A refusal (a name taken, no winner) is the answer, as the site's 400 is.
/// </summary>
[ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
public class CommissionerAwardTools
{
    private const string WinnersHelp = "Each winner is a player (userID), a team of the season (teamID), or a player with their team (both), with an optional value.";

    private readonly ToolCaller _caller;
    private readonly SeasonAwardService _awards;
    private readonly SeasonAwardVotingService _voting;
    private readonly SeasonService _seasons;
    private readonly SeasonVisibility _visibility;

    public CommissionerAwardTools(ToolCaller caller, SeasonAwardService awards, SeasonAwardVotingService voting, SeasonService seasons, SeasonVisibility visibility)
    {
        _caller = caller;
        _awards = awards;
        _voting = voting;
        _seasons = seasons;
        _visibility = visibility;
    }

    private Task<int> Season(int? seasonID, CancellationToken ct)
        => StaffSeasons.SeasonOrDefault(_seasons, _visibility, _caller, seasonID, SeasonPurpose.Current, ct);

    [Description("Gives a season an award, as a draft only staff see until publish_season_awards: a name and one or more winners. " + WinnersHelp
        + " Refused when the season has an award of that name. Commissioners and sysadmins.")]
    public async Task<string> GiveSeasonAward(
        [Description("The award's name; suggest_season_awards gives the names past seasons used.")] string name,
        [Description("The winners, in order.")] List<SeasonAwardWinnerRequestDto> winners,
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        await _awards.GiveAsync(await Season(seasonID, ct), new SeasonAwardRequestDto { Name = name, Winners = winners }, ct);
        return $"The award {name.Trim()} is given, as a draft: publish_season_awards shows it.";
    }

    [Description("Changes an award staff gave: its name and winners, in order. It stays as published as it was. " + WinnersHelp + " Commissioners and sysadmins.")]
    public async Task<string> ChangeSeasonAward(
        [Description("The award's name now.")] string currentName,
        [Description("Its name after.")] string name,
        [Description("Its winners after, in order.")] List<SeasonAwardWinnerRequestDto> winners,
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        await _awards.ChangeAsync(await Season(seasonID, ct), currentName, new SeasonAwardRequestDto { Name = name, Winners = winners }, ct);
        return $"The award {name.Trim()} is changed.";
    }

    [Description("Takes an award staff gave away, with all its winners. The archive's awards can't be removed here. Commissioners and sysadmins.")]
    public async Task<string> RemoveSeasonAward(
        [Description("The award's name.")] string name,
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        await _awards.RemoveAsync(await Season(seasonID, ct), name, ct);
        return $"The award {name.Trim()} is removed.";
    }

    [Description("Publishes the drafts among the awards staff gave: they show on the season's page and the winners' profiles, and Discord's "
        + "events channel hears of them. Only once the season is over (its final decided, or its end date passed). Commissioners and sysadmins.")]
    public async Task<string> PublishSeasonAwards(
        [Description("The awards' names; left out, every draft.")] List<string>? names = null,
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var published = await _awards.PublishAsync(await Season(seasonID, ct), names, ct);
        return published.Count == 0 ? "No draft was left to publish." : $"Published: {string.Join(", ", published)}.";
    }

    [Description("Takes published awards among those staff gave back to drafts: only staff see them again. Commissioners and sysadmins.")]
    public async Task<string> WithdrawSeasonAwards(
        [Description("The awards' names; left out, all of staff's published awards.")] List<string>? names = null,
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var taken = await _awards.WithdrawAsync(await Season(seasonID, ct), names, ct);
        return taken.Count == 0 ? "No published award was left to take back." : $"Back to drafts: {string.Join(", ", taken)}.";
    }

    [Description("Puts an award to the season's players' vote, before voting opens: a name, and whether a player or a team can win it. Open voting with open_award_voting. Commissioners and sysadmins.")]
    public async Task<string> SetUpAwardVoting(
        [Description("The award's name; suggest_season_awards gives the names past seasons used.")] string name,
        [Description("Whether a player or a team can win it: Player or Team.")] string candidates,
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        if (!Enum.TryParse<GrifballWebApp.Domain.League.AwardCandidates>(candidates?.Trim(), ignoreCase: true, out var kind))
            throw new ToolException("Say who can win it: Player or Team.");
        await _voting.SetUpAsync(await Season(seasonID, ct), new SetUpAwardVoteRequestDto { Name = name, Candidates = kind }, ct);
        return $"The award {name.Trim()} is on the ballot.";
    }

    [Description("Takes an award off the ballot, before voting opens. Commissioners and sysadmins.")]
    public async Task<string> RemoveAwardFromVoting(
        [Description("The award's name.")] string name,
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        await _voting.RemoveAsync(await Season(seasonID, ct), name, ct);
        return $"The award {name.Trim()} is off the ballot.";
    }

    [Description("Opens the players' voting on the awards put to the vote, until a closing time in UTC, and tells Discord's events channel. Only once the season is over (its final decided, or its end date passed). Commissioners and sysadmins.")]
    public async Task<string> OpenAwardVoting(
        [Description("When voting closes, in UTC (2026-12-20T20:00:00Z).")] DateTime closesAt,
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        await _voting.OpenAsync(await Season(seasonID, ct), closesAt, ct);
        return "Voting is open.";
    }

    [Description("Changes when open voting closes, in UTC; a reopened vote's closing time must stay at least a day away. Commissioners and sysadmins.")]
    public async Task<string> ChangeAwardVotingClose(
        [Description("When voting closes, in UTC (2026-12-20T20:00:00Z).")] DateTime closesAt,
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        await _voting.ChangeCloseAsync(await Season(seasonID, ct), closesAt, ct);
        return "The closing time is changed.";
    }

    [Description("Opens closed voting again until a closing time in UTC, at least a day away; it ends only then (no closing by hand). Awards staff gave or changed by hand are left off it: the votes cast are kept, players add or change theirs, a missed award can be "
        + "set up meanwhile, and closing counts again. Winners already published stay shown until the new result is published, which replaces them: "
        + "then confirmAnnounced must be true, after telling the user so. Commissioners and sysadmins.")]
    public async Task<string> ReopenAwardVoting(
        [Description("When voting closes, in UTC (2026-12-20T20:00:00Z).")] DateTime closesAt,
        [Description("True once the user knows the winners are announced already and wants the vote reopened.")] bool confirmAnnounced = false,
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var season = await Season(seasonID, ct);
        await _voting.ReopenAsync(season, closesAt, confirmAnnounced, ct);
        var leftOff = SeasonAwardVotingService.LeftOffNote((await _voting.GetAsync(season, ct)).LeftOff);
        return $"Voting is open again. {leftOff}".TrimEnd();
    }

    [Description("Closes open voting now and counts it: whoever has the most votes wins each award, and the winners become drafts for publish_season_awards. No count is shown. Not a reopened vote: that one ends only at its closing time. Commissioners and sysadmins.")]
    public async Task<string> CloseAwardVoting(
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        await _voting.CloseAsync(await Season(seasonID, ct), ct);
        return "Voting is closed and counted: the winners are drafts.";
    }
}
