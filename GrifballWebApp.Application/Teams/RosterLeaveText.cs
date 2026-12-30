using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Application.Teams;

/// <summary>Why a player left a team, in words (<see cref="RosterLeave"/>): the same wherever it is shown, to everyone.</summary>
public static class RosterLeaveText
{
    public static string Of(RosterLeave why) => why switch
    {
        RosterLeave.Traded => "traded",
        RosterLeave.QuitSeasonEarly => "quit the season early",
        RosterLeave.Banned => "banned",
        _ => "removed by staff",
    };
}
