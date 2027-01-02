using GrifballWebApp.Application.Chat;

namespace GrifballWebApp.Server;

/// <summary>
/// What the chat is doing (<see cref="ChatStatus"/>), shown in the Discord reply being written: the reply's message until the
/// answer starts, a last line under the text once it has. Sent only when the line changes (Discord limits how often a message
/// is edited), and never kept: the next text, or the finished reply, takes its place.
/// </summary>
internal sealed class DiscordStatusLine(NetCord.Rest.RestMessage question, ILogger log)
{
    /// <summary>Discord's small gray text, which sets the line apart from an answer.</summary>
    private const string Small = "-# ";

    /// <summary>The longest Discord message.</summary>
    private const int MaxMessageLength = 2000;

    /// <summary>The line to show; null once the answer's text has come.</summary>
    private string? _line;

    /// <summary>The line last sent, shown or refused: each is tried once.</summary>
    private string? _sent;

    /// <summary>The line the reply's message shows now; null: none.</summary>
    public string? Showing { get; private set; }

    public void Set(string line) => _line = line;

    /// <summary>The answer's text came: no line now. Whether the message still shows one, so it must be edited at once.</summary>
    public bool Clear()
    {
        var shown = Showing is not null;
        _line = null;
        _sent = null;
        Showing = null;
        return shown;
    }

    /// <summary>
    /// The line put in the reply: <paramref name="reply"/> edited (sent, when there is none yet) to <paramref name="answer"/> so
    /// far with the line under it. The message as it is then. A Discord failure is logged: the answer matters, not this.
    /// </summary>
    public async Task<NetCord.Rest.RestMessage?> ShowAsync(NetCord.Rest.RestMessage? reply, string answer)
    {
        if (_line is not { } line || line == _sent)
            return reply;
        var content = string.IsNullOrWhiteSpace(answer) ? Small + line : $"{answer.TrimEnd()}\n{Small}{line}";
        if (content.Length > MaxMessageLength)
            return reply;
        _sent = line;
        try
        {
            var sent = reply is null ? await question.ReplyAsync(content) : await reply.ModifyAsync(x => x.WithContent(content));
            Showing = line;
            return sent;
        }
        catch (Exception e)
        {
            log.LogWarning(e, "Could not show the chat's status in its reply to Discord message {MessageId}", question.Id);
            return reply;
        }
    }

    /// <summary>
    /// <paramref name="message"/> of the bot's without a status line left at its end (a reply the process died in the middle of):
    /// empty when that was all of it.
    /// </summary>
    public static string Without(string message)
    {
        var start = message.LastIndexOf('\n') + 1;
        var last = message[start..];
        return last.StartsWith(Small, StringComparison.Ordinal) && ChatStatus.IsLine(last[Small.Length..]) ? message[..start].TrimEnd() : message;
    }
}
