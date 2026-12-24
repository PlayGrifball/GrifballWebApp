namespace GrifballWebApp.Application.Spartan;

/// <summary>The pictures rendered Spartans share, as they are kept.</summary>
public interface ISpartanPictures
{
    /// <summary>The picture; null when there is none (any more).</summary>
    Task<SpartanModelPicture?> GetAsync(string id, CancellationToken ct);
}
