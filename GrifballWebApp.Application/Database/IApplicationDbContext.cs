using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Blog;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GrifballWebApp.Application.Database;

/// <summary>
/// The database as the use cases see it: the aggregate roots' sets (their parts are reached through them), the identity
/// sets they read, and the unit of work (save, transactions, the change tracker). The EF context (Infrastructure's
/// IApplicationDbContext) implements it; a request's scope resolves both to the same context.
/// </summary>
public interface IApplicationDbContext
{
    DbSet<DiscordUser> DiscordUsers { get; }
    DbSet<DiscordMessage> DiscordMessages { get; }
    DbSet<AvailabilityOption> Availability { get; }
    DbSet<GameVersion> GameVersions { get; }
    DbSet<Match> Matches { get; }
    DbSet<MatchFilm> MatchFilms { get; }
    DbSet<MapCourtModel> MapCourtModels { get; }
    DbSet<MapCourtModelPriority> MapCourtModelPriorities { get; }
    DbSet<MapInfo> MapInfos { get; }
    DbSet<ModeInfo> ModeInfos { get; }
    DbSet<RecordedGame> RecordedGames { get; }
    DbSet<Medal> Medals { get; }
    DbSet<MedalDifficulty> MedalDifficulties { get; }
    DbSet<MedalType> MedalTypes { get; }
    DbSet<Region> Regions { get; }
    DbSet<League> Leagues { get; }
    DbSet<Season> Seasons { get; }
    DbSet<PlayerSeasonStat> PlayerSeasonStats { get; }
    DbSet<GamertagClaim> GamertagClaims { get; }
    DbSet<HistoricalImportJob> HistoricalImportJobs { get; }
    DbSet<XuidLookup> XuidLookups { get; }
    DbSet<XboxUserImage> XboxUserImages { get; }
    DbSet<XboxUserArmor> XboxUserArmor { get; }
    DbSet<XboxUserGamertagCheck> XboxUserGamertagChecks { get; }
    DbSet<UserSpartan> UserSpartans { get; }
    DbSet<UserSpartanRender> UserSpartanRenders { get; }
    DbSet<UserSpartanFile> UserSpartanFiles { get; }
    DbSet<SpartanPicture> SpartanPictures { get; }
    DbSet<HaloItem> HaloItems { get; }
    DbSet<HistoricalSource> HistoricalSources { get; }
    DbSet<HistoricalImportSettings> HistoricalImportSettings { get; }
    DbSet<HistoricalProvenance> HistoricalProvenance { get; }
    DbSet<UserMerge> UserMerges { get; }
    DbSet<StaffAction> StaffActions { get; }
    DbSet<DuplicateDismissal> DuplicateDismissals { get; }
    DbSet<ChatMonth> ChatMonths { get; }
    DbSet<ChatChoice> ChatChoices { get; }
    DbSet<SeasonSchedulingRules> SeasonSchedulingRules { get; }
    DbSet<BidDraft> BidDrafts { get; }
    DbSet<SeasonRules> SeasonRules { get; }
    DbSet<VoiceConsent> VoiceConsents { get; }
    DbSet<Vod> Vods { get; }
    DbSet<SeasonMatch> SeasonMatches { get; }
    DbSet<SeasonSignup> SeasonSignups { get; }
    DbSet<SignupWithdrawal> SignupWithdrawals { get; }
    DbSet<Team> Teams { get; }
    DbSet<XboxUser> XboxUsers { get; }
    DbSet<Rank> Ranks { get; }
    DbSet<QueuedPlayer> QueuedPlayer { get; }
    DbSet<PlayerStrike> PlayerStrikes { get; }
    DbSet<MmrAdjustment> MmrAdjustments { get; }
    DbSet<MmrChange> MmrChanges { get; }
    DbSet<MatchedMatch> MatchedMatches { get; }
    DbSet<MatchmakingSeason> MatchmakingSeasons { get; }
    DbSet<LateLeagueEvent> LateLeagueEvents { get; }
    DbSet<MatchmakingPlayerStat> MatchmakingPlayerStats { get; }
    DbSet<MatchmakingLadderRank> MatchmakingLadderRanks { get; }
    DbSet<MatchReschedule> MatchReschedules { get; }
    DbSet<Trade> Trades { get; }
    DbSet<PasswordResetLink> PasswordResetLinks { get; }
    DbSet<ScheduleRecommendation> ScheduleRecommendations { get; }
    DbSet<OutboxMessage> Outbox { get; }
    DbSet<StatFlag> StatFlags { get; }
    DbSet<BlogPost> BlogPosts { get; }
    DbSet<BlogImage> BlogImages { get; }
    DbSet<BlogComment> BlogComments { get; }

