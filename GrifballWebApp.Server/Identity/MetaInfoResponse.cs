namespace GrifballWebApp.Server.Identity;

public record MetaInfoResponse
{
    public required bool IsSysAdmin { get; set; }
    public required bool IsPlayer { get; set; }
    public required bool IsCommissioner { get; set; }
    /// <summary>Writes the blog without being league staff: the Writer role.</summary>
    public required bool IsWriter { get; set; }
    public required string DisplayName { get; set; }
    public required int UserID { get; set; }
}
