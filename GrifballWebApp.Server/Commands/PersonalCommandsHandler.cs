using DiscordInterface.Generated;
using DiscordInterfaces;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Availability;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Reschedule;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Server.Extensions;
using GrifballWebApp.Server.Matchmaking;
using GrifballWebApp.Server.Signups;
using InteractionCallback = NetCord.Rest.InteractionCallback;
using LabelProperties = NetCord.Rest.LabelProperties;
using ModalProperties = NetCord.Rest.ModalProperties;
using RadioGroupOptionProperties = NetCord.Rest.RadioGroupOptionProperties;
using RadioGroupProperties = NetCord.Rest.RadioGroupProperties;
using TextInputProperties = NetCord.Rest.TextInputProperties;
using TextInputStyle = NetCord.Rest.TextInputStyle;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// The caller's own things: /queue, /me, /signup, /availability and /reschedule request. Each needs what the site's
/// endpoint needs: an account (with the Verify Gamertag button when there is none) and the endpoint's role, then the shared
/// service's rules. Replies about the caller are ephemeral. /queue status and /availability show are open to everyone,
/// as on the site. Their NetCord modules only wrap their context and call these.
/// </summary>
public class PersonalCommandsHandler
{
    public const string NoSuchRegion = "I found no such region.";
    public const string RegionInput = "region";
    public const string ReasonInput = "reason";
    public const string NewTimeInput = "new_time";
    private const int ReasonMaxLength = 1000;
    private const int NewTimeMaxLength = 100;
    public const string NoReason = "Say why the match needs to move.";
    /// <summary>How long the request modal waits for the match's best time before it opens without it (Discord allows 3 seconds).</summary>
    private static readonly TimeSpan BestTimeWait = TimeSpan.FromMilliseconds(1500);
    private const int RadioGroupLimit = 10;

    private readonly DiscordCaller _caller;
    private readonly CommandLookups _lookups;
    private readonly QueueMembership _membership;
    private readonly IQueueRepository _queue;
    private readonly MatchmakingButtonHandler _queueButtons;
    private readonly RegionService _regions;
    private readonly UserGamertagClaimService _claims;
    private readonly SignupsService _signups;
    private readonly SeasonService _seasons;
    private readonly AvailabilityService _availability;
    private readonly RescheduleService _reschedules;
    private readonly UrlService _urls;
    private readonly SignupButtonHandler _signupModal;
    private readonly RescheduleSuggestions _suggestions;

    public PersonalCommandsHandler(DiscordCaller caller, CommandLookups lookups, QueueMembership membership, IQueueRepository queue,
        MatchmakingButtonHandler queueButtons, RegionService regions, UserGamertagClaimService claims, SignupsService signups, SeasonService seasons,
        AvailabilityService availability, RescheduleService reschedules, UrlService urls, SignupButtonHandler signupModal, RescheduleSuggestions suggestions)
    {
        _suggestions = suggestions;
        _caller = caller;
        _lookups = lookups;
        _membership = membership;
        _queue = queue;
        _queueButtons = queueButtons;
        _regions = regions;
        _claims = claims;
        _signups = signups;
        _seasons = seasons;
        _availability = availability;
        _reschedules = reschedules;
        _urls = urls;
        _signupModal = signupModal;
    }

    /// <summary>The queue's size, and the caller's place in it when they have an account.</summary>
    public async Task QueueStatus(IDiscordInteractionContext context)
    {
        await context.Defer(ephemeral: true);
        var player = await _queue.PlayerStateByDiscord((long)context.Interaction.User.Id);
        var count = player?.QueueCount ?? await _queue.Count();
        var you = player switch
        {
            null => "",
            { InMatch: true } => "\nYou are in a Late League match.",
            { InQueue: true } => "\nYou are in the queue.",
            _ => "\nYou are not in the queue.",
        };
        var lowPriority = player is { LowPriorityGames: > 0 and var games } ? $"\n{QueueMessages.LowPriority(games)}" : "";
        await context.Reply($"{count} {(count == 1 ? "player is" : "players are")} in the Late League queue.{you}{lowPriority}");
    }

