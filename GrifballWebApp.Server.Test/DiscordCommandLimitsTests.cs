using System.Net;
using System.Text;
using System.Text.Json;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

namespace GrifballWebApp.Server.Test;

/// <summary>
/// Discord's limits on application commands, held against what registration really sends: the server's modules go
/// through NetCord's <see cref="ApplicationCommandServiceManager"/> (as the host does on startup) and the bulk overwrite
/// request is read back. Discord refuses the whole request, and so the app fails to start, if one command breaks a limit.
/// <para>
/// A command's 8000 characters are its name and description and those of every subcommand group, subcommand, option and
/// choice under it, plus choice values; for a localized field only the longest of it and its localizations counts.
/// https://docs.discord.com/developers/interactions/application-commands
/// </para>
/// </summary>
[TestFixture]
public class DiscordCommandLimitsTests
{
    private const int MaxCommandCharacters = 8000;
    private const int MaxSlashCommands = 100;
    private const int MaxUserCommands = 15;
    private const int MaxOptions = 25;
    private const int MaxChoices = 25;
    private const int MaxName = 32;
    private const int MaxDescription = 100;
    private const int MaxChoiceText = 100;

    private const int SlashType = 1;
    private const int UserType = 2;

    private List<JsonElement> _commands = [];

    [OneTimeSetUp]
    public async Task Register()
    {
        var assembly = typeof(GrifballWebApp.Server.Program).Assembly;
        var slash = new ApplicationCommandService<ApplicationCommandContext, AutocompleteInteractionContext>();
        slash.AddModules(assembly);
        var user = new ApplicationCommandService<UserCommandContext>();
        user.AddModules(assembly);

        var manager = new ApplicationCommandServiceManager();
        manager.AddService(slash);
        manager.AddService(user);

        using var handler = new CaptureRegistration();
        using var rest = new RestClient(new RestClientConfiguration { RequestHandler = handler });
        await manager.RegisterCommandsAsync(rest, 1);

        using var body = JsonDocument.Parse(handler.Body!);
        _commands = body.RootElement.EnumerateArray().Select(x => x.Clone()).ToList();
    }

    [Test]
    public void Commands_Should_FitDiscordsCharacterLimit()
    {
        var sizes = _commands.Select((command, index) => (index, name: Name(command), size: Characters(command))).ToList();
        var report = string.Join(Environment.NewLine, sizes.OrderByDescending(x => x.size).Select(x => $"[{x.index}] {x.name}: {x.size}"));
        TestContext.Out.WriteLine(report);

        Assert.That(sizes.Where(x => x.size > MaxCommandCharacters).Select(x => x.name), Is.Empty,
            $"Commands over {MaxCommandCharacters} characters. Every command:{Environment.NewLine}{report}");
    }

    [Test]
    public void Commands_Should_FitDiscordsCounts()
    {
        var slash = _commands.Count(x => Type(x) == SlashType);
        var user = _commands.Count(x => Type(x) == UserType);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(slash, Is.InRange(1, MaxSlashCommands));
            Assert.That(user, Is.InRange(1, MaxUserCommands));
            Assert.That(slash + user, Is.EqualTo(_commands.Count));
        }
    }

    [Test]
    public void OptionsAndChoices_Should_FitDiscordsLimits()
    {
        var broken = new List<string>();
        foreach (var command in _commands)
            Check(command, Name(command), described: Type(command) == SlashType, broken);

        Assert.That(broken, Is.Empty);
    }

    private static void Check(JsonElement node, string path, bool described, List<string> broken)
    {
        // User command names may hold spaces and capitals, with the same length limit
        if (Name(node).Length is 0 or > MaxName)
            broken.Add($"{path}: name must be 1-{MaxName} characters");
        if (described && Text(node, "description").Length is 0 or > MaxDescription)
            broken.Add($"{path}: description must be 1-{MaxDescription} characters");

        var choices = Children(node, "choices");
        if (choices.Count > MaxChoices)
            broken.Add($"{path}: {choices.Count} choices, at most {MaxChoices}");
        foreach (var choice in choices)
        {
            if (Name(choice).Length is 0 or > MaxChoiceText)
                broken.Add($"{path}: a choice name must be 1-{MaxChoiceText} characters");
            if (Value(choice).Length > MaxChoiceText)
                broken.Add($"{path}: a choice value must be at most {MaxChoiceText} characters");
        }

        var options = Children(node, "options");
        if (options.Count > MaxOptions)
            broken.Add($"{path}: {options.Count} options, at most {MaxOptions}");
        foreach (var option in options)
            Check(option, $"{path} {Name(option)}", described: true, broken);
    }

    private static int Characters(JsonElement node)
        => Longest(node, "name") + Longest(node, "description")
            + Children(node, "options").Sum(Characters)
            + Children(node, "choices").Sum(choice => Longest(choice, "name") + Value(choice).Length);

    private static int Longest(JsonElement node, string field)
    {
        var length = Text(node, field).Length;
        if (node.TryGetProperty($"{field}_localizations", out var localizations) && localizations.ValueKind == JsonValueKind.Object)
            length = localizations.EnumerateObject().Select(x => x.Value.GetString()!.Length).Append(length).Max();
        return length;
    }

    private static List<JsonElement> Children(JsonElement node, string field)
        => node.TryGetProperty(field, out var children) && children.ValueKind == JsonValueKind.Array
            ? children.EnumerateArray().ToList()
            : [];

    private static string Text(JsonElement node, string field)
        => node.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static string Name(JsonElement node) => Text(node, "name");

    private static string Value(JsonElement choice)
    {
        var value = choice.GetProperty("value");
        return value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
    }

    private static int Type(JsonElement command)
        => command.TryGetProperty("type", out var type) ? type.GetInt32() : SlashType;

    /// <summary>Keeps the registration request and answers it with no commands, so nothing reaches Discord.</summary>
    private sealed class CaptureRegistration : IRestRequestHandler
    {
        public string? Body { get; private set; }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]", Encoding.UTF8, "application/json") };
        }

        public void AddDefaultHeader(string name, IEnumerable<string> values) { }

        public void Dispose() { }
    }
}
