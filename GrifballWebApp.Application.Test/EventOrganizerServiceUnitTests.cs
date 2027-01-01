using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Test;

[TestFixture]
internal sealed class EventOrganizerServiceUnitTests : ApplicationDbContextTests
{
    private const int HaloInfiniteGameVersionID = 6;
    private EventOrganizerService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _service = new EventOrganizerService(Context);
    }

    private static SeasonDto NewSeasonDto(string name = "New Season") => new()
    {
        SeasonName = name,
        GameVersionID = HaloInfiniteGameVersionID,
        SignupsOpen = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        PublicAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        SignupsClose = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc),
        DraftStart = new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc),
        SeasonStart = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
        SeasonEnd = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
    };

    [Test]
    public async Task GetSeasons_ReturnsSignupCount()
    {
        var season = Season.Seed(seasonName: "S1", seasonID: 1);
        Context.Seasons.Add(season);
        Context.Users.Add(Domain.Players.User.Seed(userName: "signer", id: 1));
        Context.Add(SeasonSignup.Seed(1, 1));
        await Context.SaveChangesAsync();

        var seasons = await _service.GetSeasons();

        Assert.That(seasons, Has.Count.EqualTo(1));
        Assert.That(seasons[0].SignupsCount, Is.EqualTo(1));
    }

    [Test]
    public async Task GetSeason_NotFound_ReturnsNull()
    {
        var season = await _service.GetSeason(999);

        Assert.That(season, Is.Null);
    }

    [Test]
    public async Task GetSeason_Found_ReturnsDto()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "S1", seasonID: 1, leagueID: League.DefaultLeagueID));
        await Context.SaveChangesAsync();

        var season = await _service.GetSeason(1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season!.SeasonID, Is.EqualTo(1));
            Assert.That(season.SeasonName, Is.EqualTo("S1"));
            Assert.That(season.LeagueID, Is.EqualTo(League.DefaultLeagueID));
        }
    }

    [Test]
    public async Task UpsertSeason_NewWithoutGameVersion_Throws()
    {
        var dto = NewSeasonDto();
        dto.GameVersionID = null;

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        Assert.That(ex!.Message, Is.EqualTo("Choose the game the season is played on."));
    }

    [Test]
    public async Task UpsertSeason_BadSchedule_Throws()
    {
        var dto = NewSeasonDto();
        dto.SeasonEnd = dto.SeasonStart.AddDays(-1);

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        Assert.That(ex!.Message, Is.EqualTo("The season can't end before it starts."));
    }

    [Test]
    public async Task UpsertSeason_SignupsCloseBeforeTheyOpen_Throws()
    {
        var dto = NewSeasonDto();
        dto.SignupsClose = dto.SignupsOpen.AddDays(-1);

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Is.EqualTo("Signups can't close before they open."));
            Assert.That(await Context.Seasons.AnyAsync(s => s.SeasonName == dto.SeasonName), Is.False);
        }
    }

    [Test]
    public async Task UpsertSeason_SignupsClosingAfterTheDraftStarts_Throws()
    {
        var dto = NewSeasonDto();
        dto.SignupsClose = dto.DraftStart.AddMinutes(1);

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Is.EqualTo("Signups must close before the draft starts, or as it starts."));
            Assert.That(await Context.Seasons.AnyAsync(s => s.SeasonName == dto.SeasonName), Is.False);
        }
    }

    [Test]
    public async Task UpsertSeason_SignupsClosingAsTheDraftStarts_IsSaved()
    {
        var dto = NewSeasonDto();
        dto.SignupsClose = dto.DraftStart;

        var id = await _service.UpsertSeason(dto);

        Assert.That(id, Is.GreaterThan(0));
    }

    [Test]
    public async Task UpsertSeason_EditingASeasonSavedWithLateSignups_NeedsTheDatesFixedToSave()
    {
        var dto = NewSeasonDto();
        dto.SeasonID = await _service.UpsertSeason(dto);
        var saved = await Context.Seasons.SingleAsync(s => s.SeasonID == dto.SeasonID);
        saved.ScheduleSeeded(dto.SignupsOpen, dto.DraftStart.AddDays(3), dto.DraftStart, dto.SeasonStart, dto.SeasonEnd);
        await Context.SaveChangesAsync();
        dto.SeasonName = "Renamed";
        dto.SignupsClose = dto.DraftStart.AddDays(3);

        var refused = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        dto.SignupsClose = dto.DraftStart;
        await _service.UpsertSeason(dto);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused!.Message, Does.StartWith("Signups must close before the draft starts"));
            Assert.That((await Context.Seasons.AsNoTracking().SingleAsync(s => s.SeasonID == dto.SeasonID)).SeasonName, Is.EqualTo("Renamed"));
        }
    }

    [Test]
    public async Task UpsertSeason_DraftAfterTheSeasonStarts_Throws()
    {
        var dto = NewSeasonDto();
        dto.DraftStart = dto.SeasonStart.AddDays(1);

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Is.EqualTo("The draft can't start after the season does."));
            Assert.That(await Context.Seasons.AnyAsync(s => s.SeasonName == dto.SeasonName), Is.False);
        }
    }

    [Test]
    public async Task UpsertSeason_UnknownFormat_Throws()
    {
        var dto = NewSeasonDto();
        dto.Format = (SeasonFormat)999;

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Is.EqualTo("That season format doesn't exist."));
            Assert.That(await Context.Seasons.AnyAsync(s => s.SeasonName == dto.SeasonName), Is.False);
        }
    }

    [Test]
    public async Task UpsertSeason_CopyAvailabilityAndSignups_TakesTheOtherSeasonsTimeslotsAndSignups()
    {
        var sourceId = await _service.UpsertSeason(NewSeasonDto("Source"));
        Context.Users.Add(Domain.Players.User.Seed(userName: "player", id: 1));
        var saturday = AvailabilityOption.Seed(dayOfWeek: DayOfWeek.Saturday, time: new TimeOnly(20, 0));
        var sunday = AvailabilityOption.Seed(dayOfWeek: DayOfWeek.Sunday, time: new TimeOnly(21, 0));
        var source = await Context.Seasons.Include(x => x.SeasonAvailability).SingleAsync(x => x.SeasonID == sourceId);
        source.SetAvailability([saturday, sunday]);
        Context.Add(SeasonSignup.Seed(sourceId, 1, teamName: "Crew", willCaptain: true));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var dto = NewSeasonDto("Target");
        dto.CopyFromSeasonID = sourceId;
        dto.CopyAvailability = true;
        dto.CopySignups = true;
        var targetId = await _service.UpsertSeason(dto);

        Context.ChangeTracker.Clear();
        var timeslots = await Context.Seasons.Where(x => x.SeasonID == targetId)
            .SelectMany(x => x.SeasonAvailability.Select(a => a.AvailabilityOptionID)).ToListAsync();
        var signup = await Context.SeasonSignups.SingleAsync(x => x.SeasonID == targetId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(timeslots, Is.EquivalentTo(new[] { saturday.AvailabilityOptionID, sunday.AvailabilityOptionID }));
            Assert.That((signup.UserID, signup.TeamName, signup.WillCaptain), Is.EqualTo((1, "Crew", true)));
            Assert.That(await Context.SeasonSignups.CountAsync(x => x.SeasonID == sourceId), Is.EqualTo(1), "the source keeps its own");
        }
    }

    [Test]
    public async Task UpsertSeason_CopyFromNoSuchSeason_ThrowsAndSavesNothing()
    {
        var dto = NewSeasonDto("Target");
        dto.CopyFromSeasonID = 999;
        dto.CopySignups = true;

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Is.EqualTo("Cannot copy from season 999, it was not found"));
            Assert.That(await Context.Seasons.AnyAsync(s => s.SeasonName == "Target"), Is.False);
        }
    }

    [Test]
    public async Task UpsertSeason_UnknownGameVersion_Throws()
    {
        var dto = NewSeasonDto();
        dto.GameVersionID = 999;

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        Assert.That(ex!.Message, Is.EqualTo("That game doesn't exist."));
    }

    [Test]
    public async Task UpsertSeason_UnknownLeague_Throws()
    {
        var dto = NewSeasonDto();
        dto.LeagueID = 999;

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        Assert.That(ex!.Message, Is.EqualTo("That league doesn't exist."));
    }

    [Test]
    public async Task UpsertSeason_NameTaken_Throws()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "Taken", seasonID: 1));
        await Context.SaveChangesAsync();
        var dto = NewSeasonDto("Taken");

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        Assert.That(ex!.Message, Does.Contain("already a season named"));
    }

    [Test]
    public async Task UpsertSeason_New_CreatesSeason()
    {
        var dto = NewSeasonDto();

        var seasonId = await _service.UpsertSeason(dto);

        Context.ChangeTracker.Clear();
        var saved = await Context.Seasons.SingleAsync(s => s.SeasonID == seasonId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.SeasonName, Is.EqualTo("New Season"));
            Assert.That(saved.GameVersionID, Is.EqualTo(HaloInfiniteGameVersionID));
            Assert.That(saved.SeasonStart, Is.EqualTo(dto.SeasonStart));
        }
    }

    [Test]
    public async Task UpsertSeason_NoSuchSeasonToEdit_Throws()
    {
        var dto = NewSeasonDto();
        dto.SeasonID = 999;

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        Assert.That(ex!.Message, Is.EqualTo("There is no such season"));
    }

    [Test]
    public async Task UpsertSeason_EditExisting_UpdatesFields()
    {
        var created = await _service.UpsertSeason(NewSeasonDto("Original"));
        var edit = NewSeasonDto("Renamed");
        edit.SeasonID = created;

        await _service.UpsertSeason(edit);

        Context.ChangeTracker.Clear();
        var saved = await Context.Seasons.SingleAsync(s => s.SeasonID == created);
        Assert.That(saved.SeasonName, Is.EqualTo("Renamed"));
    }

    [Test]
    public async Task UpsertSeason_ImportedSeason_RefusesEdit()
    {
        var imported = Season.Imported("src/1", "Archive Season", League.DefaultLeagueID, HaloInfiniteGameVersionID, "", "https://x", SeasonFormat.LeagueSeason);
        Context.Seasons.Add(imported);
        await Context.SaveChangesAsync();
        var dto = NewSeasonDto("Archive Season Renamed");
        dto.SeasonID = imported.SeasonID;

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));
        Assert.That(ex!.Message, Is.EqualTo(SeasonRefusedException.ImportedSeason));
    }

    [Test]
    public async Task UpsertSeason_CopyTeamsFromAnotherSeason_CopiesCaptain()
    {
        var sourceId = await _service.UpsertSeason(NewSeasonDto("Source"));
        Context.Users.Add(Domain.Players.User.Seed(userName: "captain", id: 1));
        var sourceTeam = Team.Drafted(sourceId, "Reclaimers", captainUserID: 1, captainOrder: 1);
        Context.Teams.Add(sourceTeam);
        await Context.SaveChangesAsync();
        sourceTeam.SetCaptain(1);
        await Context.SaveChangesAsync();

        var newDto = NewSeasonDto("Target");
        newDto.CopyFromSeasonID = sourceId;
        newDto.CopyTeams = true;
        var targetId = await _service.UpsertSeason(newDto);

        Context.ChangeTracker.Clear();
        var copiedTeam = await Context.Teams.Include(t => t.Captain).SingleAsync(t => t.SeasonID == targetId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(copiedTeam.TeamName, Is.EqualTo("Reclaimers"));
            Assert.That(copiedTeam.Captain!.UserID, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task UpsertSeason_CopyTeamsOverASeasonsOwn_TakesTheirTradesWithThem_AndSaysSo()
    {
        var sourceId = await _service.UpsertSeason(NewSeasonDto("Source"));
        var targetId = await _service.UpsertSeason(NewSeasonDto("Target"));
        foreach (var user in new[] { 1, 2, 3, 4 })
            Context.Users.Add(Domain.Players.User.Seed(userName: $"user{user}", id: user));
        async Task<Team> AddTeam(int seasonId, string name, int captain, int player)
        {
            var team = Team.Drafted(seasonId, name, captain, 1);
            team.Draft(player);
            Context.Teams.Add(team);
            await Context.SaveChangesAsync();
            team.SetCaptain(captain);
            await Context.SaveChangesAsync();
            return team;
        }
        await AddTeam(sourceId, "Reclaimers", 1, 2);
        var reds = await AddTeam(targetId, "Reds", 1, 2);
        var blues = await AddTeam(targetId, "Blues", 3, 4);
        var target = await Context.Seasons.SingleAsync(s => s.SeasonID == targetId);
        var trade = Trade.Offer(new TradeSeason(target, RostersOpen: true, ReachedPlayoffs: false, target.SeasonStart), reds, 2, blues, 4, 1).Trade!;
        Context.Trades.Add(trade);
        await Context.SaveChangesAsync();

        var dto = NewSeasonDto("Target");
        dto.SeasonID = targetId;
        dto.CopyFromSeasonID = sourceId;
        dto.CopyTeams = true;
        await _service.UpsertSeason(dto);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.Trades.AnyAsync(), Is.False);
            Assert.That(((IHasDomainEvents)trade).DomainEvents.OfType<TradeRemoved>().Count(), Is.EqualTo(1), "so its lists update and its post ends");
            Assert.That(await Context.Teams.Where(t => t.SeasonID == targetId).Select(t => t.TeamName).ToListAsync(), Is.EqualTo(new List<string> { "Reclaimers" }));
        }
    }

    [Test]
    public async Task UpsertSeason_CopyTeamsWhileAwardVotingIsOpen_IsRefused_AndTheTradesStay()
    {
        var (dto, season, _) = await CopyOverTeamsWithATrade();
        season.SetUpVoting("MVP", AwardCandidates.Player);
        season.OpenVoting(DateTime.UtcNow.AddDays(1), DateTime.UtcNow);
        await Context.SaveChangesAsync();

        var refused = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(dto));

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused!.Message, Does.StartWith("Award voting is open"));
            Assert.That(await Context.Trades.CountAsync(), Is.EqualTo(1));
            Assert.That(await Context.Teams.CountAsync(t => t.SeasonID == dto.SeasonID), Is.EqualTo(2));
        }
    }

    [Test]
    public async Task UpsertSeason_CopyTeamsOnceTheVotesAreCounted_TakesTheVotesForTheTeamsWithTheTrades()
    {
        var (dto, season, reds) = await CopyOverTeamsWithATrade();
        var roll = new VotingRoll(new Dictionary<int, VotingPlayer> { [1] = new("user1", reds) }, new Dictionary<int, Team> { [reds.TeamID] = reds });
        season.SetUpVoting("Best Team", AwardCandidates.Team);
        season.OpenVoting(DateTime.UtcNow.AddDays(1), DateTime.UtcNow);
        season.CastVote(1, "Best Team", null, reds.TeamID, roll, DateTime.UtcNow);
        season.CloseVoting(DateTime.UtcNow, roll);
        await Context.SaveChangesAsync();
        // Staff take the winner off, so no award names the team that goes
        season.RemoveAward("Best Team");
        await Context.SaveChangesAsync();

        await _service.UpsertSeason(dto);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.Set<SeasonAwardVote>().CountAsync(), Is.Zero);
            Assert.That(await Context.Trades.AnyAsync(), Is.False);
        }
    }

    /// <summary>A season with two teams and an open trade between them, and the edit that copies another season's team over them.</summary>
    private async Task<(SeasonDto Dto, Season Target, Team Reds)> CopyOverTeamsWithATrade()
    {
        var sourceId = await _service.UpsertSeason(NewSeasonDto("Source"));
        var targetId = await _service.UpsertSeason(NewSeasonDto("Target"));
        foreach (var user in new[] { 1, 2, 3, 4 })
            Context.Users.Add(Domain.Players.User.Seed(userName: $"user{user}", id: user));
        async Task<Team> AddTeam(int seasonId, string name, int captain, int player)
        {
            var team = Team.Drafted(seasonId, name, captain, 1);
            team.Draft(player);
            Context.Teams.Add(team);
            await Context.SaveChangesAsync();
            team.SetCaptain(captain);
            await Context.SaveChangesAsync();
            return team;
        }
        await AddTeam(sourceId, "Reclaimers", 1, 2);
        var reds = await AddTeam(targetId, "Reds", 1, 2);
        var blues = await AddTeam(targetId, "Blues", 3, 4);
        var target = await Context.Seasons.Include(s => s.Awards).Include(s => s.Ballots).ThenInclude(b => b.Votes).SingleAsync(s => s.SeasonID == targetId);
        Context.Trades.Add(Trade.Offer(new TradeSeason(target, RostersOpen: true, ReachedPlayoffs: false, target.SeasonStart), reds, 2, blues, 4, 1).Trade!);
        await Context.SaveChangesAsync();

        var dto = NewSeasonDto("Target");
        dto.SeasonID = targetId;
        dto.CopyFromSeasonID = sourceId;
        dto.CopyTeams = true;
        return (dto, target, reds);
    }

    private const string RulesText = """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Test text"}]}]}""";

    [Test]
    public async Task UpsertSeason_CopyRulesFromAnotherSeason_StartsADraftOfItsOwn()
    {
        var sourceId = await _service.UpsertSeason(NewSeasonDto("Source"));
        Context.SeasonRules.Add(SeasonRules.Draft(sourceId, RulesText));
        await Context.SaveChangesAsync();

        var newDto = NewSeasonDto("Target");
        newDto.CopyFromSeasonID = sourceId;
        newDto.CopyRules = true;
        var targetId = await _service.UpsertSeason(newDto);

        Context.ChangeTracker.Clear();
        var copied = await Context.SeasonRules.SingleAsync(r => r.SeasonID == targetId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((copied.Content, copied.IsPublished), Is.EqualTo((RulesText, false)));
            Assert.That(await Context.SeasonRules.CountAsync(), Is.EqualTo(2), "The source keeps its own");
        }
    }

    [Test]
    public async Task UpsertSeason_CopyRulesFromASeasonWithNone_SavesTheSeason_AndCopiesNothing()
    {
        var sourceId = await _service.UpsertSeason(NewSeasonDto("Source"));
        var newDto = NewSeasonDto("Target");
        newDto.CopyFromSeasonID = sourceId;
        newDto.CopyRules = true;
        newDto.CopyAvailability = true;

        var targetId = await _service.UpsertSeason(newDto);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.Seasons.AnyAsync(s => s.SeasonID == targetId), Is.True);
            Assert.That(await Context.SeasonRules.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task UpsertSeason_CopyRulesOverRulesTheSeasonHas_IsRefusedUnlessToldToReplaceThem()
    {
        var sourceId = await _service.UpsertSeason(NewSeasonDto("Source"));
        var targetId = await _service.UpsertSeason(NewSeasonDto("Target"));
        Context.SeasonRules.Add(SeasonRules.Draft(sourceId, RulesText.Replace("Test text", "Their text", StringComparison.Ordinal)));
        var own = SeasonRules.Draft(targetId, RulesText);
        own.Publish(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Context.SeasonRules.Add(own);
        await Context.SaveChangesAsync();
        var edit = NewSeasonDto("Target");
        edit.SeasonID = targetId;
        edit.CopyFromSeasonID = sourceId;
        edit.CopyRules = true;

        var refused = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.UpsertSeason(edit));
        Context.ChangeTracker.Clear();
        var kept = await Context.SeasonRules.AsNoTracking().SingleAsync(r => r.SeasonID == targetId);
        edit.ReplaceRules = true;
        await _service.UpsertSeason(edit);
        Context.ChangeTracker.Clear();
        var replaced = await Context.SeasonRules.AsNoTracking().SingleAsync(r => r.SeasonID == targetId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused!.Message, Is.EqualTo(EventOrganizerService.RulesWouldBeReplaced));
            Assert.That((kept.Content, kept.IsPublished), Is.EqualTo((RulesText, true)), "Nothing was replaced");
            Assert.That((replaced.Content, replaced.IsPublished), Is.EqualTo((RulesText.Replace("Test text", "Their text", StringComparison.Ordinal), false)));
        }
    }

    [Test]
    public async Task UpsertSeason_CopyRulesNotTicked_CopiesNoRules()
    {
        var sourceId = await _service.UpsertSeason(NewSeasonDto("Source"));
        Context.SeasonRules.Add(SeasonRules.Draft(sourceId, RulesText));
        await Context.SaveChangesAsync();
        var newDto = NewSeasonDto("Target");
        newDto.CopyFromSeasonID = sourceId;
        newDto.CopyAvailability = true;

        await _service.UpsertSeason(newDto);

        Assert.That(await Context.SeasonRules.CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task GetGameVersions_ReturnsSeededVersions()
    {
        var versions = await _service.GetGameVersions();

        Assert.That(versions.Select(v => v.GameVersionID), Does.Contain(HaloInfiniteGameVersionID));
    }

    [Test]
    public async Task GetLeagues_ReturnsSeededLeagues()
    {
        var leagues = await _service.GetLeagues();

        Assert.That(leagues.Select(l => l.LeagueID), Does.Contain(League.DefaultLeagueID));
    }
}
