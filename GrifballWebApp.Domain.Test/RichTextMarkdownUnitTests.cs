using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Test;

/// <summary>A rich text document as Markdown (<see cref="RichTextMarkdown"/>), for Discord and the agents' tools.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class RichTextMarkdownUnitTests
{
    private static string Doc(string blocks) => $$"""{"type":"doc","content":[{{blocks}}]}""";

    private static string Paragraph(string runs) => $$"""{"type":"paragraph","content":[{{runs}}]}""";

    private static string Text(string text, string marks = "")
        => "{\"type\":\"text\",\"text\":\"" + text + "\"" + (marks.Length > 0 ? ",\"marks\":[" + marks + "]" : "") + "}";

    [Test]
    public void Headings_Paragraphs_AndLists_KeepTheirShape()
    {
        var content = Doc($$"""
            {"type":"heading","attrs":{"level":1},"content":[{{Text("Part one")}}]},
            {{Paragraph(Text("First") + ",{\"type\":\"hardBreak\"}," + Text("second"))}},
            {"type":"bulletList","content":[{"type":"listItem","content":[{{Paragraph(Text("a"))}}]},{"type":"listItem","content":[{{Paragraph(Text("b"))}}]}]},
            {"type":"orderedList","content":[{"type":"listItem","content":[{{Paragraph(Text("x"))}}]},{"type":"listItem","content":[{{Paragraph(Text("y"))}}]}]},
            {"type":"heading","attrs":{"level":3},"content":[{{Text("Deeper")}}]}
            """);

        Assert.That(RichTextMarkdown.From(content), Is.EqualTo("# Part one\n\nFirst\nsecond\n\n- a\n- b\n\n1. x\n2. y\n\n### Deeper"));
    }

    [Test]
    public void Marks_AreBoldItalicAndLinks_WithASitePathMadeAnAddress()
    {
        var content = Doc(Paragraph(
            Text("Bold ", "{\"type\":\"bold\"}") + "," + Text("it", "{\"type\":\"italic\"}") + "," + Text(" site", "{\"type\":\"link\",\"attrs\":{\"href\":\"/seasons\"}}")
            + "," + Text(" out", "{\"type\":\"link\",\"attrs\":{\"href\":\"https://example.com/a\"}}") + "," + Text(" sized", "{\"type\":\"textStyle\",\"attrs\":{\"fontSize\":\"2rem\"}}")));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(RichTextMarkdown.From(content, "https://grif.test/"), Is.EqualTo("**Bold** *it* [site](https://grif.test/seasons) [out](https://example.com/a) sized"));
            Assert.That(RichTextMarkdown.From(content), Does.Contain("[site](/seasons)"));
        }
    }

    [Test]
    public void TheWritersOwnMarkdownCharacters_AreShownAsWritten()
        => Assert.That(RichTextMarkdown.From(Doc(Paragraph(Text("2 * 3 [x] # _y_")))), Is.EqualTo(@"2 \* 3 \[x\] \# \_y\_"));

    [Test]
    public void ImagesVideosAndCards_AreALineSayingSo()
    {
        var content = Doc("""
            {"type":"image","attrs":{"src":"/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10","alt":"A chart"}},
            {"type":"image","attrs":{"src":"/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10","alt":""}},
            {"type":"embed","attrs":{"provider":"youtube","id":"dQw4w9WgXcQ"}},
            {"type":"siteCard","attrs":{"kind":"season","id":12}},
            {"type":"siteCard","attrs":{"kind":"team","id":3}}
            """);

        Assert.That(RichTextMarkdown.From(content, "https://grif.test"), Is.EqualTo("\\[Image: A chart\\]\n\n\\[Image\\]\n\n[Video]\n\n[Season 12](https://grif.test/season/12)\n\n[team 3]"));
    }

    [Test]
    public void ABlankParagraph_IsLeftOut()
        => Assert.That(RichTextMarkdown.From(Doc(Paragraph(Text("One")) + ",{\"type\":\"paragraph\"}," + Paragraph(Text("Two")))), Is.EqualTo("One\n\nTwo"));

    [Test]
    public void ALeadingListMarker_OfTheWritersText_IsShownAsText()
    {
        var content = Doc(Paragraph(Text("- not a list")) + "," + Paragraph(Text("+ nor this")) + "," + Paragraph(Text("1. nor 2) this")) + "," + Paragraph(Text("2) nor this")) + "," + Paragraph(Text("-5 is fine, and so is 1.5")));

        Assert.That(RichTextMarkdown.From(content), Is.EqualTo("\\- not a list\n\n\\+ nor this\n\n1\\. nor 2) this\n\n2\\) nor this\n\n-5 is fine, and so is 1.5"));
    }

    [Test]
    public void ALineAfterABreak_IsEscapedToo()
        => Assert.That(RichTextMarkdown.From(Doc(Paragraph(Text("One") + ",{\"type\":\"hardBreak\"}," + Text("- two")))), Is.EqualTo("One\n\\- two"));

    [Test]
    public void AParenthesisInALinksAddress_CannotEndTheLinkEarly()
    {
        var content = Doc(Paragraph(Text("page", "{\"type\":\"link\",\"attrs\":{\"href\":\"https://example.com/a_(b)\"}}")));

        Assert.That(RichTextMarkdown.From(content), Is.EqualTo("[page](https://example.com/a%5F%28b%29)"));
    }

    [Test]
    public void AHardBreak_InAHeadingOrAListItem_IsASpace_SoItsLineIsNotEnded()
    {
        var withBreak = Paragraph(Text("one") + ",{\"type\":\"hardBreak\"}," + Text("two"));
        var content = Doc("{\"type\":\"heading\",\"attrs\":{\"level\":2},\"content\":[" + Text("a") + ",{\"type\":\"hardBreak\"}," + Text("b") + "]},"
            + "{\"type\":\"bulletList\",\"content\":[{\"type\":\"listItem\",\"content\":[" + withBreak + "]}]}");

        Assert.That(RichTextMarkdown.From(content), Is.EqualTo("## a b\n\n- one two"));
    }

    [Test]
    public void AnImagesDescription_IsTheWritersText_SoItsMarksAndBracketsAreShownAsText()
    {
        var content = Doc("{\"type\":\"image\",\"attrs\":{\"alt\":\"Court A*\"}},"
            + "{\"type\":\"image\",\"attrs\":{\"alt\":\"map](https://example.com)\"}},"
            + "{\"type\":\"image\",\"attrs\":{\"alt\":\"two\\nlines\"}}");

        Assert.That(RichTextMarkdown.From(content), Is.EqualTo("\\[Image: Court A\\*\\]\n\n\\[Image: map\\](https://example.com)\\]\n\n\\[Image: two lines\\]"));
    }

    [Test]
    public void ALinkWhoseTextIsItsOwnAddress_IsTheAddressAlone_SoNothingInItNeedsEscaping()
    {
        var address = "https://example.com/a_b_(c)";
        var content = Doc(Paragraph(Text(address, "{\"type\":\"link\",\"attrs\":{\"href\":\"" + address + "\"}}")) + "," + Paragraph(Text("/season/12", "{\"type\":\"link\",\"attrs\":{\"href\":\"/season/12\"}}")));

        Assert.That(RichTextMarkdown.From(content, "https://grif.test"), Is.EqualTo("https://example.com/a%5Fb%5F%28c%29\n\nhttps://grif.test/season/12"));
    }

    [Test]
    public void ABareAddress_HasNothingInItThatMarksDownOrEndsALink()
    {
        var address = "https://example.com/a*b[c]";
        var content = Doc(Paragraph(Text(address, "{\"type\":\"link\",\"attrs\":{\"href\":\"" + address + "\"}}")));

        Assert.That(RichTextMarkdown.From(content), Is.EqualTo("https://example.com/a%2Ab%5Bc%5D"));
    }

    [Test]
    public void AnAddressTheWritersNextWordsRunIntoWithoutASpace_IsALinkOfItsOwn()
    {
        var link = "{\"type\":\"link\",\"attrs\":{\"href\":\"https://example.com\"}}";
        var content = Doc(Paragraph(Text("https://example.com", link) + "," + Text("'s page")) + "," + Paragraph(Text("https://example.com", link) + "," + Text(" and more")) + "," + Paragraph(Text("https://example.com", link) + ",{\"type\":\"hardBreak\"}," + Text("next")));

        Assert.That(RichTextMarkdown.From(content), Is.EqualTo("[https://example.com](https://example.com)'s page\n\nhttps://example.com and more\n\nhttps://example.com\nnext"));
    }

    [Test]
    public void RunsWithTheSameMarks_AreOneRun_AndOnesThatMeetWithDifferentMarks_AreKeptApart()
    {
        var bold = "{\"type\":\"bold\"}";
        var styled = "{\"type\":\"textStyle\",\"attrs\":{\"fontSize\":\"2rem\"}}";
        var italic = "{\"type\":\"italic\"}";
        var content = Doc(Paragraph(Text("a", bold) + "," + Text("b", bold + "," + styled) + "," + Text("c", italic) + "," + Text("d", bold + "," + italic)));

        Assert.That(RichTextMarkdown.From(content), Is.EqualTo("**ab**​*c*​***d***"));
    }

    [Test]
    public void AHeading_WithoutAUsableLevel_IsTheFirstLevel()
    {
        var content = Doc("{\"type\":\"heading\",\"content\":[" + Text("a") + "]},"
            + "{\"type\":\"heading\",\"attrs\":{\"level\":\"big\"},\"content\":[" + Text("b") + "]},"
            + "{\"type\":\"heading\",\"attrs\":{},\"content\":[" + Text("c") + "]}");

        Assert.That(RichTextMarkdown.From(content), Is.EqualTo("# a\n\n# b\n\n# c"));
    }

    [Test]
    public void TheSitesCards_ArePlacedByKind_AndOneWithoutAnIdOrKindStillReads()
    {
        var content = Doc("{\"type\":\"siteCard\",\"attrs\":{\"kind\":\"player\",\"id\":5}},"
            + "{\"type\":\"siteCard\",\"attrs\":{\"kind\":\"match\",\"id\":7}},"
            + "{\"type\":\"siteCard\",\"attrs\":{\"kind\":\"season\",\"id\":\"x\"}},"
            + "{\"type\":\"siteCard\",\"attrs\":{\"kind\":\"other\",\"id\":2}},"
            + "{\"type\":\"siteCard\"}");

        Assert.That(RichTextMarkdown.From(content, "https://grif.test"), Is.EqualTo("[Player 5](https://grif.test/profile/5)\n\n[Match 7](https://grif.test/seasonmatch/7)\n\n[Season 0](https://grif.test/season/0)\n\n[other 2]\n\n[ 0]"));
    }

    [Test]
    public void AnImage_WithoutAnAlt_AndTextWithoutText_AreLeftBare()
    {
        var content = Doc("{\"type\":\"image\",\"attrs\":{\"alt\":\"\"}}," + Paragraph("{\"type\":\"text\"}," + Text("kept")));

        Assert.That(RichTextMarkdown.From(content), Is.EqualTo("\\[Image\\]\n\nkept"));
    }

    [Test]
    public void Marks_ThatCannotApply_LeaveTheTextAlone()
    {
        var spaces = Text(" ", "{\"type\":\"bold\"}");
        var noAddress = Text("plain", "{\"type\":\"link\",\"attrs\":{}},{\"type\":\"underline\"}");
        var notAList = "{\"type\":\"text\",\"text\":\"as is\",\"marks\":{}}";

        Assert.That(RichTextMarkdown.From(Doc(Paragraph(Text("a") + "," + spaces + "," + Text("b")) + "," + Paragraph(noAddress) + "," + Paragraph(notAList))), Is.EqualTo("a b\n\nplain\n\nas is"));
    }
}
