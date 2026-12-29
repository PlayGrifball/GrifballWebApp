using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Application.Profile;

public class ProfileStatsDto
{
    public required int UserID { get; set; }
    /// <summary>Their Xbox account (XUID), when they have one.</summary>
    public long? XboxUserID { get; set; }
    public string? Gamertag { get; set; }
    public string? DisplayName { get; set; }
    public bool IsDummyUser { get; set; }
    public int? RegionID { get; set; }
    public string? RegionName { get; set; }
    /// <summary>Which Xbox image the user chose to show for them.</summary>
    public ProfilePictureChoice ProfilePicture { get; set; }
    /// <summary>Gamertags the user's Xbox account had before (its renames), latest first.</summary>
    public List<string> PastGamertags { get; set; } = [];
    public List<PlayerChampionshipDto> Championships { get; set; } = [];
    /// <summary>The season awards they won (the archive's, and the ones staff gave once published), latest season first.</summary>
    public List<PlayerAwardDto> Awards { get; set; } = [];
    public List<GameCareerSummaryDto> CareerByGame { get; set; } = [];
    public GameCareerSummaryDto? OverallCareer { get; set; }
    public List<PlayerSeasonStatDetailDto> Seasons { get; set; } = [];
    /// <summary>Late League (matchmaking): a line per matchmaking season, and one for the queue's games outside any.</summary>
    public List<GrifballWebApp.Application.LateLeague.MatchmakingPlayerStatDto> LateLeague { get; set; } = [];
    /// <summary>The stat strip at the top of the profile: MMR, K/D and bomb scores.</summary>
    public ServiceRecordDto? ServiceRecord { get; set; }
}

public class PlayerChampionshipDto
{
    public int PlayerChampionshipID { get; set; }
    public required GrifballWebApp.Application.Seasons.SeasonInfoDto Season { get; set; }
    /// <summary>The game the title was won on, which can differ from the season's; null when the record names none.</summary>
    public int? GameVersionID { get; set; }
    public string? GameVersionName { get; set; }
    public string? GameVersionSlug { get; set; }
    public required string Tier { get; set; }
    public int TeamID { get; set; }
    public required string TeamName { get; set; }
    public bool IsCaptain { get; set; }
    public required string GamertagUsed { get; set; }
}

/// <summary>A season's award a player won, for their profile.</summary>
public class PlayerAwardDto
{
    public int SeasonAwardID { get; set; }
    public required GrifballWebApp.Application.Seasons.SeasonInfoDto Season { get; set; }
    public required string Name { get; set; }
    /// <summary>What the award is worth, when it says: a record's value, a ranked list's place.</summary>
    public string? Value { get; set; }
    /// <summary>The team they won it with, when the award names one.</summary>
    public int? TeamID { get; set; }
    public string? TeamName { get; set; }
}

public class GameCareerSummaryDto
{
    public int? GameVersionID { get; set; }
    public string? GameVersionName { get; set; }
    public string? GameVersionSlug { get; set; }
    public int SeasonsCount { get; set; }
    public int GamesPlayed { get; set; }
    /// <summary>Of <see cref="GamesPlayed"/>, the Late League games decided by their players' vote: a win or a loss with no box
    /// score, so left out of every stat per game.</summary>
    public int GamesDecidedByVote { get; set; }
    /// <summary>The games with a box score, what a stat per game is over.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int GamesWithStats => GamesPlayed - GamesDecidedByVote;
    public int Wins { get; set; }
    public int Losses { get; set; }
    public decimal? WinPercent { get; set; }
    /// <summary>Goals, added up across games on the all-games row too, as carrier stops are (medals are only totaled per game).</summary>
    public long? Goals { get; set; }
    public decimal? GoalsPerGame { get; set; }
    public int Kills { get; set; }
    public int Deaths { get; set; }
    public int Assists { get; set; }
    public decimal? KdRatio { get; set; }
    public int KdSpread { get; set; }
    public int? CarrierKills { get; set; }
    public decimal? StopsPerGame { get; set; }
    public int? Sprees { get; set; }
    public int? MultiKills { get; set; }
    public int? Exterminations { get; set; }
    public int? Betrayals { get; set; }
    public int? HammerKills { get; set; }
    public int? SwordKills { get; set; }
    public int? BallKills { get; set; }
    public int? Punches { get; set; }
    public long? DamageDealt { get; set; }
    public long? DamageTaken { get; set; }
    public long? Score { get; set; }
}

/// <summary>A profile's season line: the season stats row every page shows (<see cref="GrifballWebApp.Application.Seasons.SeasonPlayerStatDto"/>),
/// with the season it is of.</summary>
public class PlayerSeasonStatDetailDto : GrifballWebApp.Application.Seasons.SeasonPlayerStatDto
{
    public GrifballWebApp.Application.Seasons.SeasonInfoDto Season { get; set; } = null!;
    /// <summary>The line's game, which can differ from the season's.</summary>
    public int? GameVersionID { get; set; }
    public string? GameVersionName { get; set; }
    public string? GameVersionSlug { get; set; }
    public int? DamageDealt { get; set; }
    public int? DamageTaken { get; set; }
    public long? Score { get; set; }

    public static PlayerSeasonStatDetailDto From(GrifballWebApp.Application.Stats.SeasonStatLine line)
    {
        var dto = From<PlayerSeasonStatDetailDto>(line);
        dto.Season = line.Season;
        dto.GameVersionID = line.GameVersionID;
        dto.GameVersionName = line.GameVersionName;
        dto.GameVersionSlug = line.GameVersionSlug;
        dto.DamageDealt = line.DamageDealt;
        dto.DamageTaken = line.DamageTaken;
        dto.Score = line.Score;
        return dto;
    }
}
