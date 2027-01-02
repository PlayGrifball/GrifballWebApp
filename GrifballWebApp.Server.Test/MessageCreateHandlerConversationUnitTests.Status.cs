using GrifballWebApp.Application.Chat;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace GrifballWebApp.Server.Test;

/// <summary>What the bot shows while a reply is on its way (<see cref="ChatStatus"/>), in the reply it is writing.</summary>
public partial class MessageCreateHandlerConversationUnitTests
{
    private const string ThinkingLine = "-# " + ChatStatus.Thinking;
    private const string TimeLine = "-# Checking the time…";
    private static readonly string[] ThinkingThenTimeThenAnswer = ["POST " + ThinkingLine, "PATCH " + TimeLine, "PATCH It is noon."];
    private static readonly string[] ThinkingThenGone = ["POST " + ThinkingLine, "DELETE"];
    private static readonly string[] ThinkingThenWhy = ["POST " + ThinkingLine, "PATCH " + GrifChat.TookTooLong];
    private static readonly string[] PreambleThenTimeThenAnswer = ["POST Let me look.\n" + TimeLine, "PATCH Let me look. Noon."];
    private static readonly string[] PreambleThenTimeThenText = ["POST Let me look.\n" + TimeLine, "PATCH Let me look."];
    private static readonly LogLevel[] OneError = [LogLevel.Error];
    private static readonly LogLevel[] WarningThenError = [LogLevel.Warning, LogLevel.Error];
    private static readonly string[] NoonAnswer = ["It is noon."];
    private static readonly string[] HelloThenTheQuestion = ["Earlier answer", "hello"];

    /// <summary>What was sent to Discord: each request's method, and the content it set.</summary>
    private List<string> Sent()
        => _discord.Requests.Select(r => r.Method == HttpMethod.Delete ? "DELETE" : $"{r.Method} {Content(r)}").ToList();

    private static string Content(FakeRestRequestHandler.RecordedRequest request)
        => request.Json.RootElement.TryGetProperty("content", out var content) ? content.GetString() ?? "" : "";

