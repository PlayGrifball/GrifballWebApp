using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Rules;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Application.Test;

/// <summary>A season's rules text (<see cref="SeasonRulesService"/>): staff write, publish and copy it; everyone reads it once published.</summary>
[TestFixture]
internal sealed class SeasonRulesServiceTests : ApplicationDbContextTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));

    private SeasonRulesService Service => new(Context, _time);

    /// <summary>The write, publish and copy of someone who read the rules as they are now.</summary>
    private async Task<SeasonRulesDto> Write(int seasonID, string? content) => await Service.WriteAsync(seasonID, content, await VersionOf(seasonID));

    private async Task<SeasonRulesDto> Publish(int seasonID, bool published) => await Service.PublishAsync(seasonID, published, await VersionOf(seasonID));

    private async Task<SeasonRulesDto> Copy(int seasonID, int fromSeasonID) => await Service.CopyAsync(seasonID, fromSeasonID, await VersionOf(seasonID));

    private async Task<Guid?> VersionOf(int seasonID) => (await Service.GetAsync(seasonID, staff: true)).Version;

    private static string Doc(string text) => $$"""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"{{text}}"}]}]}""";

    private async Task<Season> AddSeason(string name)
    {
        var season = Season.Seed(seasonName: name);
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        return season;
    }

    [Test]
    public async Task Get_ShowsNothingForASeasonWithNoRules()
    {
        var season = await AddSeason("One");

        var anyone = await Service.GetAsync(season.SeasonID, staff: false);
        var staff = await Service.GetAsync(season.SeasonID, staff: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((anyone.Content, anyone.IsPublished), Is.EqualTo(((string?)null, false)));
            Assert.That((staff.Content, staff.IsPublished), Is.EqualTo(((string?)null, false)));
            Assert.That(await Service.HasPublishedAsync(season.SeasonID), Is.False);
        }
    }

    [Test]
    public async Task Write_SavesADraftOnlyStaffSee_UntilItIsPublished()
    {
        var season = await AddSeason("One");

        await Write(season.SeasonID, Doc("Test text"));
        var draftForAnyone = await Service.GetAsync(season.SeasonID, staff: false);
        var draftForStaff = await Service.GetAsync(season.SeasonID, staff: true);
        var hadWhileDraft = await Service.HasPublishedAsync(season.SeasonID);
        var published = await Publish(season.SeasonID, true);
        var publishedForAnyone = await Service.GetAsync(season.SeasonID, staff: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draftForAnyone.Content, Is.Null);
            Assert.That(draftForStaff.Content, Is.EqualTo(Doc("Test text")));
            Assert.That(hadWhileDraft, Is.False);
            Assert.That(published.PublishedAt, Is.EqualTo(_time.GetUtcNow().UtcDateTime));
            Assert.That((publishedForAnyone.Content, publishedForAnyone.IsPublished), Is.EqualTo((Doc("Test text"), true)));
            Assert.That(await Service.HasPublishedAsync(season.SeasonID), Is.True);
        }
    }

    [Test]
    public async Task Write_OverPublishedRules_ChangesThemForEveryone_AndUnpublishHidesThemAgain()
    {
        var season = await AddSeason("One");
        await Write(season.SeasonID, Doc("one"));
        await Publish(season.SeasonID, true);

        await Write(season.SeasonID, Doc("two"));
        var edited = await Service.GetAsync(season.SeasonID, staff: false);
        await Publish(season.SeasonID, false);
        var hidden = await Service.GetAsync(season.SeasonID, staff: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(edited.Content, Is.EqualTo(Doc("two")));
            Assert.That(hidden.Content, Is.Null);
        }
    }

    [Test]
    public async Task Write_RefusesWhatIsNotADocument_ASeasonThatIsNotThere_AndPublishingNothing()
    {
        var season = await AddSeason("One");
        var missing = await Assert.ThrowsAsync<SeasonRefusedException>(() => Write(season.SeasonID + 99, Doc("x")));
        var nothing = await Assert.ThrowsAsync<SeasonRefusedException>(() => Publish(season.SeasonID, true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => Write(season.SeasonID, "nonsense"), Throws.TypeOf<RichTextRuleException>());
            Assert.That(await Service.GetAsync(season.SeasonID, staff: true), Has.Property(nameof(SeasonRulesDto.Content)).Null, "Refused: nothing saved");
            Assert.That(missing!.Status, Is.EqualTo(404));
            Assert.That(nothing!.Message, Is.EqualTo("This season has no rules yet: write them first."));
        }
    }

    [Test]
    public async Task Copy_StartsASeasonsRulesFromAnothers_AsADraft_AndEditingOneNeverChangesTheOther()
    {
        var old = await AddSeason("Old");
        var next = await AddSeason("Next");
        await Write(old.SeasonID, Doc("old rules"));
        await Publish(old.SeasonID, true);

        var copy = await Copy(next.SeasonID, old.SeasonID);
        await Write(next.SeasonID, Doc("new rules"));
        await Publish(next.SeasonID, true);
        await Write(next.SeasonID, Doc("newer rules"));

        var oldAgain = await Service.GetAsync(old.SeasonID, staff: false);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((copy.Content, copy.IsPublished), Is.EqualTo((Doc("old rules"), false)));
            Assert.That(oldAgain.Content, Is.EqualTo(Doc("old rules")), "An old season keeps the rules it was played under");
            Assert.That(oldAgain.IsPublished, Is.True);
        }
    }

    [Test]
    public async Task Copy_OverRulesTheSeasonHas_TakesTheOthersAsADraft()
    {
        var old = await AddSeason("Old");
        var next = await AddSeason("Next");
        await Write(old.SeasonID, Doc("old rules"));
        await Write(next.SeasonID, Doc("mine"));
        await Publish(next.SeasonID, true);

        var copy = await Copy(next.SeasonID, old.SeasonID);

        Assert.That((copy.Content, copy.IsPublished), Is.EqualTo((Doc("old rules"), false)));
    }

    [Test]
    public async Task ASaveFromAVersionOthersHaveChanged_IsAConflict_AndChangesNothing()
    {
        var season = await AddSeason("One");
        var first = await Write(season.SeasonID, Doc("one"));
        await Service.WriteAsync(season.SeasonID, Doc("theirs"), first.Version);

        var write = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => Service.WriteAsync(season.SeasonID, Doc("mine"), first.Version));
        var publish = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => Service.PublishAsync(season.SeasonID, true, first.Version));
        var copyFrom = await AddSeason("Other");
        await Write(copyFrom.SeasonID, Doc("other"));
        var copy = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => Service.CopyAsync(season.SeasonID, copyFrom.SeasonID, first.Version));

        var now = await Service.GetAsync(season.SeasonID, staff: true);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(write!.Message, Does.StartWith("Someone else changed these rules."));
            Assert.That(publish, Is.Not.Null);
            Assert.That(copy, Is.Not.Null);
            Assert.That((now.Content, now.IsPublished), Is.EqualTo((Doc("theirs"), false)));
        }
    }

    [Test]
    public async Task AFirstDraft_WhenRulesAreThereAlready_IsAConflict()
    {
        var season = await AddSeason("One");
        await Write(season.SeasonID, Doc("theirs"));

        var conflict = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => Service.WriteAsync(season.SeasonID, Doc("mine"), null));

        Assert.That(conflict, Is.Not.Null);
    }

    [Test]
    public async Task EachChangeMakesANewVersion_AndPublishingTheRulesAsTheyAreNeedsNone()
    {
        var season = await AddSeason("One");
        var written = await Write(season.SeasonID, Doc("one"));
        var edited = await Write(season.SeasonID, Doc("two"));
        var published = await Service.PublishCurrentAsync(season.SeasonID, true);

        Assert.That(new[] { written.Version, edited.Version, published.Version }.Distinct().Count(), Is.EqualTo(3));
    }

    [Test]
    public async Task Copy_Refuses_ASeasonWithNoRules_AndASeasonFromItself()
    {
        var old = await AddSeason("Old");
        var next = await AddSeason("Next");
        await Write(next.SeasonID, Doc("mine"));

        var noRules = await Assert.ThrowsAsync<SeasonRefusedException>(() => Copy(next.SeasonID, old.SeasonID));
        var fromItself = await Assert.ThrowsAsync<SeasonRefusedException>(() => Copy(next.SeasonID, next.SeasonID));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(noRules!.Message, Is.EqualTo(SeasonRulesService.NoRulesToCopy));
            Assert.That(fromItself!.Message, Is.EqualTo(SeasonRulesService.CopyFromItself));
            Assert.That((await Service.GetAsync(next.SeasonID, staff: true)).Content, Is.EqualTo(Doc("mine")), "Refused: unchanged");
        }
    }
}