    /// <summary>Joins the queue on <see cref="QueueMembership"/>'s rules, as the button and the site do.</summary>
    public async Task QueueJoin(IDiscordInteractionContext context)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } caller)
            return;
        var joined = await _membership.Join(caller.UserID);
        if (joined.Result is QueueJoinResult.Joined)
            _ = _queueButtons.RefreshQueueDisplay();
        await context.Reply(QueueMessages.For(joined));
    }

    /// <summary>Leaves the queue on <see cref="QueueMembership"/>'s rules, as the button and the site do.</summary>
    public async Task QueueLeave(IDiscordInteractionContext context)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } caller)
            return;
        var (result, _) = await _membership.Leave(caller.UserID);
        if (result is QueueLeaveResult.Left)
            _ = _queueButtons.RefreshQueueDisplay();
        await context.Reply(QueueMessages.For(result));
    }

    /// <summary>Sets the caller's region, by name or ID; "none" clears it. With none given, the region modal lets them pick.</summary>
    public async Task SetRegion(IDiscordInteractionContext context, string? region)
    {
        if (region is null)
        {
            await OpenRegionModal(context);
            return;
        }

        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } caller)
            return;
        int? regionID = null;
        if (!region.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            var regions = await _regions.List();
            regionID = regions.FirstOrDefault(x => x.RegionID.ToString() == region.Trim() || x.RegionName.Equals(region.Trim(), StringComparison.OrdinalIgnoreCase))?.RegionID;
            if (regionID is null)
            {
                await context.Reply($"{NoSuchRegion} {RegionsAre(regions)}");
                return;
            }
        }

        // The region was checked above, and the caller's account exists: it is set
        await _regions.Set(caller.UserID, regionID);
        await context.Reply(regionID is null ? "Your region is cleared." : "Your region is set.");
    }

    /// <summary>
    /// The region modal: one radio group of the regions and None, the caller's own picked. A radio group holds 10 options, so
    /// with more regions than fit it asks for the region option instead.
    /// </summary>
    private async Task OpenRegionModal(IDiscordInteractionContext context)
    {
        if (await _caller.RequireBeforeResponding(context, DiscordCaller.Roles.Anyone) is not { } caller)
            return;
        var regions = await _regions.List();
        if (regions.Count >= RadioGroupLimit)
        {
            await context.EphemeralResponse($"Give your region with the region option. {RegionsAre(regions)}");
            return;
        }

        var current = await _regions.Of(caller.UserID);
        var options = regions
            .Select(r => new RadioGroupOptionProperties(r.RegionName, r.RegionID.ToString()) { Default = r.RegionID == current })
            .Append(new RadioGroupOptionProperties("None", "none") { Default = current is null })
            .ToList();
        var modal = new ModalProperties(DiscordModalsContants.SetRegion, "Your region")
        {
            new LabelProperties("Where you play from", new RadioGroupProperties(RegionInput, options)),
        };
        await context.Interaction.SendResponseAsync(InteractionCallback.Modal(modal));
    }

    private static string RegionsAre(IEnumerable<RegionDto> regions) => $"The regions are {string.Join(", ", regions.Select(x => x.RegionName))}.";

    /// <summary>Sets the region picked in the region modal, as one typed is.</summary>
    public Task SaveRegion(IDiscordModalInteractionContext context)
        => SetRegion(context, ModalAnswers.Picked(context.Components, RegionInput) ?? "");

    /// <summary>Claims a past gamertag for a sysadmin to decide: refused as the site refuses it, when it can't be claimed.</summary>
    public async Task Claim(IDiscordInteractionContext context, string gamertag)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } caller)
            return;
        var preview = await _claims.Preview(caller.UserID, gamertag);
        if (preview.Refusal is { } refusal)
        {
            await context.Reply(refusal);
            return;
        }

        var claim = await _claims.Submit(caller.UserID, new SubmitGamertagClaimRequest { Gamertag = gamertag });
        var seasons = preview.Seasons.Count > 0 ? $" It covers {string.Join(", ", preview.Seasons.Select(x => x.SeasonName))}." : "";
        await context.Reply($"Your claim of {claim.Gamertag} is {claim.Status.ToLowerInvariant()}: a sysadmin decides it.{seasons}");
    }

    public async Task Claims(IDiscordInteractionContext context)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } caller)
            return;
        var claims = await _claims.ClaimsOf(caller.UserID);
        var lines = claims
            .Select(x => $"{x.Gamertag} · {x.Status}" + (x.RejectionReason is { } reason ? $" · {reason}" : ""))
            .ToList();
        await context.Reply(CommandReplies.Embed("Your gamertag claims", _urls.Profile(caller.UserID), CommandReplies.Lines(lines, "You have made no claims.")));
    }

    /// <summary>Linking a sign-in (Discord, Microsoft, ...) runs through the provider in a browser: a link to the profile page.</summary>
    public async Task Logins(IDiscordInteractionContext context)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } caller)
            return;
        await context.Reply(CommandReplies.Embed("Your sign-ins", _urls.Profile(caller.UserID), "Link or unlink sign-ins on your profile page."));
    }

    /// <summary>
    /// Signs the caller up for a season (by default the next to start), or changes their signup: what isn't given keeps its
    /// value, and the times they picked on the site are kept (the signup form is where they are set). The service's refusals
    /// (closed, too long a team name) are the reply, as on the site (DiscordInteractionPipeline). With nothing to change given,
    /// the signup modal opens instead, times and all.
    /// </summary>
    public async Task Signup(IDiscordInteractionContext context, string? season, string? teamName, bool? willCaptain, bool? needsDraftHelp)
    {
        if (teamName is null && willCaptain is null && needsDraftHelp is null)
        {
            await OpenSignupModal(context, season);
            return;
        }

        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.PlayerOrSysadmin) is not { } caller
            || await _lookups.SeasonFor(context, season, SeasonPurpose.Upcoming) is not int seasonID)
            return;
        var name = (await _seasons.GetSeasonName(seasonID))!;

        var existing = await _signups.GetSignup(seasonID, 0, caller.UserID);
        try
        {
            await _signups.UpsertSignup(new SignupRequestDto
            {
                SeasonID = seasonID,
                UserID = caller.UserID,
                TeamName = teamName ?? existing?.TeamName,
                WillCaptain = willCaptain ?? existing?.WillCaptain ?? false,
                RequiresAssistanceDrafting = needsDraftHelp ?? existing?.RequiresAssistanceDrafting ?? false,
                Timeslots = existing?.Timeslots ?? [],
                BuiltFromNoSignup = existing is null,
            });
        }
        catch (SignupWithdrawnByStaffException refused)
        {
            // What staff wrote is shown as plain text, not as the markdown it may hold
            await context.Reply(refused.ForDiscord());
            return;
        }

        var form = "the signup form".LinkMarkdown(_urls.SignupForm(seasonID));
        await context.Reply(existing is null
            ? $"You have signed up for {name}. Set the times you can play on {form}."
            : $"Your signup for {name} is changed. Your times are on {form}.");
    }

    /// <summary>The signup modal, the first response: nothing is deferred, so a refusal is a new ephemeral reply.</summary>
    private async Task OpenSignupModal(IDiscordInteractionContext context, string? season)
    {
        if (await _caller.RequireBeforeResponding(context, DiscordCaller.Roles.PlayerOrSysadmin) is not { } caller)
            return;
        if (await _lookups.Season(season, SeasonPurpose.Upcoming) is not int seasonID)
        {
            await context.EphemeralResponse(CommandLookups.NoSuchSeason);
            return;
        }
        await _signupModal.OpenModal(context, caller.UserID, seasonID);
    }

    /// <summary>The times a season's matches can be played (by default the next season's), in league time (US Eastern).</summary>
    public async Task AvailabilityShow(IDiscordInteractionContext context, string? season)
    {
        await context.Defer(ephemeral: false);
        if (await _lookups.SeasonFor(context, season, SeasonPurpose.Upcoming) is not int seasonID)
            return;
        var name = (await _seasons.GetSeasonName(seasonID))!;

        var timeslots = await _availability.GetSeasonAvailability(seasonID, CancellationToken.None);
        var lines = timeslots
            .OrderBy(x => x.DayOfWeek)
            .ThenBy(x => x.Time)
            .GroupBy(x => x.DayOfWeek)
            .Select(day => $"**{day.Key}**: {string.Join(", ", day.Select(x => x.Time.ToString("HH:mm")))}")
            .ToList();
        var description = CommandReplies.Lines(lines, "No times are set yet.", tail: $"\n\nTimes are league time (US Eastern). Pick yours on {"the signup form".LinkMarkdown(_urls.SignupForm(seasonID))}.");
        await context.Reply(CommandReplies.Embed($"{name} availability", _urls.Season(seasonID), description));
    }

    /// <summary>
    /// Asks to move a season match, as the site's request form does: the service decides who may (a player on either
    /// team, or a commissioner) and whether the match can be moved; its refusals are the reply (DiscordInteractionPipeline).
    /// With no reason given, the request modal asks for it, and for the time.
    /// </summary>
    public async Task RequestReschedule(IDiscordInteractionContext context, string match, string? reason, string? newTime)
    {
        if (reason is null)
        {
            await OpenRescheduleModal(context, match, newTime);
            return;
        }

        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } caller
            || await _lookups.SeasonMatchFor(context, match) is not int seasonMatchID)
            return;

        DateTime? when = null;
        if (!string.IsNullOrWhiteSpace(newTime))
        {
            if (!CommandLookups.TryParseUtc(newTime, out var parsed))
            {
                await context.Reply("I couldn't read that time. Use UTC like 2026-11-20 20:00, or pick it on " + "the request form".LinkMarkdown(_urls.RescheduleRequest(seasonMatchID)) + ".");
                return;
            }
            when = parsed;
        }

        await _reschedules.RequestRescheduleAsync(new RescheduleRequestDto { SeasonMatchID = seasonMatchID, NewScheduledTime = when, Reason = reason }, caller.UserID);

        await context.Reply($"Your reschedule request is in{(when is { } w ? $", for {w.DiscordTimeEmbed()}" : "")}. A commissioner will decide it.");
    }

    /// <summary>
    /// The request modal, the first response: the match is looked up first and travels as its ID. Its time starts as the one typed,
    /// else the match's best time (<see cref="RescheduleSuggestions.BestTime"/>, if found in <see cref="BestTimeWait"/>), for the player to keep,
    /// change or clear.
    /// </summary>
    private async Task OpenRescheduleModal(IDiscordInteractionContext context, string match, string? newTime)
    {
        if (await _caller.RequireBeforeResponding(context, DiscordCaller.Roles.Anyone) is null
            || await _lookups.SeasonMatchBeforeResponding(context, match) is not int seasonMatchID)
            return;
        using var soon = new CancellationTokenSource(BestTimeWait);
        var time = newTime ?? await _suggestions.BestTime(seasonMatchID, soon.Token);
        var modal = new ModalProperties(DiscordModalsContants.RescheduleRequestWithParams(seasonMatchID), "Reschedule request")
        {
            new LabelProperties("Why it needs to move", new TextInputProperties(ReasonInput, TextInputStyle.Paragraph)
            {
                Required = true,
                MaxLength = ReasonMaxLength,
            }),
            new LabelProperties("New time in UTC (clear it for none)", new TextInputProperties(NewTimeInput, TextInputStyle.Short)
            {
                Required = false,
                MaxLength = NewTimeMaxLength,
                Value = time?[..Math.Min(time.Length, NewTimeMaxLength)],
            }),
        };
        await context.Interaction.SendResponseAsync(InteractionCallback.Modal(modal));
    }

    /// <summary>The request modal's answers, asked as the command asks them; a blank reason (spaces) is asked for again.</summary>
    public async Task SaveRescheduleRequest(IDiscordModalInteractionContext context, int seasonMatchID)
    {
        if (ModalAnswers.Text(context.Components, ReasonInput) is not { } reason)
        {
            await context.EphemeralResponse(NoReason);
            return;
        }
        await RequestReschedule(context, CommandLookups.ChoiceValue(seasonMatchID), reason, ModalAnswers.Text(context.Components, NewTimeInput));
    }
}