    /// <summary>Waits for a request setting <paramref name="content"/>, moving the clock on meanwhile: the status line waits on it.</summary>
    private async Task Shown(string content)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _discord.OnRequest = request =>
        {
            if (Content(request) == content)
                shown.TrySetResult();
        };
        if (_discord.Requests.Any(r => Content(r) == content))
            return;
        while (!shown.Task.IsCompleted)
        {
            timeout.Token.ThrowIfCancellationRequested();
            _time.Advance(MessageCreateHandler.StatusDelay);
            await Task.WhenAny(shown.Task, Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token));
        }
    }

    [Test]
    public async Task HandleAsync_ASlowReply_ShowsThinking_ThenEachTool_ThenTheAnswerInItsPlace()
    {
        var model = new ScriptedChatClient((TimeSpan.Zero, "It is noon."))
        {
            BeforeReply = async options =>
            {
                await Shown(ThinkingLine);
                await Tool(options, "get_current_time").InvokeAsync(new AIFunctionArguments());
                await Shown(TimeLine);
            },
        };

        await Handler(model).HandleAsync(MessageToTheBot());

        AssertNothingLogged();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Sent(), Is.EqualTo(ThinkingThenTimeThenAnswer));
            Assert.That(await SavedReplies(), Is.EqualTo(NoonAnswer), "the status is no part of the conversation");
        }
    }

    [Test]
    public async Task HandleAsync_AToolAfterSomeText_ShowsItsLineUnderTheText()
    {
        var calls = 0;
        var model = new ScriptedChatClient((TimeSpan.Zero, " Noon."))
        {
            Preamble = "Let me look.",
            Call = new FunctionCallContent("1", "get_current_time"),
            BeforeReply = async _ =>
            {
                if (++calls == 2)
                    await Shown("Let me look.\n" + TimeLine);
            },
        };

        await Handler(model).HandleAsync(MessageToTheBot());

        AssertNothingLogged();
        Assert.That(Sent(), Is.EqualTo(PreambleThenTimeThenAnswer));
    }

    [Test]
    public async Task HandleAsync_AReplyThatFailsWhileThinking_TakesTheStatusAway()
    {
        var model = new ScriptedChatClient
        {
            BeforeReply = async _ =>
            {
                await Shown(ThinkingLine);
                throw new HttpRequestException("Ollama is down");
            },
        };

        await Handler(model).HandleAsync(MessageToTheBot());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Sent(), Is.EqualTo(ThinkingThenGone));
            Assert.That(_logger.Entries.Single().Exception, Is.TypeOf<HttpRequestException>());
            Assert.That(await SavedReplies(), Is.Empty);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task HandleAsync_AReplyThatFailsUnderSomeText_LeavesTheTextWithoutTheStatus(bool discordRefuses)
    {
        var calls = 0;
        _discord.FailContent = discordRefuses ? "Let me look." : null;
        var model = new ScriptedChatClient
        {
            Preamble = "Let me look.",
            Call = new FunctionCallContent("1", "get_current_time"),
            BeforeReply = async _ =>
            {
                if (++calls == 2)
                {
                    await Shown("Let me look.\n" + TimeLine);
                    throw new HttpRequestException("Ollama is down");
                }
            },
        };

        await Handler(model).HandleAsync(MessageToTheBot());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Sent(), Is.EqualTo(PreambleThenTimeThenText));
            Assert.That(_logger.Entries.Select(x => x.Level), Is.EqualTo(discordRefuses ? WarningThenError : OneError));
        }
    }

    [Test]
    public async Task ShowAsync_UnderTextWithNoRoomForTheLine_LeavesTheMessageAsItIs()
    {
        var status = new DiscordStatusLine(MessageToTheBot(), _logger);
        status.Set(ChatStatus.Thinking);

        var reply = await status.ShowAsync(null, new string('a', 2000));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reply, Is.Null);
            Assert.That(_discord.Requests, Is.Empty);
        }
    }

    [Test]
    public async Task HandleAsync_AReplyCutShortWhileThinking_SaysWhyInTheStatusPlace()
    {
        var model = new ScriptedChatClient
        {
            BeforeReply = async _ =>
            {
                await Shown(ThinkingLine);
                throw new ChatRefusedException(GrifChat.TookTooLong);
            },
        };

        await Handler(model).HandleAsync(MessageToTheBot());

        AssertNothingLogged();
        Assert.That(Sent(), Is.EqualTo(ThinkingThenWhy));
    }

    [Test]
    public async Task HandleAsync_AnEmptyReplyAfterThinking_LeavesNoMessage()
    {
        var model = new ScriptedChatClient((TimeSpan.Zero, "")) { BeforeReply = _ => Shown(ThinkingLine) };

        await Handler(model).HandleAsync(MessageToTheBot());

        AssertNothingLogged();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Sent(), Is.EqualTo(ThinkingThenGone));
            Assert.That(await SavedReplies(), Is.Empty);
        }
    }

    [Test]
    public async Task HandleAsync_AStatusDiscordRefuses_IsLogged_AndTheAnswerStillGoes()
    {
        _discord.FailContent = ThinkingLine;
        var model = new ScriptedChatClient((TimeSpan.Zero, "It is noon.")) { BeforeReply = _ => Shown(ThinkingLine) };

        await Handler(model).HandleAsync(MessageToTheBot());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_logger.Entries.Single().Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(await SavedReplies(), Is.EqualTo(NoonAnswer));
        }
    }

    [Test]
    public async Task HandleAsync_AStatusLineLeftInADm_IsNoPartOfItsHistory()
    {
        DmHolds((3, BotId, ThinkingLine), (4, BotId, "Earlier answer\n" + TimeLine));
        var model = new ScriptedChatClient((TimeSpan.Zero, "Hi"));

        await Handler(model).HandleAsync(DirectMessage());

        Assert.That(model.Messages.Select(m => m.Text), Is.EqualTo(HelloThenTheQuestion));
    }

    [TestCase("-# Searching…", "")]
    [TestCase("Here they are.\n-# " + ChatStatus.Working, "Here they are.")]
    [TestCase("A list\n-# not a status", "A list\n-# not a status")]
    [TestCase("Searching…", "Searching…")]
    public void Without_TakesOffOnlyAStatusLineAtTheEnd(string message, string left)
        => Assert.That(DiscordStatusLine.Without(message), Is.EqualTo(left));
}
