using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Tools;

namespace GrifballWebApp.Server.Test;

[TestFixture]
public class SeasonRowUnitTests
{
    [Test]
    public void ARow_NamesTheWinners_WithoutTheirRosters()
    {
        var season = new SeasonListItemDto
        {
            SeasonID = 3,
            SeasonName = "Spring",
            Champions = [new() { Tier = "Pro", TeamID = 7, TeamName = "Alpha", Roster = [new() { UserID = 1, Gamertag = "CaptainGT" }] }],
        };

        var row = SeasonRow.Of(season);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(row.SeasonID, Is.EqualTo(3));
            Assert.That(row.Champions, Is.EqualTo(new[] { new SeasonWinner("Pro", 7, "Alpha") }));
            Assert.That(System.Text.Json.JsonSerializer.Serialize(row), Does.Not.Contain("CaptainGT"));
        }
    }
}
