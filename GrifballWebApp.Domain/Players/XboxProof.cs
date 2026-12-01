namespace GrifballWebApp.Domain.Players;

/// <summary>How a person proved an Xbox account is theirs (<see cref="User.VerifyXbox"/>), weakest first.</summary>
public enum XboxProof
{
    /// <summary>A verified Xbox connection on their Discord account.</summary>
    DiscordConnection = 1,
    /// <summary>Signing in with the Xbox account itself.</summary>
    XboxSignIn = 2,
}
