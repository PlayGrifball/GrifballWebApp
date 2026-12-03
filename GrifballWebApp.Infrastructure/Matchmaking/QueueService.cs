using DiscordInterface.Generated;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NetCord;
using NetCord.Rest;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Live;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Application.Queries;
using Microsoft.Extensions.Logging;

namespace GrifballWebApp.Infrastructure.Matchmaking;

public class QueueService
{
    /// <summary>The queue message's title and text on Discord.</summary>
    public const string QueueEmbedTitle = "Late League Queue";

    /// <summary>Its title before it was called Late League: the message already posted is still found, and updated.</summary>
    private const string OldQueueEmbedTitle = "Matchmaking Queue";

    private readonly ILogger<QueueService> _logger;
    /// <summary>
    /// The lock <see cref="Go"/> holds in the database: it runs from the matchmaking job (on a worker) and from the queue
    /// buttons (on grif-discord), and two at once would read the same queue and put its players in two matches.
    /// </summary>
    public const string LockName = "matchmaking-queue";
    private readonly IOptions<DiscordOptions> _discordOptions;
    private readonly ulong _queueChannel;
    private readonly IQueueRepository _queueRepository;
    private readonly IDiscordRestClient _discordClient;
    private readonly GrifballContext _context;
    private readonly IDataPullService _dataPullService;
    private readonly IOutbox _outbox;
    private readonly TimeProvider _time;
    private readonly ILiveUpdates _live;

    /// <param name="time">The clock a match goes stale by (two hours undecided), and the queue lock's waits between tries go by; the system's unless given.</param>
    /// <param name="live">Told the queue every tick (<see cref="Go"/>); nobody unless given.</param>
    public QueueService(ILogger<QueueService> logger,
        IOptions<DiscordOptions> discordOptions,
        IQueueRepository queueRepository,
        IDiscordRestClient discordClient,
        GrifballContext context,
        IDataPullService dataPullService,
        IOutbox outbox,
        TimeProvider? time = null,
        ILiveUpdates? live = null)
    {
        _time = time ?? TimeProvider.System;
        _live = live ?? new NoLiveUpdates();
        _logger = logger;
        _discordOptions = discordOptions;
        _queueChannel = discordOptions.Value.QueueChannel;
        if (_queueChannel is 0)
            throw new Exception("Discord:QueueChannel is not set");
        _queueRepository = queueRepository;
        _discordClient = discordClient;
        _context = context;
        _dataPullService = dataPullService;
        _outbox = outbox;
    }

