using GrifballWebApp.Application.Tools;
using DiscordInterface.Generated;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Application.SeasonMatchPage;
using GrifballWebApp.Application.Seasons;
using NetCord.Rest;
using DiscordInterfaces;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Server.Extensions;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// /match: a season match's page and a Halo game's details, open to everyone as they are on the site.
/// <see cref="MatchCommands"/> is the NetCord module; it only wraps its context and calls these.
/// </summary>
public class MatchCommandsHandler
{
    public const string NoSuchMatch = CommandLookups.NoSuchMatch;
    public const string NoSuchGame = "I found no such game. Give its Halo match ID.";
    public const string BackToSeasonStartInput = "back_to_season_start";

    private readonly CommandLookups _lookups;
    private readonly SeasonMatchService _seasonMatches;
    private readonly MatchDetailsService _matchDetails;
    private readonly UrlService _urls;
    private readonly DiscordCaller _caller;
    private readonly PullToolsFor _pulls;

    public MatchCommandsHandler(CommandLookups lookups, SeasonMatchService seasonMatches, MatchDetailsService matchDetails, UrlService urls,
        DiscordCaller caller, PullToolsFor pulls)
    {
        _lookups = lookups;
        _seasonMatches = seasonMatches;
        _matchDetails = matchDetails;
        _urls = urls;
        _caller = caller;
        _pulls = pulls;
    }

