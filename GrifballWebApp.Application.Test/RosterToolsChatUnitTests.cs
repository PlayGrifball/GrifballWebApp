using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Application.Tools;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Test;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace GrifballWebApp.Application.Test;

/// <summary>The roster tools as a chat calls them (<see cref="GrifTools.AIFunctions"/>): a refused change gives its reason, not a hidden error.</summary>
[TestFixture]
internal sealed class RosterToolsChatUnitTests : ApplicationDbContextTests
{
    private static readonly string[] Names = ["add_player_to_roster", "remove_player_from_roster", "change_team_captain"];

    [Test]
    public async Task ARefusedChange_IsTheToolsResult_WithItsReason()
    {
        var season = Season.Seed(seasonName: "Winter").WithDates(seasonStart: DateTime.UtcNow.AddDays(-5), seasonEnd: DateTime.UtcNow.AddDays(30));
        var player = User.Seed(userName: "p", displayName: "P");
        Context.Seasons.Add(season);
        Context.Users.Add(player);
        await Context.SaveChangesAsync();
        var team = Team.Seed(teamName: "Reds", seasonID: season.SeasonID);
        Context.Teams.Add(team);
        await Context.SaveChangesAsync();
        await using var services = new ServiceCollection()
            .AddScoped<IApplicationDbContext>(_ => Context.NewContextLike())
            .AddSingleton(Substitute.For<IDatabaseLocks>())
            .AddSingleton(TimeProvider.System)
            .AddScoped<SeasonVisibility>()
            .AddScoped<RosterService>()
            .BuildServiceProvider();
        var tools = GrifTools.AIFunctions(services.GetRequiredService<IServiceScopeFactory>(), new ToolCaller(1, [SiteRoles.Commissioner]), Names, approveChanges: false).OfType<AIFunction>().ToList();
        async Task<string?> Call(string name, params (string Name, object Value)[] arguments)
            => (await tools.Single(t => t.Name == name).InvokeAsync(new AIFunctionArguments(arguments.ToDictionary(a => a.Name, a => (object?)a.Value))))?.ToString();

        var removed = await Call("remove_player_from_roster", ("teamID", team.TeamID), ("userID", player.Id), ("reason", "quit"));
        var captain = await Call("change_team_captain", ("teamID", team.TeamID), ("userID", player.Id));
        var added = await Call("add_player_to_roster", ("teamID", team.TeamID), ("userID", player.Id));
        var again = await Call("add_player_to_roster", ("teamID", team.TeamID), ("userID", player.Id));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(removed, Is.EqualTo("Refused: That player is not on the team"));
            Assert.That(captain, Is.EqualTo("Refused: That player is not on the team: a captain is one of its players"));
            Assert.That(added, Is.EqualTo($"The player is on the team. They hadn't signed up for this season. {RosterService.ClosedTheBoard}"), "The season has started with players unpicked: the first change closes the board");
            Assert.That(again, Is.EqualTo("Refused: That player is on the team already"));
        }
    }
}
