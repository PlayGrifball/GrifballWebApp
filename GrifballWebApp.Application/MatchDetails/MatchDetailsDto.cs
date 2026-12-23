using GrifballWebApp.Domain.Halo;

namespace GrifballWebApp.Application.MatchDetails;

/// <summary>
/// One Halo Infinite match (its Waypoint match ID) with every stat pulled for it: each team's score and outcome, each
/// player's line and the medals they earned. The season match it was reported for, when it was.
/// </summary>
public record MatchDetailsDto
{
    public required Guid MatchID { get; set; }
    public required DateTime? StartTime { get; set; }
    public required DateTime? EndTime { get; set; }
    public required TimeSpan Duration { get; set; }
    /// <summary>The season match this game was reported as a game of; null for a game not reported (yet).</summary>
    public required MatchDetailsSeasonMatchDto? SeasonMatch { get; set; }
    /// <summary>Infinite's teams, in team ID order.</summary>
    public required MatchDetailsTeamDto[] Teams { get; set; }
    /// <summary>Every medal earned in the match, all players together, most earned first.</summary>
    public required MatchDetailsMedalDto[] Medals { get; set; }
    /// <summary>The replay decoded from the match's theater film, when there is one (a league match whose film Halo
    /// had and the decoder read): the file itself is the match's <c>replay</c>.</summary>
    public MatchDetailsReplayDto? Replay { get; set; }
    /// <summary>The game mode the match was played in, as Halo names it; null until it has been asked about.</summary>
    public MatchModeDto? Mode { get; set; }
}

