using DiscordInterface.Generated;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Infrastructure.Discord;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// /vote: a season's players voting on its awards (<see cref="SeasonAwardVotingService"/>, the site's voting page). Anyone with a verified
/// account may ask; only a player on a team's roster of the season votes, which the season checks. Every reply is ephemeral:
/// nobody sees anyone's vote, nor a count.
/// </summary>
public class VoteCommandsHandler
{
    public const string NoOpenVoting = "No awards are open to vote on in that season.";

    private readonly DiscordCaller _caller;
    private readonly CommandLookups _lookups;
    private readonly SeasonAwardVotingService _voting;
    private readonly UrlService _urls;

    public VoteCommandsHandler(DiscordCaller caller, CommandLookups lookups, SeasonAwardVotingService voting, UrlService urls)
    {
        _caller = caller;
        _lookups = lookups;
        _voting = voting;
        _urls = urls;
    }

    private async Task<(CallerUser User, int SeasonID)?> Start(IDiscordInteractionContext context, string? season)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } user
            || await _lookups.SeasonFor(context, season, SeasonPurpose.Current, SeasonViewer.Public) is not int seasonID)
            return null;
        return (user, seasonID);
    }

    /// <summary>The awards open to the caller's vote, with their own choices.</summary>
    public async Task Show(IDiscordInteractionContext context, string? season)
    {
        if (await Start(context, season) is not var (user, seasonID))
            return;
        var mine = await _voting.GetMineAsync(seasonID, user.UserID);
        if (mine.Stage is not AwardVotingStage.Open)
        {
            await context.Reply(NoOpenVoting);
            return;
        }
        var lines = mine.Awards.Select(a => $"**{a.Name}** ({(a.Candidates is AwardCandidates.Player ? "a player" : "a team")}): " + (Chosen(a) ?? "not voted yet")).ToList();
        var head = $"Voting closes {mine.ClosesAt!.Value.DiscordTimeEmbed()}." + (mine.CanVote ? "" : " Only the season's players, those on a team's roster, vote.");
        await context.Reply(CommandReplies.Embed("Vote on the awards", _urls.Page($"season/{seasonID}/vote"), CommandReplies.Lines(lines, NoOpenVoting, head: head + "\n\n")));
    }

    /// <summary>Who the voter chose, by name; null when they have not voted.</summary>
    private static string? Chosen(MyAwardBallotDto award)
    {
        if (award.MyUserID is int user)
            return award.Options.Find(o => o.UserID == user)?.Name;
        return award.MyTeamID is int team ? award.Options.Find(o => o.UserID is null && o.TeamID == team)?.Name : null;
    }

    /// <summary>The caller's vote on an award: <paramref name="candidate"/> is a player's gamertag, or a team's name for a team's award.</summary>
    public async Task Cast(IDiscordInteractionContext context, string? season, string award, string candidate)
    {
        if (await Start(context, season) is not var (user, seasonID))
            return;
        var open = (await _voting.GetMineAsync(seasonID, user.UserID)).Awards.Find(a => string.Equals(a.Name, award.Trim(), StringComparison.OrdinalIgnoreCase));
        if (open is null)
        {
            await context.Reply($"There is no award called {award.Trim()} open to vote on: /vote show lists them.");
            return;
        }
        var request = new CastAwardVoteRequestDto { Award = open.Name };
        if (open.Candidates is AwardCandidates.Player)
        {
            if (await _lookups.Player(candidate) is not int player)
            {
                await context.Reply(PlayerCommandsHandler.NoSuchPlayer);
                return;
            }
            request.UserID = player;
        }
        else if (await _lookups.Team(candidate) is { } team && team.SeasonID == seasonID)
        {
            request.TeamID = team.TeamID;
        }
        else
        {
            await context.Reply("I found no single team for that: type the team's name.");
            return;
        }
        await _voting.CastAsync(seasonID, user.UserID, request);
        await context.Reply($"Your vote for {open.Name} is in. You can change it until voting closes.");
    }
}