    // Identity's
    DbSet<User> Users { get; }
    DbSet<Role> Roles { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<UserLogin> UserLogins { get; }
    DbSet<UserClaim> UserClaims { get; }

    /// <summary>The games of every season match's series, to read (a series game is changed only through its match).</summary>
    IQueryable<SeriesGame> SeasonSeriesGames { get; }

    /// <summary>The players' lines of every recorded game, to read (a line is made and changed only through its game).</summary>
    IQueryable<RecordedGameParticipant> RecordedGameLines { get; }

    /// <summary>The teams of every Halo Infinite match, to read (a team is made only through its match).</summary>
    IQueryable<MatchTeam> HaloMatchTeams { get; }

    /// <summary>The players of every Halo Infinite match, to read (a player is made only through their match).</summary>
    IQueryable<MatchParticipant> HaloMatchParticipants { get; }

    /// <summary>Deletes a recorded game with its sides and players' lines (all loaded).</summary>
    void RemoveRecordedGame(RecordedGame game);

    /// <summary>Deletes a game taken out of its series (<see cref="SeasonMatch.RemoveGame"/>).</summary>
    void RemoveSeriesGame(SeasonMatch match, SeriesGame game);

    /// <summary>Deletes all of a series' games (<see cref="SeasonMatch.ClearSeries"/>), and returns them.</summary>
    IReadOnlyList<SeriesGame> ClearSeries(SeasonMatch match);

    /// <summary>Deletes a game a re-import no longer has in its imported series (<see cref="SeasonMatch.RemoveImportedGame"/>).
    /// Returns whether the series has games left.</summary>
    bool RemoveImportedSeriesGame(SeasonMatch match, SeriesGame game, bool homeWon, bool awayWon);

    /// <summary>Deletes an archive game's matched match with its sides and players (<see cref="MatchedMatchRemoval.RemoveArchivedMatch"/>).</summary>
    void RemoveArchivedMatch(MatchedMatch match);

    DatabaseFacade Database { get; }
    ChangeTracker ChangeTracker { get; }
    IModel Model { get; }

    DbSet<TEntity> Set<TEntity>() where TEntity : class;
    EntityEntry<TEntity> Entry<TEntity>(TEntity entity) where TEntity : class;
    EntityEntry Entry(object entity);
    EntityEntry<TEntity> Add<TEntity>(TEntity entity) where TEntity : class;
    void AddRange(params object[] entities);
    void AddRange(IEnumerable<object> entities);
    EntityEntry<TEntity> Remove<TEntity>(TEntity entity) where TEntity : class;
    void RemoveRange(params object[] entities);
    void RemoveRange(IEnumerable<object> entities);
    ValueTask<object?> FindAsync(Type entityType, object?[]? keyValues, CancellationToken cancellationToken);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Set while a merge's undo puts rows back one table at a time: between those saves a user can be without the sign-in its
    /// next row gives back, so the main-account rule isn't checked. Whoever sets it checks the rule before clearing it.
    /// </summary>
    bool AccountRuleDeferred { get; set; }

    /// <summary>Starts a transaction, or joins the one already started (nested: the outermost commit commits).</summary>
    Task StartTransactionAsync(CancellationToken cancellationToken = default);
    Task CommitTransactionAsync(CancellationToken cancellationToken = default);
    Task RollbackTransactionAsync(CancellationToken cancellationToken = default);
}