    public async Task Go(CancellationToken ct)
    {
        // The pages hear of what a tick changes from its domain events once committed: spots taken off the queue
        // (PlayerLeftQueue), matches made and ended (LateLeagueMatchStarted, LateLeagueMatchEnded)
        await using (await _context.Database.AcquireLockAsync(LockName, _time, ct))
        {
            QueuedPlayer[] queuePlayers;
            MatchedMatch[] activeMatches;
            List<MatchedMatch> createdMatches;

            // The queue clean up, the new matches and their announcements (queued on the outbox, which sends them to
            // Discord once committed) are committed together: a failure rolls all of them back.
            await using (var transaction = await _context.Database.BeginTransactionAsync(ct))
            {
                var queued = await _queueRepository.GetQueuePlayersWithInfo(ct);
                activeMatches = await _queueRepository.GetActiveMatches(ct);

                queuePlayers = await RemoveActivePlayersFromQueue(queued, activeMatches, ct);
                // A ban given after a player joined (or moved onto them by a merge) keeps them out of any match
                queuePlayers = await RemoveBannedPlayersFromQueue(queuePlayers, ct);

                // Each match made is announced on Discord: its LateLeagueMatchStarted's post, queued as this commits
                createdMatches = await CreateMatches(queuePlayers, ct);

                await AnnounceMatchesWithoutAnnouncement(activeMatches, ct);

                await _context.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }

            var matchedUserIds = createdMatches.SelectMany(PlayersOf).Select(x => x.UserID).ToHashSet();
            var stillQueued = queuePlayers.Where(x => matchedUserIds.Contains(x.UserID) is false).ToArray();

            // Not through the outbox: the message is rebuilt from the database on every tick, so a failed update is
            // made good by the next one.
            try
            {
                await UpdateQueueMessage(stillQueued, activeMatches, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || ct.IsCancellationRequested is false)
            {
                _logger.LogError(ex, "Failed to update the matchmaking queue message");
            }

            // The pages hear the queue's size from its changes' events too; this puts right one they missed (a publish
            // lost to Redis, a relay that reconnected), as the queue message above is put right
            _live.Publish([new LiveChange(LiveTopics.Queue)]);

            // A match is announced once it has its vote message: until then its players can't vote.
            var finishing = activeMatches.Where(x => x.Status == MatchedMatchStatus.Active && x.VoteMessageID is not null).ToArray();
            await FinishMatches(finishing, ct);
        }
    }

    private static IEnumerable<MatchedPlayer> PlayersOf(MatchedMatch match) => match.HomeTeam.Players.Concat(match.AwayTeam.Players);

    private void DiscardPendingChanges() => _context.DiscardPendingChanges();

    /// <summary>
    /// Active matches not announced yet with no announcement in the outbox: made before it, by a version of the app
    /// that announced them straight away and failed to. Their announcement is queued, looking for what was posted.
    /// </summary>
    private async Task AnnounceMatchesWithoutAnnouncement(MatchedMatch[] activeMatches, CancellationToken ct)
    {
        var unannounced = activeMatches.Where(x => x.VoteMessageID is null).ToList();
        if (unannounced.Count == 0)
            return;

        var groups = unannounced.Select(x => MatchOutbox.Group(x.Id)).ToList();
        var queued = (await _context.Outbox.Where(x => x.GroupKey != null && groups.Contains(x.GroupKey)).Select(x => x.GroupKey!).Distinct().ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var match in unannounced.Where(x => queued.Contains(MatchOutbox.Group(x.Id)) is false))
        {
            _logger.LogWarning("Match {MatchId} has no announcement queued; queuing it", match.Id);
            await _outbox.EnqueueAnnouncementAsync(match.Id, mayBePosted: true, ct);
        }
    }

    private async Task FinishMatches(MatchedMatch[] activeMatches, CancellationToken ct)
    {
        // Grab the last 2 matches played for all players
        var allXboxIds = activeMatches.SelectMany(PlayersOf)
            .Select(x => x.User.XboxUserID)
            .Where(x => x is not null)
            .Select(x => x!.Value)
            .ToList();
        try
        {
            await _dataPullService.DownloadRecentMatchesForPlayers(allXboxIds, startPage: 0, endPage: 0, perPage: 2, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || ct.IsCancellationRequested is false)
        {
            // Halo's API being down must not stop vote endings and cancellations: they need nothing from it.
            _logger.LogError(ex, "Failed to download recent matches for the active matchmaking matches");
            DiscardPendingChanges();
        }

        foreach (var match in activeMatches)
        {
            try
            {
                await FinishMatch(match, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || ct.IsCancellationRequested is false)
            {
                // One match failing to end must not stop the others.
                _logger.LogError(ex, "Failed to finish match {MatchId}", match.Id);
                DiscardPendingChanges();
            }
        }
    }

    private async Task FinishMatch(MatchedMatch match, CancellationToken ct)
    {
        var t1 = match.PlayersStillIn(MatchedSide.Home).Select(x => x.User.XboxUserID).Where(x => x is not null).Select(x => x!.Value).ToList();
        var t2 = match.PlayersStillIn(MatchedSide.Away).Select(x => x.User.XboxUserID).Where(x => x is not null).Select(x => x!.Value).ToList();

        var matchFound = await _context.Matches
            .Include(x => x.MatchTeams)
                .ThenInclude(x => x.MatchParticipants)
                    //.ThenInclude(x => x.XboxUser.User!.XboxUser) // Do not include because EF will include for us?
            .Include(x => x.MatchTeams)
                .ThenInclude(x => x.MatchParticipants)
                    .ThenInclude(x => x.XboxUser.User!.DiscordUser)
            .Where(x => x.MatchTeams.Count == 2)
            .Where(x => x.MatchTeams.All(t => t.Outcome == Outcomes.Won || t.Outcome == Outcomes.Lost))
            .Where(x => x.MatchTeams.Any(t => t.MatchParticipants.Select(p => p.XboxUserID).All(x => t1.Contains(x))) &&
                        x.MatchTeams.Any(t => t.MatchParticipants.Select(p => p.XboxUserID).All(x => t2.Contains(x))))
            .Where(x => x.StartTime >= match.StartedAt.AddMinutes(-3)) // the match must have started after the match was created, with 3 minute buffer in case clock is off
            .Where(x => x.MatchedMatch == null) // the match must not already be matched
            .OrderByDescending(x => x.StartTime) // Grab the most recent match
            .FirstOrDefaultAsync(ct);

        // What more than half of the players still in it voted for (the match counts: MatchedMatch.VotedWinner)
        var voteResult = match.VotedWinner();

        if (matchFound != null)
        {
            match.Report(matchFound.MatchID);
            var winningTeam = matchFound.MatchTeams.FirstOrDefault(x => x.Outcome == Outcomes.Won)
                ?? throw new Exception("No winning team");
            var losingTeam = matchFound.MatchTeams.FirstOrDefault(x => x.Outcome == Outcomes.Lost)
                ?? throw new Exception("No losing team");
            var winners = winningTeam.MatchParticipants.Select(x => x.XboxUser.User!);
            var losers = losingTeam.MatchParticipants.Select(x => x.XboxUser.User!);

            await HandleWinnersAndLosers(_discordOptions, _context, match, winners, losers, ct);
        }
        else if (voteResult is WinnerVote.Home or WinnerVote.Away)
        {
            // No Match Id since manually ended: the winner the players voted for is kept
            match.DecideByVote(voteResult == WinnerVote.Home ? MatchedSide.Home : MatchedSide.Away);
            await RecordDecidedAsync(_discordOptions, _context, match, ct);
        }
        else if (voteResult is WinnerVote.Cancel || _time.GetUtcNow().UtcDateTime - match.StartedAt > TimeSpan.FromHours(2))
        {
            // Cancel the match: its post and thread close are queued with it (LateLeagueMatchCanceled's, as it saves)
            match.Cancel();
            await _context.SaveChangesAsync(ct); // No method calls save changes so do so here
        }
    }

    /// <summary>Makes the matches and takes their players off the queue. Only the database: their announcements are queued on the outbox.</summary>
    private async Task<List<MatchedMatch>> CreateMatches(QueuedPlayer[] queuePlayers, CancellationToken ct)
    {
        var created = new List<MatchedMatch>();
        var groupedPlayers = QueuedPlayer.MatchUp(queuePlayers, _discordOptions.Value.MatchPlayers);
        if (groupedPlayers.Count == 0)
            return created;

        // Matched out of the queue
        foreach (var spot in groupedPlayers.SelectMany(x => x))
            spot.Leave();
        _context.QueuedPlayer.RemoveRange(groupedPlayers.SelectMany(x => x));

        // Create match for each group
        foreach (var group in groupedPlayers)
        {
            var team1 = group.Where((_, index) => index % 2 == 0).ToList();
            var team2 = group.Where((_, index) => index % 2 == 1).ToList();

            var matchedMatch = MatchedMatch.Start(
                team1.Select(x => x.UserID),
                team2.Select(x => x.UserID));
            _context.MatchedMatches.Add(matchedMatch);
            created.Add(matchedMatch);
        }

        await _context.SaveChangesAsync(ct);
        return created;
    }

    /// <summary>
    /// Takes the players who are in an active match off the queue, and returns the rest. A kicked player is no longer in
    /// the match, as <see cref="IQueueRepository.IsInMatch"/> has it, so may queue again.
    /// </summary>
    private async Task<QueuedPlayer[]> RemoveActivePlayersFromQueue(QueuedPlayer[] queuePlayers, MatchedMatch[] activeMatches, CancellationToken ct)
    {
        var playersToRemove = queuePlayers.Where(x => x.IsPlayingIn(activeMatches)).ToArray();
        if (playersToRemove.Length == 0)
            return queuePlayers;

        foreach (var spot in playersToRemove)
            spot.Leave();
        _context.QueuedPlayer.RemoveRange(playersToRemove);
        await _context.SaveChangesAsync(ct);
        return queuePlayers.Except(playersToRemove).ToArray();
    }

    /// <summary>Takes the spots of players with a ban in force off the queue: joining checks the ban, but a ban can land after.</summary>
    private async Task<QueuedPlayer[]> RemoveBannedPlayersFromQueue(QueuedPlayer[] queuePlayers, CancellationToken ct)
    {
        if (queuePlayers.Length == 0)
            return queuePlayers;
        var now = _time.GetUtcNow().UtcDateTime;
        var userIDs = queuePlayers.Select(x => x.UserID).ToList();
        var banned = (await _context.PlayerStrikes.AsNoTracking()
            .Where(s => userIDs.Contains(s.UserID)).Where(PlayerStrike.InForceAt(now))
            .Select(s => s.UserID).ToListAsync(ct)).ToHashSet();
        var playersToRemove = queuePlayers.Where(x => banned.Contains(x.UserID)).ToArray();
        if (playersToRemove.Length == 0)
            return queuePlayers;

        foreach (var spot in playersToRemove)
            spot.Leave();
        _context.QueuedPlayer.RemoveRange(playersToRemove);
        await _context.SaveChangesAsync(ct);
        return queuePlayers.Except(playersToRemove).ToArray();
    }

    private async Task UpdateQueueMessage(QueuedPlayer[] queuePlayers, MatchedMatch[] activeMatches, CancellationToken ct)
    {
        var me = await _discordClient.GetCurrentUserAsync(null, ct);

        var messages = (await _discordClient.GetMessagesAsync(_queueChannel, new PaginationProperties<ulong>()
        {
            BatchSize = 20,
        }).Take(20).ToListAsync(ct)).OrderByDescending(x => x.CreatedAt).ToArray();

        var filteredMessages = messages
            .Where(x => x.Author.Id == me.Id && x.Embeds.Any(embed => embed.Title is QueueEmbedTitle or OldQueueEmbedTitle))
            .OrderByDescending(x => x.CreatedAt)
            .ToList();

        if (filteredMessages.Count > 1)
        {
            var cleanup = filteredMessages.Skip(1).ToList();
            await _discordClient.DeleteMessagesAsync(_queueChannel, cleanup.Select(x => x.Id), null, ct);
        }

        var message = filteredMessages.FirstOrDefault();

        if (message is null)
        {
            await _discordClient.SendMessageAsync(_queueChannel, await CreateQueueMessage(queuePlayers, activeMatches, _context), null, ct);
        }
        else
        {
            var msg = await CreateQueueMessage(queuePlayers, activeMatches, _context);
            await _discordClient.ModifyMessageAsync(_queueChannel, message.Id, (x) =>
            {
                x.Content = msg.Content;
                x.Embeds = msg.Embeds;
                x.Components = msg.Components;
            }, null, ct);
        }
    }

    /// <summary>
    /// The MMR of a match decided with no match on record (by vote or by staff), saved with it. Kicked players didn't play the
    /// match out: they neither win nor lose it (as the stats count it).
    /// </summary>
    internal static Task RecordDecidedAsync(IOptions<DiscordOptions> discordOptions, GrifballContext context, MatchedMatch match, CancellationToken ct)
        => HandleWinnersAndLosers(discordOptions, context, match, match.VoteWinners().Select(x => x.User), match.VoteLosers().Select(x => x.User), ct);

    /// <summary>
    /// The players' MMR, by the result, saved with it: the end post and its thread close are LateLeagueMatchDecided's (with each
    /// player's LateLeagueGameRecorded), queued as it saves.
    /// </summary>
    private static async Task HandleWinnersAndLosers(IOptions<DiscordOptions> discordOptions, GrifballContext context, MatchedMatch match, IEnumerable<Domain.Players.User> winners, IEnumerable<Domain.Players.User> losers, CancellationToken ct)
    {
        var rules = discordOptions.Value.LateLeagueRules();

        foreach (var player in winners)
            match.RecordMmrChange(player.Id, player.RecordLateLeagueWin(rules));

        foreach (var player in losers)
            match.RecordMmrChange(player.Id, -player.RecordLateLeagueLoss(rules));

        await context.SaveChangesAsync(ct);

        // TODO: Requeue players?
    }

    public static MessageProperties CreateVoteMessage(int matchId, Domain.Players.User[] kickablePlayers)
    {
        var home = new ButtonProperties(DiscordButtonContants.VoteForWinnerWithParams(matchId, WinnerVote.Home), "Home Team Won", ButtonStyle.Primary);
        var away = new ButtonProperties(DiscordButtonContants.VoteForWinnerWithParams(matchId, WinnerVote.Away), "Away Team Won", ButtonStyle.Secondary);
        var cancel = new ButtonProperties(DiscordButtonContants.VoteForWinnerWithParams(matchId, WinnerVote.Cancel), "Cancel", ButtonStyle.Secondary);

        var kickPlayerMenu = new StringMenuProperties(DiscordStringMenuContants.VoteToKickWithParams(matchId))
        {
            Placeholder = "Vote to kick",
            CustomId = DiscordStringMenuContants.VoteToKickWithParams(matchId),
            Options = [.. kickablePlayers.Select(x => new StringMenuSelectOptionProperties(x.XboxUser?.Gamertag ?? x.DiscordUser?.DiscordUsername ?? x.DisplayName ?? x.Id.ToString(), x.Id.ToString()))],
        };

        ActionRowProperties actionRow = new([home, away, cancel]);
        var voteMessageProperties = new MessageProperties()
        {
            Content = $"This match can be now be started in game. Stats will automatically be recorded after the match. If needed, the match can be ended manually by majority vote using one of the options below:",
            Components = [actionRow, kickPlayerMenu],
        };
        return voteMessageProperties;
    }


#pragma warning disable CA1822 // Its callers (the Discord handlers, the tests) call it on the service; making it static changes them, outside this move
    public async Task UpdateThreadMessage(MatchedMatch? match, GrifballContext _context, IDiscordRestClient _discordClient) // TODO: Use DI
#pragma warning restore CA1822
    {
        if (match is not null && match.ThreadID is not null)
        {
            // Other players may have voted, or been kicked, since the match was loaded, in handlers of their own: the tally is
            // the saved one, read again (every caller saved its own change first). Not tracked, so nothing loaded is overwritten
            // or saved by mistake; with identity resolution, so each vote's player is the match's, with their names.
            var matchId = match.Id;
            match = await _context.MatchedMatches.AsNoTrackingWithIdentityResolution()
                .WithPlayerNames()
                .SingleAsync(m => m.Id == matchId);
            var kickable = match.PlayersStillIn()
                .Select(x => x.User)
                .ToArray();
            var message = CreateVoteMessage(match.Id, kickable);
            // The match's own count (its players, with their names, and winner votes loaded)
            var votes = match.CountedWinnerVotes.GroupBy(x => x.WinnerVote).ToList();
            if (votes.Count > 0)
            {
                message.AddEmbeds([new()
                {
                    Title = "Votes",
                    Description = $"You need a majority of at least {match.VotesNeeded} votes",
                }]);
            }
            foreach (var voteGroup in votes)
            {
                var count = voteGroup.Count();
                message.AddEmbeds([new()
                    {
                    Title = $"{voteGroup.Key} ({count})",
                    Description = string.Join(", ", voteGroup.Select(x => x.MatchedPlayer.User.XboxUser?.Gamertag ?? x.MatchedPlayer.User.DiscordUser?.DiscordUsername ?? x.MatchedPlayer.User.Id.ToString())),
                    }]);
            }
            // The same row, read again: its ThreadID, checked above, is set once and never cleared (MatchedMatch.AttachThread)
            await _discordClient.ModifyMessageAsync(match.ThreadID!.Value, match.VoteMessageID!.Value, x =>
            {
                x.Content = message.Content;
                x.Components = message.Components;
                x.Embeds = message.Embeds ?? [];
            });
        }
    }

    private static string FormatDuration(DateTime date)
    {
        return $"<t:{date.ToUnix()}:R>";
    }

    private static async Task<MessageProperties> CreateQueueMessage(QueuedPlayer[] queuePlayers, MatchedMatch[] activeMatches, GrifballContext grifballContext)
    {
        //var join = new ButtonProperties("join_queue", "Join Queue", new EmojiProperties(1365830914873098341), ButtonStyle.Success);
        var join = new ButtonProperties(DiscordButtonContants.JoinQueue, "Join Queue", EmojiProperties.Standard("✅"), ButtonStyle.Success);
        var leave = new ButtonProperties(DiscordButtonContants.LeaveQueue, "Leave Queue", EmojiProperties.Standard("❌"), ButtonStyle.Danger);
        var gt = new ButtonProperties(DiscordButtonContants.SetGamertag, "Verify Gamertag", ButtonStyle.Primary);

        ActionRowProperties actionRow = new([join, leave, gt]);

        var queueEmbed = new EmbedProperties()
        {
            Title = QueueEmbedTitle,
            Description = $"{queuePlayers.Length} players in queue",
            Color = new Color(88, 101, 242), // Blue
        };

        if (queuePlayers.Length > 0)
        {
            var ranks = await grifballContext.Ranks
                .OrderBy(x => x.MmrThreshold)
                .ToArrayAsync();

            var map = queuePlayers.Select((player, index) =>
            {
                var waitTime = FormatDuration(player.JoinedAt);
                var rank = GetPlayerRank(player.User, ranks);
                // TODO: figure out emoji or img?
                if (rank is null)
                    return $"{index + 1}. {player.ToDisplayName()} (MMR: {player.User.MMR}) = Queued {waitTime}";
                else 
                    return $"{index + 1}. {player.ToDisplayName()} [{rank.Name}] (MMR: {player.User.MMR}) = Queued {waitTime}";
            });

            queueEmbed.AddFields(new EmbedFieldProperties()
            {
                Name = "Players in Queue",
                Value = string.Join("\n", map),
            });
        }

        var matchEmbeds = new List<EmbedProperties>();
        
        if (activeMatches.Length > 0)
        {
            var matchesSummaryEmbed = new EmbedProperties()
            {
                Color = new Color(87, 242, 135), // green
                Title = "Active Matches",
                Description = $"{activeMatches.Length} active matches",
            };
            matchEmbeds.Add(matchesSummaryEmbed);
        }
        

        foreach(var match in activeMatches)
        {
            var matchDuration = FormatDuration(match.StartedAt);
            var matchEmbed = new EmbedProperties()
            {
                Color = new Color(59, 165, 92), // orange
                Title = $"Match #{match.Id}",
                Description = $"Duration: {matchDuration}",
                Footer = new EmbedFooterProperties()
                {
                    Text = $"Use /endmatch {match.Id} to Eagle|Cobra to end this match",
                },
            };

            var team = match.HomeTeam;
            var players = team.Players.Select(player => $"{player.ToDisplayName()} (MMR: {player.User.MMR})");
            var str = string.Join("\n", players);
            matchEmbed.AddFields(new EmbedFieldProperties()
            {
                Name = $"Home (Avg MMR: {team.Players.Average(x => x.User.MMR)})",
                Value = string.IsNullOrWhiteSpace(str) ? "No players" : str,
                Inline = true,
            });

            team = match.AwayTeam;
            players = team.Players.Select(player => $"{player.ToDisplayName()} (MMR: {player.User.MMR})");
            str = string.Join("\n", players);
            matchEmbed.AddFields(new EmbedFieldProperties()
            {
                Name = $"Away (Avg MMR: {team.Players.Average(x => x.User.MMR)})",
                Value = string.IsNullOrWhiteSpace(str) ? "No players" : str,
                Inline = true,
            });

            matchEmbeds.Add(matchEmbed);
        }

        return new MessageProperties()
        {
            Content = QueueEmbedTitle,
            Embeds = matchEmbeds.Prepend(queueEmbed).ToArray(),
            Components = [actionRow],
        };
    }

    private static Rank? GetPlayerRank(Domain.Players.User player, Rank[] ranks)
    {
        if (ranks.Length == 0)
            return null;
        // Find the highest rank that the player qualifies for based on their MMR
        var ordered = ranks.OrderByDescending(x => x.MmrThreshold);
        return ordered.FirstOrDefault(rank => player.MMR >= rank.MmrThreshold) ?? ordered.LastOrDefault()
            ?? throw new Exception("There are no ranks");
    }

    // We must refresh queue display when queue event is update, match event is updated, or match event is ended
    // currently have it hooked to player joining / leaving the queue...
}