/// <summary>A game mode as Halo's UGC discovery names it, and where it is on Waypoint.</summary>
public record MatchModeDto
{
    public required Guid AssetID { get; set; }
    /// <summary>Whether Halo has it (and Waypoint a page for it): false for one its author took down.</summary>
    public required bool Published { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    /// <summary>The author's gamertag, when the site knows their Xbox account.</summary>
    public string? AuthorGamertag { get; set; }
    /// <summary>Whether the match's version is the mode's latest; null when Halo did not say which is.</summary>
    public bool? IsLatestVersion { get; set; }
    /// <summary>The mode's page on Waypoint (where it is bookmarked to play in the game); null when not published.</summary>
    public string? WaypointUrl { get; set; }
}

/// <summary>A match's replay: the replay file's format version, and when it was decoded, which names the file (a later
/// decode is another one).</summary>
public record MatchDetailsReplayDto
{
    public required int Format { get; set; }
    public required DateTime DecodedAt { get; set; }
    /// <summary>The court the match was played on, read from the map's own file; null until it has been read.</summary>
    public MatchReplayCourtDto? Court { get; set; }
    /// <summary>The map the match was played on, as its film names it: its asset and that asset's version.</summary>
    public Guid? MapAssetID { get; set; }
    public Guid? MapVersionID { get; set; }
    /// <summary>Whether the map's court has a 3D model (the map's <c>court-model</c>), for the theater view.</summary>
    public bool HasCourtModel { get; set; }
    /// <summary>What Halo's map service says of the map's version; null until it has been read.</summary>
    public MatchMapDto? Map { get; set; }
}

/// <summary>A map as Halo's map service names it, and where it is on Waypoint.</summary>
public record MatchMapDto
{
    public required string Name { get; set; }
    public string? Description { get; set; }
    /// <summary>The author's gamertag, when the site knows their Xbox account.</summary>
    public string? AuthorGamertag { get; set; }
    /// <summary>Whether the match's version is the map's latest; null when Halo did not say which is.</summary>
    public bool? IsLatestVersion { get; set; }
    /// <summary>The map's page on Waypoint (where it is bookmarked to play in the game).</summary>
    public required string WaypointUrl { get; set; }
    /// <summary>The version's thumbnail on Halo's storage.</summary>
    public required string ThumbnailUrl { get; set; }
}

/// <summary>A Grifball court, in the replay's feet (x and y the ground, z up): each team's goal, where the ball starts,
/// and the spawn points a team owns.</summary>
public record MatchReplayCourtDto
{
    public required MatchReplayGoalDto[] Goals { get; set; }
    public required MatchReplaySpotDto? Ball { get; set; }
    public required MatchReplaySpawnDto[] Spawns { get; set; }
}

/// <summary>A team's goal: the plate at its own end, where the other team scores.</summary>
public record MatchReplayGoalDto
{
    /// <summary>Infinite's team ID: 0 or 1.</summary>
    public required int Team { get; set; }
    public required double X { get; set; }
    public required double Y { get; set; }
    public required double Z { get; set; }
    public required double Radius { get; set; }
}

public record MatchReplaySpotDto
{
    public required double X { get; set; }
    public required double Y { get; set; }
    public required double Z { get; set; }
}

public record MatchReplaySpawnDto
{
    public required int Team { get; set; }
    public required double X { get; set; }
    public required double Y { get; set; }
    public required double Z { get; set; }
    /// <summary>One of the match's first spawns, not one after a death.</summary>
    public required bool Initial { get; set; }
}

public record MatchDetailsSeasonMatchDto
{
    public required int SeasonMatchID { get; set; }
    public required int SeasonID { get; set; }
    public required string SeasonName { get; set; }
    /// <summary>The game's number in the series.</summary>
    public required int GameNumber { get; set; }
    public required int BestOf { get; set; }
}

public record MatchDetailsTeamDto
{
    /// <summary>Infinite's team ID: 0 or 1.</summary>
    public required int TeamID { get; set; }
    /// <summary>The season match's team most of these players are on, when the game was reported for one.</summary>
    public required int? SeasonTeamID { get; set; }
    public required string? SeasonTeamName { get; set; }
    public required int Score { get; set; }
    public required Outcomes Outcome { get; set; }
    public required MatchDetailsPlayerDto[] Players { get; set; }
}

public record MatchDetailsPlayerDto
{
    /// <summary>The site's user for the Xbox account, when there is one (their profile).</summary>
    public required int? UserID { get; set; }
    /// <summary>The player's Xbox account: its own page has their saved games, account or not.</summary>
    public required long XboxUserID { get; set; }
    public required string Gamertag { get; set; }
    /// <summary>Grifball goals as <see cref="GrifballWebApp.Application.Stats.GrifballGoals"/> reads them (a custom mode's decoded, #217);
    /// null when they can't be read yet.</summary>
    public required int? Goals { get; set; }
    /// <summary>Halo's points; null when the mode packs its own counts into it (#217), as the season stats leave it.</summary>
    public required int? PersonalScore { get; set; }
    public required int Rank { get; set; }
    public required int Kills { get; set; }
    public required int Deaths { get; set; }
    public required int Assists { get; set; }
    public required float Kda { get; set; }
    public required int Suicides { get; set; }
    public required int Betrayals { get; set; }
    public required int MeleeKills { get; set; }
    public required int PowerWeaponKills { get; set; }
    public required int MaxKillingSpree { get; set; }
    public required int CalloutAssists { get; set; }
    public required int ShotsFired { get; set; }
    public required int ShotsHit { get; set; }
    public required float Accuracy { get; set; }
    public required int DamageDealt { get; set; }
    public required int DamageTaken { get; set; }
    public required TimeSpan AverageLife { get; set; }
    public required TimeSpan TimePlayed { get; set; }
    public required int Spawns { get; set; }
    public required int ObjectivesCompleted { get; set; }
    public required bool JoinedInProgress { get; set; }
    public required bool LeftInProgress { get; set; }
    public required MatchDetailsMedalDto[] Medals { get; set; }
}

public record MatchDetailsMedalDto
{
    public required long MedalID { get; set; }
    public required string Name { get; set; }
    public required string Description { get; set; }
    public required string Type { get; set; }
    public required string Difficulty { get; set; }
    public required int Count { get; set; }
}
