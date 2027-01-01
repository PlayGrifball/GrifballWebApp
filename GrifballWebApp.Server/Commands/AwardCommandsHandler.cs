using DiscordInterface.Generated;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Extensions;
using DiscordInterfaces;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Domain.League;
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
    private readonly SeasonAwardVotingService _voting;
    private readonly TimeProvider _time;
    private readonly UrlService _urls;

    public AwardCommandsHandler(DiscordCaller caller, CommandLookups lookups, SeasonAwardService awards, SeasonAwardVotingService voting, UrlService urls, TimeProvider? time = null)
    {
        _caller = caller;
        _lookups = lookups;
        _awards = awards;
        _voting = voting;
        _time = time ?? TimeProvider.System;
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
        var voting = await _voting.GetAsync(id);
        var head = VotingState(voting);
        var embed = CommandReplies.Embed("Season awards", EditorUrl(id), CommandReplies.Lines(lines, "No awards yet.", head: head is null ? "" : head + "\n\n"));
        if (suggestions.Count > 0)
            embed = embed.WithFields([new NetCord.Rest.EmbedFieldProperties
            {
                Name = "Suggested from the stats",
                Value = CommandReplies.FieldLines([.. suggestions.Select(s => $"**{s.Name}** ({s.Basis}): {string.Join(", ", s.Winners.Select(w => w.Name))}")], "None."),
            }]);
        await context.Reply(embed);
    }

    /// <summary>Where the voting is, for staff: the awards on the ballot and when it closes (no count is ever shown); null when nothing is set up.</summary>
    private static string? VotingState(AwardVotingDto voting)
    {
        if (voting.Awards.Count == 0)
            return null;
        var names = string.Join(", ", voting.Awards.Where(a => !voting.LeftOff.Contains(a.Name)).Select(a => $"{a.Name} ({(a.Candidates is AwardCandidates.Player ? "player" : "team")})"));
        var leftOff = voting.LeftOff.Count == 0 ? "" : " " + SeasonAwardVotingService.LeftOffNote(voting.LeftOff);
        return voting.Stage switch
        {
            AwardVotingStage.NotOpened => $"**Voting** not open yet: {names}.",
            AwardVotingStage.Open => $"**Voting** is open until {voting.ClosesAt!.Value.DiscordTimeEmbed()}: {names}.{leftOff}",
            _ => $"**Voting** is closed: {names}.",
        };
    }

    /// <summary>Gives an award as a draft. Each winner is a player's gamertag or a team's name (of the season); the value goes with each.</summary>
    public async Task Give(IDiscordInteractionContext context, string? season, string name, string winners, string? value)
    {
        if (await Season(context, season) is not int id)
            return;
        var request = new SeasonAwardRequestDto { Name = name };
        foreach (var token in winners.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            // The season's own team of that exact name first, then a player, then a team the name is part of: a team called Blue is not a player whose gamertag has "blue" in it
            if (await _lookups.TeamOfSeason(id, token, exact: true) is int exactTeam)
            {
                request.Winners.Add(new SeasonAwardWinnerRequestDto { TeamID = exactTeam, Value = value });
            }
            else if (await _lookups.Player(token) is int userID)
            {
                request.Winners.Add(new SeasonAwardWinnerRequestDto { UserID = userID, Value = value });
            }
            else if (await _lookups.TeamOfSeason(id, token) is int team)
            {
                request.Winners.Add(new SeasonAwardWinnerRequestDto { TeamID = team, Value = value });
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
        // Who it went to, as listed: staff see it before they publish
        var given = (await _awards.GetAsync(id)).Find(a => a.GivenByStaff && string.Equals(a.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        await context.Reply($"The award {name.Trim()} is given, as a draft. Winners: {string.Join(", ", given?.Winners.Select(w => w.Name) ?? [])}. /admin awards publish shows it. {EditorUrl(id)}");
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

    /// <summary>Puts an award to the season's players' vote, before voting opens: who can win it, a player or a team.</summary>
    public async Task BallotAdd(IDiscordInteractionContext context, string? season, string name, string winner)
    {
        if (await Season(context, season) is not int id)
            return;
        if (!Enum.TryParse<AwardCandidates>(winner.Trim(), ignoreCase: true, out var kind))
        {
            await context.Reply("Say who can win it: Player or Team.");
            return;
        }
        await _voting.SetUpAsync(id, new SetUpAwardVoteRequestDto { Name = name, Candidates = kind });
        await context.Reply($"The award {name.Trim()} is on the ballot: /admin awards open opens the voting. {EditorUrl(id)}");
    }

    public async Task BallotRemove(IDiscordInteractionContext context, string? season, string name)
    {
        if (await Season(context, season) is not int id)
            return;
        await _voting.RemoveAsync(id, name);
        await context.Reply($"The award {name.Trim()} is off the ballot.");
    }

    /// <summary><paramref name="hours"/> from now, and a minute: a reopened vote asked to run exactly a day still has a whole day when the season checks.</summary>
    private DateTime ClosingIn(int hours) => _time.GetUtcNow().UtcDateTime.AddHours(hours).AddMinutes(1);

    /// <summary>Opens the voting until <paramref name="hours"/> from now (the events channel hears of it).</summary>
    public async Task Open(IDiscordInteractionContext context, string? season, int hours)
    {
        if (await Season(context, season) is not int id)
            return;
        await _voting.OpenAsync(id, _time.GetUtcNow().UtcDateTime.AddHours(hours));
        await context.Reply($"Voting is open for {hours} hours. /admin awards close counts it early.");
    }

    /// <summary>Moves the closing time of open voting to <paramref name="hours"/> from now.</summary>
    public async Task Closing(IDiscordInteractionContext context, string? season, int hours)
    {
        if (await Season(context, season) is not int id)
            return;
        await _voting.ChangeCloseAsync(id, ClosingIn(hours));
        await context.Reply($"Voting now closes in {hours} hours.");
    }

    /// <summary>Opens closed voting again until <paramref name="hours"/> from now, keeping the votes. Announced winners are warned of first, unless <paramref name="confirm"/>.</summary>
    public async Task Reopen(IDiscordInteractionContext context, string? season, int hours, bool confirm = false)
    {
        if (await Season(context, season) is not int id)
            return;
        var announced = (await _voting.GetAsync(id)).AnnouncedWinners;
        if (!confirm && announced.Count > 0)
        {
            await context.Reply($"{SeasonAwardVotingService.AnnouncedWarning(announced)} Run the command again with confirm set to True to reopen the vote.");
            return;
        }
        await _voting.ReopenAsync(id, ClosingIn(hours), confirm);
        var leftOff = SeasonAwardVotingService.LeftOffNote((await _voting.GetAsync(id)).LeftOff);
        await context.Reply($"Voting is open again for {hours} hours. The votes cast are kept. {leftOff}".TrimEnd());
    }

    /// <summary>Closes open voting now and counts it: the winners are drafts for /admin awards publish. No count is shown.</summary>
    public async Task Close(IDiscordInteractionContext context, string? season, bool confirm = false)
    {
        if (await Season(context, season) is not int id)
            return;
        if (!confirm)
        {
            var state = await _voting.GetAsync(id);
            await context.Reply(state is { IsReopened: true, Stage: AwardVotingStage.Open }
                ? SeasonAwardVotingService.ReopenedRunsItsTime
                : "The votes are counted now and the winners become drafts. You can reopen the vote later. Run the command again with confirm set to True to close it.");
            return;
        }
        await _voting.CloseAsync(id);
        await context.Reply("Voting is closed and counted: the winners are drafts, /admin awards publish shows them.");
    }
}