/// <summary>
/// Someone else's change landing while a save is on its way: the version a save is made against is the one of the row it changes, so
/// it is refused (409) and never silently replaces theirs. Only a lost race is a conflict; any other failed save stays a failure.
/// </summary>
[TestFixture]
internal sealed class SeasonRulesRaceTests : ApplicationDbContextTests
{
    private const string Text = """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Test text"}]}]}""";

    private readonly Racer _racer = new();
    private readonly FailingSave _failing = new();

    protected override IReadOnlyList<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor> Interceptors => [_racer, _failing];

    private SeasonRulesService Service => new(Context);

    private async Task<Season> AddSeason(string name)
    {
        var season = Season.Seed(seasonName: name);
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        return season;
    }

    private static string NewVersion() => Guid.NewGuid().ToString().ToUpperInvariant();

    [Test]
    public async Task ACopy_SomeoneElsesSaveLandsInTheMiddleOf_IsAConflict_NotAReplacementOfTheirText()
    {
        var target = await AddSeason("Target");
        var source = await AddSeason("Source");
        var own = await Service.WriteAsync(target.SeasonID, Text, null);
        await Service.WriteAsync(source.SeasonID, Text, null);
        _racer.RaceOnLaterReads(() => $"UPDATE \"SeasonRules\" SET \"Version\" = '{NewVersion()}' WHERE \"SeasonID\" = {target.SeasonID}");
        Context.ChangeTracker.Clear();

        var conflict = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => Service.CopyAsync(target.SeasonID, source.SeasonID, own.Version));

