namespace GrifballWebApp.Application.Signups;

/// <summary>A player without a gamertag signing up for a season: matches are played on Halo, and the gamertag is the name
/// the site shows them by.</summary>
public class SignupNeedsGamertagException : Exception
{
    public const string Reason = "Your gamertag has to be set before signing up: prove it on the site's Verify page, or with /verify on Discord";

    public SignupNeedsGamertagException() : base(Reason) { }
}
