namespace GrifballWebApp.Application.Seasons;

/// <summary>An award of a season as staff see it: what the page shows once it is published, and whether it is yet.</summary>
public class StaffSeasonAwardDto
{
    public required string Name { get; set; }
    /// <summary>Shown on the season's page and the winners' profiles; false: a draft only staff see.</summary>
    public bool IsPublished { get; set; }
    /// <summary>Staff gave it, and may change or remove it; false: the historical archive's, which only the import changes.</summary>
    public bool GivenByStaff { get; set; }
    public List<SeasonAwardWinnerDto> Winners { get; set; } = [];
}

/// <summary>A winner staff name: a player, a team, or a player of a team. The name it is listed by is the player's gamertag or the team's name.</summary>
public class SeasonAwardWinnerRequestDto
{
    /// <summary>The player; leave out for a team's award.</summary>
    public int? UserID { get; set; }
    /// <summary>The team: the winner's team for a player, or the winner itself without one. One of the season's.</summary>
    public int? TeamID { get; set; }
    /// <summary>What the award is worth, when it is worth something: a record's value, a ranked list's place (up to 50 characters).</summary>
    public string? Value { get; set; }
}

/// <summary>An award to give a season, or to change one to: its name and winners in their order.</summary>
public class SeasonAwardRequestDto
{
    public required string Name { get; set; }
    public List<SeasonAwardWinnerRequestDto> Winners { get; set; } = [];
}

/// <summary>Awards of a season, by name: the ones to publish, take back to drafts, or put in this order.</summary>
public class SeasonAwardNamesDto
{
    /// <summary>The awards' names; for publishing and taking back, none means every award it applies to.</summary>
    public List<string> Names { get; set; } = [];
}

/// <summary>What publishing or taking back awards did: the names it changed.</summary>
public class SeasonAwardsChangedDto
{
    public List<string> Names { get; set; } = [];
}

/// <summary>An award the season's leaders could be given, from its stats: staff decide whether it is given.</summary>
public class SuggestedSeasonAwardDto
{
    /// <summary>The name of an award the league's past seasons gave (the archive's), never one made up.</summary>
    public required string Name { get; set; }
    /// <summary>The stat it follows, with the season's leader's number: "Most kills this regular season".</summary>
    public required string Basis { get; set; }
    /// <summary>The leaders: one, or several when they tie.</summary>
    public List<SeasonAwardWinnerDto> Winners { get; set; } = [];
}
