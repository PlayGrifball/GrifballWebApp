using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Domain.Blog;

namespace GrifballWebApp.Domain.Test;

/// <summary>What a post's content may hold (<see cref="RichTextContent"/>).</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class RichTextContentUnitTests
{
    private static string Doc(string blocks) => $$"""{"type":"doc","content":[{{blocks}}]}""";

    private static string Text(string marks) => Doc($$"""{"type":"paragraph","content":[{"type":"text","text":"Hi","marks":[{{marks}}]}]}""");

    [Test]
    public void Clean_KeepsEverythingTheEditorOffers()
    {
        var content = Doc("""
            {"type":"paragraph","content":[
                {"type":"text","text":"Hi","marks":[{"type":"bold"},{"type":"italic"},{"type":"link","attrs":{"href":"/seasons"}},{"type":"textStyle","attrs":{"fontSize":"2rem","fontFamily":"Georgia, serif"}}]},
                {"type":"hardBreak"},
                {"type":"text","text":"there"}]},
            {"type":"paragraph"},
            {"type":"image","attrs":{"src":"/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10","alt":"A hammer"}}
            """);

        var cleaned = RichTextContent.Clean(content);

        Assert.That(cleaned, Is.EqualTo("""
            {"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hi","marks":[{"type":"bold"},{"type":"italic"},{"type":"link","attrs":{"href":"/seasons"}},{"type":"textStyle","attrs":{"fontSize":"2rem","fontFamily":"Georgia, serif"}}]},{"type":"hardBreak"},{"type":"text","text":"there"}]},{"type":"paragraph"},{"type":"image","attrs":{"src":"/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10","alt":"A hammer"}}]}
            """));
    }

    [Test]
    public void Clean_DropsAttributesAndValuesNotListed()
    {
        var content = Doc("""
            {"type":"paragraph","attrs":{"onclick":"x"},"content":[{"type":"text","text":"Hi","extra":1,"marks":[
                {"type":"link","attrs":{"href":"https://example.com","target":"_top","class":"x"}},
                {"type":"textStyle","attrs":{"fontSize":"900px","fontFamily":"Georgia, serif","color":"red"}}]}]},
            {"type":"image","attrs":{"src":"/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10","width":5000,"onerror":"x"}}
            """);

        var cleaned = RichTextContent.Clean(content);

        Assert.That(cleaned, Is.EqualTo("""
            {"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hi","marks":[{"type":"link","attrs":{"href":"https://example.com"}},{"type":"textStyle","attrs":{"fontFamily":"Georgia, serif"}}]}]},{"type":"image","attrs":{"src":"/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10","alt":""}}]}
            """));
    }

    [Test]
    public void Clean_WritesAFontAsListed_HoweverItIsQuoted()
    {
        var cleaned = RichTextContent.Clean(Text("""{"type":"textStyle","attrs":{"fontFamily":"\"Times New Roman\", Times, serif"}}"""));

        Assert.That(cleaned, Does.Contain("Times New Roman").And.Contain("fontFamily"));
    }

    [TestCase("javascript:alert(1)")]
    [TestCase("JavaScript:alert(1)")]
    [TestCase("data:text/html,x")]
    [TestCase("//evil.example")]
    [TestCase("/\\\\evil.example")]
    [TestCase("java\\tscript:alert(1)")]
    [TestCase("seasons")]
    public void Clean_LeavesPlainText_ForALinkThatIsNoWebAddress(string href)
    {
        var cleaned = RichTextContent.Clean(Text($$$"""{"type":"link","attrs":{"href":"{{{href}}}"}}"""));

        Assert.That(cleaned, Does.Not.Contain("link"));
    }

    [TestCase("https://example.com/a?b=1")]
    [TestCase("http://example.com")]
    [TestCase("/season/12?tab=schedule")]
    public void IsLinkable_TakesWebAddressesAndThisSitesPaths(string href)
        => Assert.That(RichTextContent.IsLinkable(href), Is.True);

    [TestCase("https://example.com/x.png")]
    [TestCase("/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10/../../identity")]
    [TestCase("/api/blog/images/7")]
    [TestCase("data:image/png;base64,AAAA")]
    public void Clean_RefusesAnImageThatWasNotUploaded(string source)
    {
        var content = Doc($$$"""{"type":"image","attrs":{"src":"{{{source}}}"}}""");

        Assert.That(() => RichTextContent.Clean(content), Throws.TypeOf<RichTextRuleException>().With.Message.Contains("uploaded"));
    }

    [TestCase(null)]
    [TestCase(" ")]
    [TestCase("""{"type":"doc"}""")]
    [TestCase("""{"type":"doc","content":[{"type":"paragraph"}]}""")]
    [TestCase("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"   "}]}]}""")]
    public void Clean_RefusesADocumentThatShowsNothing(string? content)
        => Assert.That(() => RichTextContent.Clean(content), Throws.TypeOf<RichTextRuleException>().With.Message.Contains("some words or an image"));

    [TestCase("<p>Hi</p>")]
    [TestCase("[]")]
    [TestCase("""{"content":[]}""")]
    [TestCase("""{"type":"paragraph"}""")]
    [TestCase("""{"type":"doc","content":{}}""")]
    [TestCase("""{"type":"doc","content":[1]}""")]
    [TestCase("""{"type":"doc","content":[{"type":"iframe"}]}""")]
    [TestCase("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"html"}]}]}""")]
    [TestCase("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":""}]}]}""")]
    [TestCase("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"a","marks":{}}]}]}""")]
    [TestCase("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"a","marks":[{"type":"script"}]}]}]}""")]
    public void Clean_RefusesWhatIsNotADocumentOfTheEditors(string content)
        => Assert.That(() => RichTextContent.Clean(content), Throws.TypeOf<RichTextRuleException>().With.Message.Contains("couldn't be read"));

    [Test]
    public void Clean_RefusesATooLongDocument_OrImageDescription()
    {
        var longDocument = Doc($$"""{"type":"paragraph","content":[{"type":"text","text":"{{new string('a', RichTextContent.MaxLength)}}"}]}""");
        var longAlt = Doc($$$"""{"type":"image","attrs":{"src":"/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10","alt":"{{{new string('a', RichTextContent.MaxAttributeLength + 1)}}}"}}""");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => RichTextContent.Clean(longDocument), Throws.TypeOf<RichTextRuleException>().With.Message.Contains("too long"));
            Assert.That(() => RichTextContent.Clean(longAlt), Throws.TypeOf<RichTextRuleException>().With.Message.Contains("description"));
        }
    }

    [TestCase("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"\ud800"}]}]}""")]
    [TestCase("""{"type":"\ud800"}""")]
    public void Clean_RefusesHalfACharacter(string content)
        => Assert.That(() => RichTextContent.Clean(content), Throws.TypeOf<RichTextRuleException>().With.Message.Contains("couldn't be read"));

    [Test]
    public void Excerpt_IsTheTextOnOneLine_CutToTheLength_NeverThroughAnEmoji()
    {
        var content = Doc("""
            {"type":"paragraph","content":[{"type":"text","text":"Bring "},{"type":"text","text":"the"},{"type":"hardBreak"},{"type":"text","text":"hammer"}]},
            {"type":"image","attrs":{"src":"/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10"}},
            {"type":"paragraph","content":[{"type":"text","text":"🔨 now"}]}
            """);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(RichTextContent.Excerpt(content), Is.EqualTo("Bring the hammer 🔨 now"));
            Assert.That(RichTextContent.Excerpt(content, 18), Is.EqualTo("Bring the hammer…"));
        }
    }

    [Test]
    public void Clean_RefusesADocumentThatEscapingMakesTooLong()
    {
        // Each "<" is written as a six-character escape
        var content = Doc($$"""{"type":"paragraph","content":[{"type":"text","text":"{{new string('<', 40_000)}}"}]}""");

        Assert.That(() => RichTextContent.Clean(content), Throws.TypeOf<RichTextRuleException>().With.Message.Contains("too long"));
    }

    [Test]
    public void Clean_DropsALinkWithoutAnAddress_AndAStyleWithNothingOffered_AndRefusesAnImageWithoutASource()
    {
        var content = Doc("""
            {"type":"paragraph","content":[{"type":"text","text":"Hi","marks":[
                {"type":"link"},{"type":"link","attrs":"x"},
                {"type":"textStyle","attrs":{"fontFamily":"Comic Sans"}},{"type":"textStyle"}]}]}
            """);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(RichTextContent.Clean(content), Is.EqualTo("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hi"}]}]}"""));
            Assert.That(() => RichTextContent.Clean(Doc("""{"type":"image"}""")), Throws.TypeOf<RichTextRuleException>().With.Message.Contains("uploaded"));
        }
    }

    [Test]
    public void Excerpt_CutsBeforeHalfAnEmoji()
    {
        var content = Doc($$"""{"type":"paragraph","content":[{"type":"text","text":"{{new string('a', 199)}}🔨b"}]}""");

        Assert.That(RichTextContent.Excerpt(content), Is.EqualTo(new string('a', 199) + "…"));
    }

    [Test]
    public void Clean_KeepsHeadingsListsVideosAndCards()
    {
        var content = Doc("""
            {"type":"heading","attrs":{"level":2,"extra":1},"content":[{"type":"text","text":"Title","marks":[{"type":"bold"}]}]},
            {"type":"bulletList","attrs":{"x":1},"content":[{"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"One"}]}]},{"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Two"}]}]}]},
            {"type":"orderedList","content":[{"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"First"}]}]}]},
            {"type":"embed","attrs":{"provider":"youtube","id":"dQw4w9WgXcQ","src":"https://evil.example"}},
            {"type":"embed","attrs":{"provider":"twitchVideo","id":"123456789"}},
            {"type":"embed","attrs":{"provider":"twitchChannel","id":"grifball"}},
            {"type":"siteCard","attrs":{"kind":"season","id":12,"href":"x"}}
            """);

        var cleaned = RichTextContent.Clean(content);

        Assert.That(cleaned, Is.EqualTo("""
            {"type":"doc","content":[{"type":"heading","content":[{"type":"text","text":"Title","marks":[{"type":"bold"}]}],"attrs":{"level":2}},{"type":"bulletList","content":[{"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"One"}]}]},{"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Two"}]}]}]},{"type":"orderedList","content":[{"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"First"}]}]}]},{"type":"embed","attrs":{"provider":"youtube","id":"dQw4w9WgXcQ"}},{"type":"embed","attrs":{"provider":"twitchVideo","id":"123456789"}},{"type":"embed","attrs":{"provider":"twitchChannel","id":"grifball"}},{"type":"siteCard","attrs":{"kind":"season","id":12}}]}
            """));
    }

    [TestCase("""{"type":"heading","attrs":{"level":4},"content":[{"type":"text","text":"x"}]}""")]
    [TestCase("""{"type":"heading","attrs":{"level":0},"content":[{"type":"text","text":"x"}]}""")]
    [TestCase("""{"type":"heading","content":[{"type":"text","text":"x"}]}""")]
    [TestCase("""{"type":"heading","attrs":{"level":"2"},"content":[{"type":"text","text":"x"}]}""")]
    [TestCase("""{"type":"bulletList"}""")]
    [TestCase("""{"type":"bulletList","content":[{"type":"paragraph"}]}""")]
    [TestCase("""{"type":"bulletList","content":[{"type":"listItem"}]}""")]
    [TestCase("""{"type":"bulletList","content":[{"type":"listItem","content":[{"type":"bulletList"}]}]}""")]
    [TestCase("""{"type":"siteCard","attrs":{"kind":"other","id":1}}""")]
    [TestCase("""{"type":"siteCard","attrs":{"kind":"season","id":0}}""")]
    [TestCase("""{"type":"siteCard","attrs":{"kind":"season","id":"1"}}""")]
    [TestCase("""{"type":"siteCard","attrs":{"kind":"season"}}""")]
    [TestCase("""{"type":"siteCard"}""")]
    public void Clean_RefusesAMalformedHeadingListOrCard(string block)
        => Assert.That(() => RichTextContent.Clean(Doc(block)), Throws.TypeOf<RichTextRuleException>());

    [TestCase("youtube", "dQw4w9WgXcQ", true)]
    [TestCase("youtube", "short", false)]
    [TestCase("youtube", "dQw4w9WgXc?", false)]
    [TestCase("twitchVideo", "123456789", true)]
    [TestCase("twitchVideo", "v123", false)]
    [TestCase("twitchChannel", "grif_ball", true)]
    [TestCase("twitchChannel", "no", false)]
    [TestCase("twitchChannel", "bad name", false)]
    [TestCase("vimeo", "123", false)]
    public void IsValid_TakesOnlyTheIdsEachProviderGives(string provider, string id, bool valid)
        => Assert.That(RichTextEmbeds.IsValid(provider, id), Is.EqualTo(valid));

    [TestCase("""{"type":"embed","attrs":{"provider":"vimeo","id":"1"}}""")]
    [TestCase("""{"type":"embed","attrs":{"provider":"youtube","id":"https://youtu.be/dQw4w9WgXcQ"}}""")]
    [TestCase("""{"type":"embed","attrs":{"provider":"youtube"}}""")]
    [TestCase("""{"type":"embed","attrs":5}""")]
    [TestCase("""{"type":"embed"}""")]
    public void Clean_RefusesAVideoThatIsNotOneOfTheListed(string block)
        => Assert.That(() => RichTextContent.Clean(Doc(block)), Throws.TypeOf<RichTextRuleException>().With.Message.Contains("YouTube"));

    [Test]
    public void Excerpt_ReadsHeadingsAndListItems_AndSkipsVideosAndCards()
    {
        var content = Doc("""
            {"type":"heading","attrs":{"level":1},"content":[{"type":"text","text":"Head"}]},
            {"type":"embed","attrs":{"provider":"youtube","id":"dQw4w9WgXcQ"}},
            {"type":"bulletList","content":[{"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"one"}]}]},{"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"two"}]}]}]},
            {"type":"siteCard","attrs":{"kind":"team","id":3}}
            """);

        Assert.That(RichTextContent.Excerpt(content), Is.EqualTo("Head one two"));
    }

    [Test]
    public void FirstImage_IsTheFirstImagesAddress_OrNone()
    {
        var first = "/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10";
        var second = "/api/blog/images/1b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10";
        var withImages = Doc($$$"""{"type":"paragraph","content":[{"type":"text","text":"Hi"}]},{"type":"image","attrs":{"src":"{{{first}}}"}},{"type":"image","attrs":{"src":"{{{second}}}"}}""");
        var without = Doc("""{"type":"paragraph","content":[{"type":"text","text":"Hi"}]}""");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(RichTextContent.FirstImage(withImages), Is.EqualTo(first));
            Assert.That(RichTextContent.FirstImage(without), Is.Null);
        }
    }

    [TestCase("""{"type":"heading","attrs":5,"content":[{"type":"text","text":"x"}]}""")]
    [TestCase("""{"type":"heading","attrs":{"level":1.5},"content":[{"type":"text","text":"x"}]}""")]
    [TestCase("""{"type":"heading","attrs":{"level":99999999999},"content":[{"type":"text","text":"x"}]}""")]
    [TestCase("""{"type":"siteCard","attrs":{"kind":"season","id":1.5}}""")]
    [TestCase("""{"type":"siteCard","attrs":{"kind":"season","id":99999999999}}""")]
    [TestCase("""{"type":5}""")]
    [TestCase("""{"type":"paragraph","content":[{"type":"text","text":5}]}""")]
    [TestCase("""{"type":"paragraph","content":[{"type":"text","text":"a","marks":[5]}]}""")]
    public void Clean_RefusesAnOddHeadingCardOrNode(string block)
        => Assert.That(() => RichTextContent.Clean(Doc(block)), Throws.TypeOf<RichTextRuleException>());

    [Test]
    public void Excerpt_OfALongDocument_StopsReadingAfterEnough_AndCutsPlainText()
    {
        var paragraph = $$"""{"type":"paragraph","content":[{"type":"text","text":"{{new string('a', 150)}}"}]}""";
        var content = Doc(string.Join(",", Enumerable.Repeat(paragraph, 12)));

        var excerpt = RichTextContent.Excerpt(content);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(excerpt, Has.Length.EqualTo(201));
            Assert.That(excerpt, Does.EndWith("…"));
        }
    }

    [TestCase("""{"type":"embed","attrs":{"provider":5,"id":"dQw4w9WgXcQ"}}""")]
    [TestCase("""{"type":"embed","attrs":{"provider":"youtube","id":5}}""")]
    public void Clean_RefusesAVideoWhoseFieldsAreNotText(string block)
        => Assert.That(() => RichTextContent.Clean(Doc(block)), Throws.TypeOf<RichTextRuleException>());
}
