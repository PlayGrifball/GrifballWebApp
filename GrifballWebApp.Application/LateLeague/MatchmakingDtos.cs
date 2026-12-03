using System.Linq.Expressions;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Application.Extensions;

namespace GrifballWebApp.Application.LateLeague;

/// <summary>A matchmaking season (a Late League season of the archive): its name, game and when its games were played.</summary>
public class MatchmakingSeasonDto
{
    public int MatchmakingSeasonID { get; set; }
    public string Name { get; set; } = "";
    public int? GameVersionID { get; set; }
    public string? GameVersionName { get; set; }
    public string? GameVersionSlug { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public int GameCount { get; set; }
    public int PlayerCount { get; set; }
    /// <summary>How many players its ladder ranks (<see cref="MatchmakingLadderRank"/>).</summary>
    public int LadderCount { get; set; }
    /// <summary>Imported from the historical archive: <see cref="HistoricalSourceUrl"/> is its source spreadsheet.</summary>
    public bool IsHistorical { get; set; }
    public string? HistoricalSourceUrl { get; set; }

    /// <summary>The season's own fields but the model's rule (<see cref="Of"/>): <see cref="IsHistorical"/>.</summary>
    private static readonly Expression<Func<MatchmakingSeason, MatchmakingSeasonDto>> Fields = s => new MatchmakingSeasonDto
    {
        MatchmakingSeasonID = s.MatchmakingSeasonID,
        Name = s.Name,
        GameVersionID = s.GameVersionID,
        GameVersionName = s.GameVersion != null ? s.GameVersion.GameVersionName : null,
        GameVersionSlug = s.GameVersion != null ? s.GameVersion.Slug : null,
        StartsAt = s.StartsAt,
        EndsAt = s.EndsAt,
        // Played to a result, as the queue's count (an archive game always is)
        GameCount = s.MatchedMatches.AsQueryable().Count(MatchedMatch.PlayedToAResult),
        LadderCount = s.LadderRanks.Count,
        HistoricalSourceUrl = s.HistoricalSourceUrl,
    };

    /// <summary>The season as a <see cref="MatchmakingSeasonDto"/>: IsHistorical is MatchmakingSeason.ImportedFromArchive, written
    /// into the projection (a query can't call an expression).</summary>
    public static readonly Expression<Func<MatchmakingSeason, MatchmakingSeasonDto>> Of =
        Projections.Extend(Fields, Bound(nameof(IsHistorical), MatchmakingSeason.ImportedFromArchive));

    /// <summary>The projection that sets only <paramref name="member"/>, to <paramref name="rule"/>.</summary>
    private static Expression<Func<MatchmakingSeason, MatchmakingSeasonDto>> Bound(string member, Expression<Func<MatchmakingSeason, bool>> rule)
        => Expression.Lambda<Func<MatchmakingSeason, MatchmakingSeasonDto>>(Expression.MemberInit(Expression.New(typeof(MatchmakingSeasonDto)),
            Expression.Bind(typeof(MatchmakingSeasonDto).GetProperty(member)!, rule.Body)), rule.Parameters);
}

/// <summary>The Discord queue: Late League as it is played now, its games and each player's totals.</summary>
public class MatchmakingQueueDto
{
    /// <summary>Its games played to a result: reported, or decided by its players' vote or by staff.</summary>
    public int GameCount { get; set; }
    /// <summary>Of <see cref="GameCount"/>, those decided by vote or by staff: a result with no box score.</summary>
    public int VoteDecidedGameCount { get; set; }
    public List<MatchmakingPlayerStatDto> Players { get; set; } = [];
}

public class MatchmakingSeasonDetailDto
{
    public MatchmakingSeasonDto Season { get; set; } = null!;
    public List<MatchmakingPlayerStatDto> Players { get; set; } = [];
    /// <summary>The season's ladder (its ranked standings), top first; empty when the archive has none.</summary>
    public List<MatchmakingLadderRankDto> Ladder { get; set; } = [];
}

/// <summary>A player's line of a matchmaking season, for its page and a profile.</summary>
public class MatchmakingPlayerStatDto
{
    public int? MatchmakingSeasonID { get; set; }
    public string? MatchmakingSeasonName { get; set; }
    public int UserID { get; set; }
    public string Gamertag { get; set; } = "";
    public int? GameVersionID { get; set; }
    public string? GameVersionName { get; set; }
    public string? GameVersionSlug { get; set; }
    /// <summary>Matches (totalled from its games) or Recorded (totals stored, e.g. a historical sheet's).</summary>
    public string Source { get; set; } = "";
    public int GamesPlayed { get; set; }
    /// <summary>Of <see cref="GamesPlayed"/>, the games decided by their players' vote: in the record, with no box score.</summary>
    public int GamesDecidedByVote { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public decimal? WinPercent { get; set; }
    public long Goals { get; set; }
    public int Kills { get; set; }
    public int Deaths { get; set; }
    public int Assists { get; set; }
    public decimal? KdRatio { get; set; }
    public int? KdSpread { get; set; }
    public int CarrierKills { get; set; }

    public static MatchmakingPlayerStatDto From(MatchmakingStatLine line) => new()
    {
        MatchmakingSeasonID = line.MatchmakingSeasonID,
        MatchmakingSeasonName = line.MatchmakingSeasonName,
        UserID = line.UserID,
        Gamertag = line.Gamertag,
        GameVersionID = line.GameVersionID,
        GameVersionName = line.GameVersionName,
        GameVersionSlug = line.GameVersionSlug,
        Source = line.FromMatches ? "Matches" : "Recorded",
        GamesPlayed = line.GamesPlayed,
        GamesDecidedByVote = line.GamesDecidedByVote,
        Wins = line.Wins,
        Losses = line.Losses,
        WinPercent = line.WinPercent,
        Goals = line.Goals,
        Kills = line.Kills,
        Deaths = line.Deaths,
        Assists = line.Assists,
        KdRatio = line.KdRatio,
        KdSpread = line.KdSpread,
        CarrierKills = line.CarrierKills,
    };
}

/// <summary>A player's place on a matchmaking season's ladder (<see cref="MatchmakingLadderRank"/>), as its sheet gives it.</summary>
public class MatchmakingLadderRankDto
{
    public int UserID { get; set; }
    public string Gamertag { get; set; } = "";
    public int? Position { get; set; }
    public string? Division { get; set; }
    public string? League { get; set; }
    public int? Rank { get; set; }
    public int? LeaguePoints { get; set; }
    public int? Streak { get; set; }
    public int? Mmr { get; set; }
    public int? Wins { get; set; }
    public int? Losses { get; set; }

    public static readonly Expression<Func<MatchmakingLadderRank, MatchmakingLadderRankDto>> Of = r => new MatchmakingLadderRankDto
    {
        UserID = r.UserID,
        Gamertag = r.Gamertag,
        Position = r.Position,
        Division = r.Division,
        League = r.League,
        Rank = r.Rank,
        LeaguePoints = r.LeaguePoints,
        Streak = r.Streak,
        Mmr = r.Mmr,
        Wins = r.Wins,
        Losses = r.Losses,
    };
}
