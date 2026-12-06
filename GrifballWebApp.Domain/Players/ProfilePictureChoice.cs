namespace GrifballWebApp.Domain.Players;

/// <summary>Which image stands for a user on the site: their Spartan (headshot or full body), Halo emblem or gamer picture; the others are the fallback when it is not stored.</summary>
public enum ProfilePictureChoice
{
    /// <summary>The Halo emblem.</summary>
    Emblem = 0,
    GamerPicture = 1,
    /// <summary>The headshot of the Spartan rendered for the user (the new default); the emblem, then the gamer picture, when none is rendered yet.</summary>
    Spartan = 2,
    /// <summary>The whole of the rendered Spartan, in the neutral pose; its headshot when that isn't rendered.</summary>
    NeutralBody = 3,
    /// <summary>The whole of the rendered Spartan in the pose it has equipped in game; in the neutral pose when it has none rendered.</summary>
    StanceBody = 4,
}