    /// <summary>
    /// Queues the pull of a season match's players' recent games from Halo, as the match page's button does: the agents'
    /// pull_season_match_games, as the caller (players and staff).
    /// </summary>
    public async Task Pull(IDiscordInteractionContext context, string match, bool? backToSeasonStart)
    {
        if (backToSeasonStart is not { } backToStart)
        {
            await OpenPullModal(context, match);
            return;
        }
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, GrifTools.RolesByName["pull_season_match_games"]) is not { } caller)
            return;
        if (await _lookups.SeasonMatchFor(context, match) is not int id)
            return;
        // The caller check and the lookup refuse first, as the tool would: it has nothing left to refuse
        var status = await _pulls.As(caller).PullSeasonMatchGames(id, backToStart);
        await context.Reply($"The pull of this match's players' games {PullReplies.State(status)}. The match page shows the games it finds: {_urls.SeasonMatch(id)}");
    }

    /// <summary>
    /// The pull modal, asking how far back: the match is looked up first (a team name may hold the custom ID's separator),
    /// and travels as its ID.
    /// </summary>
    private async Task OpenPullModal(IDiscordInteractionContext context, string match)
    {
        if (await _caller.RequireBeforeResponding(context, GrifTools.RolesByName["pull_season_match_games"]) is null)
            return;
        if (await _lookups.SeasonMatch(match) is not int id)
        {
            await context.EphemeralResponse(NoSuchMatch);
            return;
        }
        var modal = new ModalProperties(DiscordModalsContants.MatchPullWithParams(id), "Pull the match's games")
        {
            new LabelProperties("Back to the season's start", new CheckboxProperties(BackToSeasonStartInput)),
        };
        await context.Interaction.SendResponseAsync(InteractionCallback.Modal(modal));
    }

    /// <summary>The pull modal's answer, pulled as the command pulls.</summary>
    public Task SavePull(IDiscordModalInteractionContext context, int matchID)
        => Pull(context, CommandLookups.ChoicePrefix + matchID, ModalAnswers.Checked(context.Components, BackToSeasonStartInput));

    public async Task Info(IDiscordInteractionContext context, string match)
    {
        await context.Defer(ephemeral: false);
        if (await _lookups.SeasonMatchFor(context, match) is not int id)
            return;
        var page = (await _seasonMatches.GetSeasonMatchPage(id))!;

        var home = page.HomeTeamName ?? MissingSide(page, page.HomeTeamResult);
        var away = page.AwayTeamName ?? MissingSide(page, page.AwayTeamResult);
        var embed = CommandReplies.Embed($"{home} vs {away}", _urls.SeasonMatch(id));
        var games = page.ReportedGames
            .OrderBy(x => x.MatchNumber)
            .Select(x => $"Game {x.MatchNumber}: {x.HomeScore?.ToString() ?? "-"}-{x.AwayScore?.ToString() ?? "-"}"
                + (x.Map is { } map ? $" · {map}" : "")
                + (x.MatchID is { } matchID ? $" · {"details".LinkMarkdown(_urls.Match(matchID))}" : ""))
            .ToList();
        embed.Fields =
        [
            new EmbedFieldProperties().WithName("Season").WithValue(page.SeasonName.LinkMarkdown(_urls.Season(page.SeasonID))).WithInline(true),
            new EmbedFieldProperties().WithName("When").WithValue(page.ScheduledTime?.DiscordTimeEmbed() ?? "Not scheduled").WithInline(true),
            new EmbedFieldProperties().WithName("Best of").WithValue(page.BestOf.ToString()).WithInline(true),
            new EmbedFieldProperties().WithName("Result")
                .WithValue(ResultText(page, home, away))
                .WithInline(false),
            new EmbedFieldProperties().WithName("Games").WithValue(CommandReplies.FieldLines(games, "None reported yet.")).WithInline(false),
        ];
        await context.Reply(embed);
    }

    /// <summary>What a side of the match without a team is called.</summary>
    private static string MissingSide(SeasonMatchPageDto page, SeasonMatchResultDto result)
        => MissingTeam.Name(page.IsImported, result is SeasonMatchResultDto.Bye ? SeasonMatchResult.Bye : null);

    /// <summary>The match's result in words: a BYE's winner, each side's score (its result, without one), or that it is still
    /// to be played; an imported match nobody decided shows its score if it has one, else says none was recorded.</summary>
    internal static string ResultText(SeasonMatchPageDto page, string home, string away)
    {
        if (page.DecidedBy is SeasonMatchDecisionDto.Bye)
        {
            if (page.HomeTeamResult is SeasonMatchResultDto.Bye && page.AwayTeamResult is SeasonMatchResultDto.Bye)
                return MissingTeam.Bye;
            // Only a side that won advanced: a BYE facing a team still to come decides nothing yet
            if (page.HomeTeamResult is SeasonMatchResultDto.Won)
                return $"{home} advanced with a BYE";
            return page.AwayTeamResult is SeasonMatchResultDto.Won ? $"{away} advanced with a BYE" : "To be played";
        }
        var hasScore = page.HomeTeamScore is not null || page.AwayTeamScore is not null;
        if (page.DecidedBy is null && page.IsImported && !hasScore)
            return "No result recorded";
        if (page.DecidedBy is null && !page.IsImported && (page.HomeTeamResult is SeasonMatchResultDto.TBD || page.AwayTeamResult is SeasonMatchResultDto.TBD))
            return "To be played";
        return $"{home} {page.HomeTeamScore?.ToString() ?? page.HomeTeamResult.ToString()} - {page.AwayTeamScore?.ToString() ?? page.AwayTeamResult.ToString()} {away}";
    }

    public async Task Game(IDiscordInteractionContext context, string matchID)
    {
        await context.Defer(ephemeral: false);
        if (!Guid.TryParse(matchID.Trim(), out var id) || await _matchDetails.GetAsync(id) is not { } details)
        {
            await context.Reply(NoSuchGame);
            return;
        }

        var embed = CommandReplies.Embed(details.SeasonMatch is { } sm ? $"{sm.SeasonName}: game {sm.GameNumber} of {sm.BestOf}" : "Halo Infinite match", _urls.Match(id));
        embed.Fields =
        [
            new EmbedFieldProperties().WithName("Played").WithValue(details.StartTime?.DiscordTimeEmbed() ?? "Unknown").WithInline(true),
            new EmbedFieldProperties().WithName("Duration").WithValue(details.Duration.ToString(@"m\:ss")).WithInline(true),
            .. details.Teams.Select(team => new EmbedFieldProperties()
                .WithName($"{team.SeasonTeamName ?? $"Team {team.TeamID}"}: {team.Score} ({team.Outcome})")
                .WithValue(CommandReplies.FieldLines(team.Players
                    .OrderBy(p => p.Rank)
                    .Select(p => $"{p.Gamertag} · {p.Goals ?? 0} goals · {p.Kills}/{p.Deaths}/{p.Assists}")
                    .ToList(), "No players."))
                .WithInline(false)),
        ];
        await context.Reply(embed);
    }
}
