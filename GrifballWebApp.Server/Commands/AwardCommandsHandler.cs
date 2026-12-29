using DiscordInterface.Generated;
using GrifballWebApp.Application;
using DiscordInterfaces;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Server.Extensions;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// /admin awards: the awards staff give a season (<see cref="SeasonAwardService"/>, the site's awards editor): list them with the
/// leaders' suggestions, give one as a draft, remove it, publish drafts (the events channel hears of it) or take them back.
/// Commissioner or Sysadmin; every reply ephemeral.
/// </summary>
public class AwardCommandsHandler
{
    public const string NoWinners = "Name the winners: players by gamertag or teams by name, separated by commas.";

    private readonly DiscordCaller _caller;
    private readonly CommandLookups _lookups;
    private readonly SeasonAwardService _awards;
    private readonly UrlService _urls;

    public AwardCommandsHandler(DiscordCaller caller, CommandLookups lookups, SeasonAwardService awards, UrlService urls)
    {
        _caller = caller;
        _lookups = lookups;
        _awards = awards;
        _urls = urls;
    }

    private async Task<int?> Season(IDiscordInteractionContext context, string? season)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is null)
            return null;
        return await _lookups.SeasonFor(context, season, SeasonPurpose.Current, SeasonViewer.Staff);
    }

    private string EditorUrl(int seasonID) => _urls.Page($"seasonAwardsEdit/{seasonID}");

    /// <summary>The season's awards as staff see them, and what its leaders could be given.</summary>
    public async Task List(IDiscordInteractionContext context, string? season)
    {
        if (await Season(context, season) is not int id)
            return;
        var awards = await _awards.GetAsync(id);
        var suggestions = await _awards.SuggestAsync(id);
        var lines = awards.Select(a => $"{(a.IsPublished ? "" : "**Draft** · ")}**{a.Name}**{(a.GivenByStaff ? "" : " (archive)")}: {string.Join(", ", a.Winners.Select(w => w.Name))}").ToList();
        var embed = CommandReplies.Embed("Season awards", EditorUrl(id), CommandReplies.Lines(lines, "No awards yet."));
        if (suggestions.Count > 0)
            embed = embed.WithFields([new NetCord.Rest.EmbedFieldProperties
            {
                Name = "Suggested from the stats",
                Value = CommandReplies.FieldLines([.. suggestions.Select(s => $"**{s.Name}** ({s.Basis}): {string.Join(", ", s.Winners.Select(w => w.Name))}")], "None."),
            }]);
        await context.Reply(embed);
    }

    /// <summary>Gives an award as a draft. Each winner is a player's gamertag or a team's name (of the season); the value goes with each.</summary>
    public async Task Give(IDiscordInteractionContext context, string? season, string name, string winners, string? value)
    {
        if (await Season(context, season) is not int id)
            return;
        var request = new SeasonAwardRequestDto { Name = name };
        foreach (var token in winners.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (await _lookups.Player(token) is int userID)
            {
                request.Winners.Add(new SeasonAwardWinnerRequestDto { UserID = userID, Value = value });
            }
            else if (await _lookups.Team(token, SeasonViewer.Staff) is { } team && team.SeasonID == id)
            {
                request.Winners.Add(new SeasonAwardWinnerRequestDto { TeamID = team.TeamID, Value = value });
            }
            else
            {
                await context.Reply($"I found no single player or team of the season for {token}.");
                return;
            }
        }
        if (request.Winners.Count == 0)
        {
            await context.Reply(NoWinners);
            return;
        }
        await _awards.GiveAsync(id, request);
        await context.Reply($"The award {name.Trim()} is given, as a draft: /admin awards publish shows it. {EditorUrl(id)}");
    }

    public async Task Remove(IDiscordInteractionContext context, string? season, string name)
    {
        if (await Season(context, season) is not int id)
            return;
        await _awards.RemoveAsync(id, name);
        await context.Reply($"The award {name.Trim()} is removed.");
    }

    /// <summary>Publishes the draft named, or every draft when none is named.</summary>
    public async Task Publish(IDiscordInteractionContext context, string? season, string? name)
    {
        if (await Season(context, season) is not int id)
            return;
        var published = await _awards.PublishAsync(id, name is null ? null : [name]);
        await context.Reply(published.Count == 0 ? "No draft was left to publish." : $"Published: {string.Join(", ", published)}.");
    }

    /// <summary>Takes the published award named, or all of staff's, back to drafts.</summary>
    public async Task Withdraw(IDiscordInteractionContext context, string? season, string? name)
    {
        if (await Season(context, season) is not int id)
            return;
        var taken = await _awards.WithdrawAsync(id, name is null ? null : [name]);
        await context.Reply(taken.Count == 0 ? "No published award was left to take back." : $"Back to drafts: {string.Join(", ", taken)}.");
    }
}
