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
    private readonly SeasonService _seasons;
    private readonly SeasonVisibility _visibility;

    public CommissionerAwardTools(ToolCaller caller, SeasonAwardService awards, SeasonService seasons, SeasonVisibility visibility)
    {
        _caller = caller;
        _awards = awards;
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
        + "events channel hears of them. Commissioners and sysadmins.")]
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
}
