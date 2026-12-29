using System.Text.Json.Serialization;

namespace GrifballWebApp.Application.Signups;

public class SignupResponseDto
{
    public int SeasonID { get; set; }
    public int UserID { get; set; }
    public string? PersonName { get; set; }
    public DateTime Timestamp { get; set; }
    public string? TeamName { get; set; }
    public bool WillCaptain { get; set; }
    public bool RequiresAssistanceDrafting { get; set; }
    /// <summary>Where the player plays from.</summary>
    public string? Region { get; set; }
    public TimeslotDto[] Timeslots { get; set; } = [];
}

public class TimeslotDto
{
    public int OptionID { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly Time { get; set; }
    public bool IsChecked { get; set; }
    /// <summary>Staff's form only: a time the player's signup keeps that the season no longer offers (it stays unless staff untick it).</summary>
    public bool? NoLongerOffered { get; set; }
}
