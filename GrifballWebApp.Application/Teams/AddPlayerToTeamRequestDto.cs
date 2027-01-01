using Tapper;

namespace GrifballWebApp.Application.Teams;

[TranspilationSource]
public record AddPlayerToTeamRequestDto
{
    public int SeasonID { get; set; }
    public int CaptainID { get; set; }
    public int PersonID { get; set; }
    /// <summary>The pick is for the captain's turn (the board's Pick button): refused, a commissioner's too, once they aren't on deck. Left out: no.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? OnDeckOnly { get; set; }
}
