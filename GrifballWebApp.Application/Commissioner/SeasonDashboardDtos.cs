namespace GrifballWebApp.Application.Commissioner;

/// <summary>Where a season is: its phase, with a running season's playoffs told apart from its regular matches.</summary>
public enum SeasonStage
{
    Upcoming,
    SignupsOpen,
    Drafting,
    RegularSeason,
    Playoffs,
    Ended,
}

/// <summary>A season the dashboard can show.</summary>
public class DashboardSeasonDto
{
    public required int SeasonID { get; init; }
    public required string SeasonName { get; init; }
}

/// <summary>The dashboard's season: where it is, how much of it there is, and what its stage needs done.</summary>
public class SeasonDashboardDto : DashboardSeasonDto
{
    public required SeasonStage Stage { get; init; }
    /// <summary>What comes next ("Signups close"); null when nothing does.</summary>
    public string? NextLabel { get; init; }
    /// <summary>When it does.</summary>
    public DateTime? NextAt { get; init; }
    public required int SignupCount { get; init; }
    /// <summary>Those who signed up willing to captain.</summary>
    public required int WillCaptainCount { get; init; }
    public required int TeamCount { get; init; }
    /// <summary>The season's matches, the bracket's too; a BYE isn't one.</summary>
    public required int MatchCount { get; init; }
    /// <summary>Those with a result.</summary>
    public required int DecidedMatchCount { get; init; }
    /// <summary>What the stage needs, in the order it is done; empty for a season from the archive.</summary>
    public required List<SeasonCheckDto> Checklist { get; init; }
}

/// <summary>One thing a season's stage needs done.</summary>
public class SeasonCheckDto
{
    public required string Title { get; init; }
    public required bool Done { get; init; }
    /// <summary>What is missing ("3 without a team"); null when done, or when the title says it all.</summary>
    public string? Detail { get; init; }
    /// <summary>The site's page where it is done ("/season/12/draft").</summary>
    public required string Link { get; init; }
    /// <summary>Nice to have, not needed: the page doesn't ask for it as it does the rest (the rules, which the league has none of to start).</summary>
    public bool Optional { get; init; }
}

public enum AttentionSeverity
{
    Urgent,
    Normal,
}

/// <summary>Something waiting for staff, and the page to deal with it.</summary>
public class AttentionItemDto
{
    public required AttentionSeverity Severity { get; init; }
    public required string Title { get; init; }
    /// <summary>A path of the site ("/stat-flags").</summary>
    public required string Link { get; init; }
}
