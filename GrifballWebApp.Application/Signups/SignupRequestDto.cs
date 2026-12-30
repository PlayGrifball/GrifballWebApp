namespace GrifballWebApp.Application.Signups;

public class SignupRequestDto
{
    public int SeasonID { get; set; }
    public int UserID { get; set; }
    public string? TeamName { get; set; }
    public bool WillCaptain { get; set; }
    public bool RequiresAssistanceDrafting { get; set; }
    public TimeslotDto[] Timeslots { get; set; } = [];
    /// <summary>Built from there being no signup (the Discord button, /signup with some options): it never overwrites one that is there by the time it saves, which staff or the form may have just made.</summary>
    public bool BuiltFromNoSignup { get; set; }
}
