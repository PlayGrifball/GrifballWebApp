namespace GrifballWebApp.Application.Signups;

/// <summary>What became of telling the player that staff changed their signup, for the reply to staff.</summary>
public enum PlayerNotice
{
    /// <summary>A private Discord message is queued with the change.</summary>
    Told,
    /// <summary>Nothing changed, so there is nothing to tell.</summary>
    NothingChanged,
    /// <summary>The player has no Discord linked.</summary>
    NoDiscordLinked,
    /// <summary>The season isn't announced yet, so the player can't know of it.</summary>
    SeasonNotAnnounced,
}

/// <summary>What staff are told about the message to the player.</summary>
public static class PlayerNotices
{
    public static string Say(PlayerNotice notice) => notice switch
    {
        PlayerNotice.Told => "A Discord message is on its way to them (it won't arrive if their private messages are closed).",
        PlayerNotice.NoDiscordLinked => "They have no Discord linked, so they were not told.",
        PlayerNotice.SeasonNotAnnounced => "They were not told: the season isn't announced yet.",
        _ => "",
    };

    /// <summary>
    /// What staff are told when adding a player back lifted a block that said they can't sign up again, and why they were blocked; nothing when there was none.
    /// The reason is staff's own words, shown as plain text in Discord (<paramref name="forDiscord"/>).
    /// </summary>
    public static string BlockLifted(SignupStatusDto block, bool forDiscord = false)
    {
        if (!block.CannotSignUpAgain)
            return "";
        var why = block.Reason is null ? "" : $" (reason: {(forDiscord ? PlainText.ForDiscord(block.Reason) : block.Reason)})";
        return $"They couldn't sign up again this season{why}; that is lifted.";
    }
}

/// <summary>A private Discord message to a player (outbox kind <see cref="Kind"/>): the text is made when staff change the signup, with no staff member's name.</summary>
public sealed record SignupNoticePayload(int UserID, string Content)
{
    public const string Kind = "signups.notice";

    /// <summary>The messages to one player for one season share a group: they arrive in the order they were queued (the last says what is true now).</summary>
    public static string GroupOf(int seasonID, int userID) => $"signups.notice:{seasonID}:{userID}";
}

/// <summary>What the text of a message to a player says, naming the season and what changed.</summary>
public static class SignupNoticeText
{
    public static string Added(string season) => $"A commissioner added you to the signups for {season}.";

    public static string Changed(string season, IReadOnlyList<string> what)
        => $"A commissioner changed your signup for {season}: {string.Join(", ", what)}.";

    public static string Withdrawn(string season, bool canSignUpAgain, string? reason = null)
    {
        var said = canSignUpAgain
            ? $"A commissioner withdrew your signup for {season}. You can sign up again while signups are open."
            : $"A commissioner withdrew your signup for {season}. You can't sign up again this season: ask a commissioner if that is a mistake.";
        // What staff wrote shows as plain text: no pings, no markdown
        return reason is null ? said : $"{said}\nReason from staff: {PlainText.ForDiscord(reason)}";
    }

    public static string Allowed(string season) => $"A commissioner lets you sign up for {season} again.";
}

/// <summary>Whom the Signups page lists as unable to sign up again (staff only).</summary>
public sealed class SignupWithdrawalDto
{
    public int UserID { get; set; }
    public string? PersonName { get; set; }
    /// <summary>When staff withdrew the signup.</summary>
    public DateTime Timestamp { get; set; }
    /// <summary>The reason staff gave, if they did: staff's to see, and the player's own.</summary>
    public string? Reason { get; set; }
}

/// <summary>Whether the signed-in player can sign up for a season, for the signup form to say so in place of the form.</summary>
public sealed class SignupStatusDto
{
    /// <summary>Staff withdrew their signup and chose that they can't sign up again this season.</summary>
    public bool CannotSignUpAgain { get; set; }
    /// <summary>The reason staff gave when they withdrew the player's signup, if they gave one: the player's own to see.</summary>
    public string? Reason { get; set; }
}

/// <summary>What the tools show staff of a player's signup: the signup (or the blank one to start from), and the block that says the player can't sign up again, if there is one.</summary>
public sealed class StaffPlayerSignupDto : SignupResponseDto
{
    /// <summary>Staff withdrew the player's signup and chose that they can't sign up again this season: adding them back lifts it.</summary>
    public bool CannotSignUpAgain { get; set; }
    /// <summary>The reason staff gave then, if they gave one.</summary>
    public string? BlockReason { get; set; }

    public static StaffPlayerSignupDto Of(SignupResponseDto signup, SignupStatusDto block) => new()
    {
        SeasonID = signup.SeasonID,
        UserID = signup.UserID,
        PersonName = signup.PersonName,
        Timestamp = signup.Timestamp,
        TeamName = signup.TeamName,
        WillCaptain = signup.WillCaptain,
        RequiresAssistanceDrafting = signup.RequiresAssistanceDrafting,
        Region = signup.Region,
        Timeslots = signup.Timeslots,
        CannotSignUpAgain = block.CannotSignUpAgain,
        BlockReason = block.Reason,
    };
}
