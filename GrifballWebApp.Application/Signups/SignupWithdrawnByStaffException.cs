namespace GrifballWebApp.Application.Signups;

/// <summary>A player signing up for a season staff withdrew them from, choosing that they can't sign up again
/// (<see cref="Domain.League.SignupWithdrawal"/>): the site, Discord and the player's tools alike are told to ask a commissioner,
/// with the reason staff gave when they gave one.</summary>
public class SignupWithdrawnByStaffException(string? staffReason = null)
    : Exception(Reason)
{
    public const string Reason = "Staff withdrew your signup for this season and chose that you can't sign up again this season: ask a commissioner if that is a mistake.";

    /// <summary>What staff wrote, as they wrote it (shown to the player alone).</summary>
    public string? StaffReason { get; } = staffReason;

    /// <summary>The words for the site: the refusal with what staff wrote, as they wrote it (the exception's own <see cref="Exception.Message"/> is what logs hold, without it).</summary>
    public string ForSite() => StaffReason is null ? Reason : $"{Reason} Reason from staff: {StaffReason}";

    /// <summary>The same words for Discord: what staff wrote shown as plain text (<see cref="PlainText.ForDiscord"/>).</summary>
    public string ForDiscord() => StaffReason is null ? Reason : $"{Reason} Reason from staff: {PlainText.ForDiscord(StaffReason)}";
}
