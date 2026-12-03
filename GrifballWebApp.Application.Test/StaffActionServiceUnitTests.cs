using GrifballWebApp.Application.Audit;
using GrifballWebApp.Application.Dtos;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Players;

namespace GrifballWebApp.Application.Test;

/// <summary>The staff audit log's page: newest first, a page at a time, with the name the site shows for who made each entry.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
internal sealed class StaffActionServiceUnitTests : ApplicationDbContextTests
{
    private static readonly DateTime Start = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    private async Task<User> StaffMember(string displayName)
    {
        var user = User.Seed(userName: displayName.ToLowerInvariant() + "-login", displayName: displayName);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        return user;
    }

    [Test]
    public async Task List_IsNewestFirst_WithTheNameTheSiteShowsForTheStaffMember()
    {
        var staff = await StaffMember("Commish");
        Context.StaffActions.AddRange(
            StaffAction.Record(staff.Id, Start, "Season created", "Winter", "/season/1"),
            StaffAction.Record(staff.Id, Start.AddMinutes(5), "Match decided", "Match 4"));
        await Context.SaveChangesAsync();

        var page = await new StaffActionService(Context).List(new PaginationFilter());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.TotalCount, Is.EqualTo(2));
            Assert.That(page.Results.Select(a => a.Action), Is.EqualTo(new List<string> { "Match decided", "Season created" }));
            Assert.That(page.Results.Select(a => a.ActorName), Is.All.EqualTo("Commish"), "Never the login name");
            Assert.That(page.Results.Select(a => a.Link), Is.EqualTo(new[] { null, "/season/1" }));
            Assert.That(page.Results[1], Has.Property(nameof(StaffActionDto.OccurredAt)).EqualTo(Start).And.Property(nameof(StaffActionDto.Summary)).EqualTo("Winter"));
        }
    }

    [Test]
    public async Task List_ReplacesEachUserIdInASummaryWithTheNameTheSiteShows_AndLeavesThoseWithNoName()
    {
        var staff = await StaffMember("Commish");
        var ada = await StaffMember("Ada");
        var grace = await StaffMember("Grace");
        var nameless = User.Seed(userName: "nameless-login");
        Context.Users.Add(nameless);
        await Context.SaveChangesAsync();
        Context.StaffActions.AddRange(
            StaffAction.Record(staff.Id, Start, "Users merged", $"Merged User #{ada.Id} into User #{grace.Id}; kept User #9999, User #12345678901234567890 and User #{nameless.Id} as they are"),
            StaffAction.Record(staff.Id, Start.AddMinutes(1), "Strike given", $"User #{ada.Id}: alt of User {grace.Id}"));
        await Context.SaveChangesAsync();

        var page = await new StaffActionService(Context).List(new PaginationFilter());

        // Newest first
        Assert.That(page.Results.Select(a => a.Summary), Is.EqualTo(new[]
        {
            $"Ada: alt of User {grace.Id}", // What staff typed is never rewritten: only the log's own labels
            $"Merged Ada into Grace; kept User #9999, User #12345678901234567890 and User #{nameless.Id} as they are",
        }));
    }

    [Test]
    public async Task List_GivesOnePageAtATime_AndCountsAll()
    {
        var staff = await StaffMember("Commish");
        Context.StaffActions.AddRange(Enumerable.Range(0, 5).Select(i => StaffAction.Record(staff.Id, Start.AddMinutes(i), "Season edited", $"Edit {i}")));
        await Context.SaveChangesAsync();
        var service = new StaffActionService(Context);

        var second = await service.List(new PaginationFilter(2, 2));
        var last = await service.List(new PaginationFilter(3, 2));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(second.TotalCount, Is.EqualTo(5));
            Assert.That(second.Results.Select(a => a.Summary), Is.EqualTo(new List<string> { "Edit 2", "Edit 1" }));
            Assert.That(last.Results.Select(a => a.Summary), Is.EqualTo(new List<string> { "Edit 0" }));
        }
    }

    [Test]
    public async Task List_AnAbsurdPageNumber_IsAnEmptyPage_NotAnError()
    {
        var staff = await StaffMember("Commish");
        Context.StaffActions.Add(StaffAction.Record(staff.Id, Start, "Season edited", "Edit"));
        await Context.SaveChangesAsync();

        var page = await new StaffActionService(Context).List(new PaginationFilter(int.MaxValue, 250));

        Assert.That((page.TotalCount, page.Results), Is.EqualTo((1, Array.Empty<StaffActionDto>())));
    }

    [Test]
    public async Task List_OfAnEmptyLog_IsAnEmptyPage()
    {
        var page = await new StaffActionService(Context).List(new PaginationFilter());

        Assert.That((page.TotalCount, page.Results), Is.EqualTo((0, Array.Empty<StaffActionDto>())));
    }

    [Test]
    public async Task List_EntriesOfOneMoment_KeepTheirOrder_NewestWrittenFirst()
    {
        var staff = await StaffMember("Commish");
        Context.StaffActions.AddRange(StaffAction.Record(staff.Id, Start, "Season edited", "first"), StaffAction.Record(staff.Id, Start, "Season edited", "second"));
        await Context.SaveChangesAsync();

        var page = await new StaffActionService(Context).List(new PaginationFilter());

        Assert.That(page.Results.Select(a => a.Summary), Is.EqualTo(new List<string> { "second", "first" }));
    }
}
