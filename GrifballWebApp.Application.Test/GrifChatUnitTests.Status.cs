using GrifballWebApp.Application.Chat;
using GrifballWebApp.Application.Tools;
using Microsoft.Extensions.AI;

namespace GrifballWebApp.Application.Test;

/// <summary>The status line of a reply on its way (<see cref="ChatReply.OnStatus"/>, <see cref="ChatStatus"/>).</summary>
public partial class GrifChatUnitTests
{
    private static readonly string[] ThinkingThenTheAnswer = [ChatStatus.Thinking, "It is ", "noon."];
    private static readonly string[] ThinkingThenTheTool = [ChatStatus.Thinking, "Checking the time…", "It is noon."];

    /// <summary>The reply to a question, its status lines and its text in the order a host is given them.</summary>
    private static async Task<List<string>> Told(GrifChat chat)
    {
        using var reply = await chat.StartAsync([], "What time is it?", ToolCaller.Anonymous, ChatHost.Site, Asker);
        var told = new List<string>();
        reply.OnStatus = told.Add;
        await foreach (var text in reply.StreamAsync())
        {
            if (text.Length > 0)
                told.Add(text);
        }
        return told;
    }

    [Test]
    public async Task Stream_SaysTheModelIsThinking_BeforeItsText()
    {
        var told = await Told(Chat(new FakeModel([Text("It is "), Text("noon.")])));

        Assert.That(told, Is.EqualTo(ThinkingThenTheAnswer));
    }

    [Test]
    public async Task Stream_SaysWhatTheToolDoes_AsItIsCalled()
    {
        var call = new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent("1", "get_current_time")]);

        var told = await Told(Chat(new FakeModel([call], [Text("It is noon.")])));

        Assert.That(told, Is.EqualTo(ThinkingThenTheTool));
    }

    [TestCase("search", "Searching…")]
    [TestCase("list_seasons", "Looking up seasons…")]
    [TestCase("get_season_standings", "Checking the standings…")]
    [TestCase("set_season_match_result", ChatStatus.Working)]
    [TestCase("a_tool_of_tomorrow", ChatStatus.Working)]
    [TestCase(GrifTools.OfferButton, null)]
    [TestCase(GrifTools.OfferForm, null)]
    public void For_IsTheToolsLine_ElseAGenericOne(string tool, string? line)
        => Assert.That(ChatStatus.For(tool), Is.EqualTo(line));

    [Test]
    public void Tools_AreEachATool()
        => Assert.That(ChatStatus.Tools.Keys, Is.SubsetOf(GrifTools.EffectByName.Keys));

    [Test]
    public void IsLine_KnowsTheStatusLines_NotAnAnswer()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ChatStatus.IsLine(ChatStatus.Thinking), Is.True);
            Assert.That(ChatStatus.IsLine(ChatStatus.Working), Is.True);
            Assert.That(ChatStatus.IsLine("Searching…"), Is.True);
            Assert.That(ChatStatus.IsLine("The Grunts won."), Is.False);
        }
    }
}