        Assert.That(conflict, Is.Not.Null);
    }

    [Test]
    public async Task ACopyIntoASeasonWithNoRules_ThatGetsAFirstDraftInTheMiddleOf_IsAConflict_NotAReplacementOfIt()
    {
        var target = await AddSeason("Target");
        var source = await AddSeason("Source");
        await Service.WriteAsync(source.SeasonID, Text, null);
        _racer.RaceOnLaterReads(() => $"INSERT OR IGNORE INTO \"SeasonRules\" (\"SeasonID\", \"Content\", \"PublishedAt\", \"Version\") VALUES ({target.SeasonID}, '{Text.Replace("'", "''")}', NULL, '{NewVersion()}')");
        Context.ChangeTracker.Clear();

        var conflict = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => Service.CopyAsync(target.SeasonID, source.SeasonID, null));

        Assert.That(conflict, Is.Not.Null);
    }

    [Test]
    public async Task TheSeasonFormsCopy_WhenTheSeasonGetsRulesInTheMiddleOf_IsAConflict_NotAReplacementOfThem()
    {
        var events = new EventOrganizerService(Context);
        var sourceID = await events.UpsertSeason(NewSeasonDto("Source"));
        var targetID = await events.UpsertSeason(NewSeasonDto("Target"));
        await Service.WriteAsync(sourceID, Text, null);
        // The reads of the rules: is there any to copy (1), the season's own (2), the source's (3): theirs land before the last
        _racer.RaceOnRead(3, () => $"INSERT OR IGNORE INTO \"SeasonRules\" (\"SeasonID\", \"Content\", \"PublishedAt\", \"Version\") VALUES ({targetID}, '{Text.Replace("'", "''")}', NULL, '{NewVersion()}')");
        Context.ChangeTracker.Clear();
        var edit = NewSeasonDto("Target");
        edit.SeasonID = targetID;
        edit.CopyFromSeasonID = sourceID;
        edit.CopyRules = true;

        var conflict = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => events.UpsertSeason(edit));

        Assert.That(conflict, Is.Not.Null);
    }

    private static SeasonDto NewSeasonDto(string name) => new()
    {
        SeasonName = name,
        GameVersionID = 6,
        SignupsOpen = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        PublicAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        SignupsClose = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc),
        DraftStart = new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc),
        SeasonStart = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
        SeasonEnd = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
    };

    [Test]
    public async Task TwoFirstDraftsAtOnce_AreAConflict_ForTheSecond()
    {
        var season = await AddSeason("One");
        _racer.BeforeSave = () => $"INSERT INTO \"SeasonRules\" (\"SeasonID\", \"Content\", \"PublishedAt\", \"Version\") VALUES ({season.SeasonID}, '{Text.Replace("'", "''")}', NULL, '{NewVersion()}')";

        var conflict = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => Service.WriteAsync(season.SeasonID, Text, null));

        Assert.That(conflict!.Message, Is.EqualTo("Someone else changed these rules. Nothing was saved."));
    }

    [Test]
    public async Task AFailedSave_ThatIsNotALostRace_StaysAFailure_ForAFirstDraftAndForAnEdit()
    {
        var season = await AddSeason("One");
        _failing.Fail = true;
        var firstDraft = await Assert.ThrowsAsync<Microsoft.EntityFrameworkCore.DbUpdateException>(() => Service.WriteAsync(season.SeasonID, Text, null));
        _failing.Fail = false;
        Context.ChangeTracker.Clear();
        var written = await Service.WriteAsync(season.SeasonID, Text, null);
        _failing.Fail = true;

        var edit = await Assert.ThrowsAsync<Microsoft.EntityFrameworkCore.DbUpdateException>(() => Service.WriteAsync(season.SeasonID, Text, written.Version));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstDraft, Is.Not.InstanceOf<SeasonRulesConflictException>());
            Assert.That(edit, Is.Not.InstanceOf<SeasonRulesConflictException>());
        }
    }

    /// <summary>Does what someone else's request would, at the moments a save of the rules is open to it.</summary>
    private sealed class Racer : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        private int _reads;
        private Func<string>? _beforeLaterReads;

        private int _raceAt;
        private Func<string>? _atRead;

        /// <summary>SQL to run before the n-th read of the rules from now on (the save's checks are behind by then).</summary>
        public void RaceOnRead(int n, Func<string> sql)
        {
            _reads = 0;
            _raceAt = n;
            _atRead = sql;
        }

        /// <summary>SQL to run before each read of the rules but the first (what the save checked is behind by then).</summary>
        public void RaceOnLaterReads(Func<string> sql)
        {
            _reads = 0;
            _beforeLaterReads = sql;
        }

        /// <summary>SQL to run just before the save of the rules goes to the database.</summary>
        public Func<string>? BeforeSave { get; set; }

        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            var text = command.CommandText;
            if (text.Contains("FROM \"SeasonRules\"", StringComparison.Ordinal))
            {
                ++_reads;
                if (_reads > 1 && _beforeLaterReads is not null)
                    await Run(command.Connection!, _beforeLaterReads(), cancellationToken);
                if (_reads == _raceAt && _atRead is not null)
                    await Run(command.Connection!, _atRead(), cancellationToken);
            }
            else if (BeforeSave is not null && text.StartsWith("INSERT INTO \"SeasonRules\"", StringComparison.Ordinal))
            {
                var sql = BeforeSave();
                BeforeSave = null;
                await Run(command.Connection!, sql, cancellationToken);
            }
            return result;
        }

        private static async Task Run(System.Data.Common.DbConnection connection, string sql, CancellationToken cancellationToken)
        {
            await using var other = connection.CreateCommand();
            other.CommandText = sql;
            await other.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private sealed class FailingSave : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public bool Fail { get; set; }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => Fail ? throw new Microsoft.EntityFrameworkCore.DbUpdateException("The database timed out.") : base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
