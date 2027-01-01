using DiscordInterface.Generated;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Infrastructure.Discord;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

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

    /// <summary>
    /// The caller's vote on an award. <paramref name="candidate"/> is looked up among the award's own options (what /vote show lists): the name
    /// typed, or what the autocomplete gives ("user:12" for a player award, "team:3" for a team award; a player's "id:12" too). Never in another
    /// season's teams, and never a player's ID read as a team's. The reply names the choice.
    /// </summary>
    public async Task Cast(IDiscordInteractionContext context, string? season, string award, string candidate)
    {
        if (await Start(context, season) is not var (user, seasonID))
            return;
        var mine = await _voting.GetMineAsync(seasonID, user.UserID);
        var open = mine.Awards.Find(a => string.Equals(a.Name, award.Trim(), StringComparison.OrdinalIgnoreCase));
        if (open is null)
        {
            var leftOff = mine.LeftOff.Find(a => string.Equals(a, award.Trim(), StringComparison.OrdinalIgnoreCase));
            await context.Reply(leftOff is not null ? SeasonAwardVotingService.LeftOffBallot(leftOff) : $"There is no award called {award.Trim()} open to vote on: /vote show lists them.");
            return;
        }
        if (Choice(open, candidate) is not { } option)
        {
            await context.Reply(open.Candidates is AwardCandidates.Player ? PlayerCommandsHandler.NoSuchPlayer : "I found no single team for that: pick one of the list, or type the team's name.");
            return;
        }
        var request = new CastAwardVoteRequestDto { Award = open.Name, UserID = open.Candidates is AwardCandidates.Player ? option.UserID : null, TeamID = open.Candidates is AwardCandidates.Team ? option.TeamID : null };
        await _voting.CastAsync(seasonID, user.UserID, request);
        await context.Reply($"Your vote for {open.Name} is in: {option.Name}. You can change it until voting closes.");
    }

    /// <summary>The option of the award the typed or picked <paramref name="candidate"/> means: a picked one by its ID, a typed one by its exact name, else the only one it is part of.</summary>
    public static AwardCandidateDto? Choice(MyAwardBallotDto award, string candidate)
    {
        var text = candidate.Trim();
        var player = award.Candidates is AwardCandidates.Player;
        var picked = player ? PickedID(text, "user:") ?? PickedID(text, CommandLookups.ChoicePrefix) : PickedID(text, "team:");
        if (picked is int id)
            return award.Options.Find(o => player ? o.UserID == id : o.UserID is null && o.TeamID == id);
        if (text.StartsWith(CommandLookups.ChoicePrefix, StringComparison.Ordinal) || text.StartsWith("user:", StringComparison.Ordinal) || text.StartsWith("team:", StringComparison.Ordinal))
            return null;
        var exact = award.Options.FindAll(o => string.Equals(o.Name, text, StringComparison.OrdinalIgnoreCase));
        if (exact.Count == 1)
            return exact[0];
        var part = award.Options.FindAll(o => o.Name.Contains(text, StringComparison.OrdinalIgnoreCase));
        return exact.Count == 0 && part.Count == 1 ? part[0] : null;
    }

    private static int? PickedID(string text, string prefix) => text.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(text[prefix.Length..], out var id) ? id : null;
}

/// <summary>
/// The choices of /vote cast's candidate option: the players (or teams) the award picked takes, for the caller's own ballot, filtered by what is typed.
/// </summary>
public class AwardCandidateAutocomplete(SeasonAwardVotingService voting, CommandLookups lookups, DiscordCaller caller) : IAutocompleteProvider<AutocompleteInteractionContext>
{
    private const int MostChoices = 25;

    public async ValueTask<IEnumerable<ApplicationCommandOptionChoiceProperties>?> GetChoicesAsync(ApplicationCommandInteractionDataOption option,
        AutocompleteInteractionContext context)
        => await Choices(context.User.Id, Find(context.Interaction.Data.Options, "award")?.Value, Find(context.Interaction.Data.Options, "season")?.Value, option.Value);

    /// <summary>The choices of <paramref name="award"/> on the ballot of the Discord user's season, those with <paramref name="typed"/> in their name; none for no award, account or season.</summary>
    public async Task<List<ApplicationCommandOptionChoiceProperties>> Choices(ulong discordUserID, string? award, string? season, string? typed)
    {
        if (award is null || (await caller.AsToolCaller(discordUserID)).UserID is not int userID || await lookups.Season(season) is not int seasonID)
            return [];
        var ballot = (await voting.GetMineAsync(seasonID, userID)).Awards.Find(a => string.Equals(a.Name, award.Trim(), StringComparison.OrdinalIgnoreCase));
        if (ballot is null)
            return [];
        var text = (typed ?? "").Trim();
        return ballot.Options.Where(o => text.Length == 0 || o.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).Take(MostChoices)
            .Select(o => new ApplicationCommandOptionChoiceProperties(CommandLookups.ChoiceName(o.TeamName is null || ballot.Candidates is AwardCandidates.Team ? o.Name : $"{o.Name} ({o.TeamName})"),
                ballot.Candidates is AwardCandidates.Player ? $"user:{o.UserID}" : $"team:{o.TeamID}")).ToList();
    }

    private static ApplicationCommandInteractionDataOption? Find(IEnumerable<ApplicationCommandInteractionDataOption> options, string name)
        => options.Select(o => o.Name == name ? o : Find(o.Options ?? [], name)).FirstOrDefault(o => o is not null);
}
