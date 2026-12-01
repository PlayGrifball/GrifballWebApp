using GrifballWebApp.Domain.Blog;

namespace GrifballWebApp.Domain.Test;

/// <summary>What a post's content may hold (<see cref="BlogContent"/>).</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class BlogContentUnitTests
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

        var cleaned = BlogContent.Clean(content);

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

        var cleaned = BlogContent.Clean(content);

        Assert.That(cleaned, Is.EqualTo("""
            {"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hi","marks":[{"type":"link","attrs":{"href":"https://example.com"}},{"type":"textStyle","attrs":{"fontFamily":"Georgia, serif"}}]}]},{"type":"image","attrs":{"src":"/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10","alt":""}}]}
            """));
    }

    [Test]
    public void Clean_WritesAFontAsListed_HoweverItIsQuoted()
    {
        var cleaned = BlogContent.Clean(Text("""{"type":"textStyle","attrs":{"fontFamily":"\"Times New Roman\", Times, serif"}}"""));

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
        var cleaned = BlogContent.Clean(Text($$$"""{"type":"link","attrs":{"href":"{{{href}}}"}}"""));

        Assert.That(cleaned, Does.Not.Contain("link"));
    }

    [TestCase("https://example.com/a?b=1")]
    [TestCase("http://example.com")]
    [TestCase("/season/12?tab=schedule")]
    public void IsLinkable_TakesWebAddressesAndThisSitesPaths(string href)
        => Assert.That(BlogContent.IsLinkable(href), Is.True);

    [TestCase("https://example.com/x.png")]
    [TestCase("/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10/../../identity")]
    [TestCase("/api/blog/images/7")]
    [TestCase("data:image/png;base64,AAAA")]
    public void Clean_RefusesAnImageThatWasNotUploaded(string source)
    {
        var content = Doc($$$"""{"type":"image","attrs":{"src":"{{{source}}}"}}""");

        Assert.That(() => BlogContent.Clean(content), Throws.TypeOf<BlogRuleException>().With.Message.Contains("uploaded"));
    }

    [TestCase(null)]
    [TestCase(" ")]
    [TestCase("""{"type":"doc"}""")]
    [TestCase("""{"type":"doc","content":[{"type":"paragraph"}]}""")]
    [TestCase("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"   "}]}]}""")]
    public void Clean_RefusesADocumentThatShowsNothing(string? content)
        => Assert.That(() => BlogContent.Clean(content), Throws.TypeOf<BlogRuleException>().With.Message.Contains("some text or an image"));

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
        => Assert.That(() => BlogContent.Clean(content), Throws.TypeOf<BlogRuleException>().With.Message.Contains("couldn't be read"));

    [Test]
    public void Clean_RefusesATooLongDocument_OrImageDescription()
    {
        var longDocument = Doc($$"""{"type":"paragraph","content":[{"type":"text","text":"{{new string('a', BlogContent.MaxLength)}}"}]}""");
        var longAlt = Doc($$$"""{"type":"image","attrs":{"src":"/api/blog/images/0b6f3c1e-8a53-4a57-9d0d-2f4b7a1c9e10","alt":"{{{new string('a', BlogContent.MaxAttributeLength + 1)}}}"}}""");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => BlogContent.Clean(longDocument), Throws.TypeOf<BlogRuleException>().With.Message.Contains("too long"));
            Assert.That(() => BlogContent.Clean(longAlt), Throws.TypeOf<BlogRuleException>().With.Message.Contains("description"));
        }
    }

    [TestCase("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"\ud800"}]}]}""")]
    [TestCase("""{"type":"\ud800"}""")]
    public void Clean_RefusesHalfACharacter(string content)
        => Assert.That(() => BlogContent.Clean(content), Throws.TypeOf<BlogRuleException>().With.Message.Contains("couldn't be read"));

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
            Assert.That(BlogContent.Excerpt(content), Is.EqualTo("Bring the hammer 🔨 now"));
            Assert.That(BlogContent.Excerpt(content, 18), Is.EqualTo("Bring the hammer…"));
        }
    }

    [Test]
    public void Clean_RefusesADocumentThatEscapingMakesTooLong()
    {
        // Each "<" is written as a six-character escape
        var content = Doc($$"""{"type":"paragraph","content":[{"type":"text","text":"{{new string('<', 40_000)}}"}]}""");

        Assert.That(() => BlogContent.Clean(content), Throws.TypeOf<BlogRuleException>().With.Message.Contains("too long"));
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
            Assert.That(BlogContent.Clean(content), Is.EqualTo("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hi"}]}]}"""));
            Assert.That(() => BlogContent.Clean(Doc("""{"type":"image"}""")), Throws.TypeOf<BlogRuleException>().With.Message.Contains("uploaded"));
        }
    }

    [Test]
    public void Excerpt_CutsBeforeHalfAnEmoji()
    {
        var content = Doc($$"""{"type":"paragraph","content":[{"type":"text","text":"{{new string('a', 199)}}🔨b"}]}""");

        Assert.That(BlogContent.Excerpt(content), Is.EqualTo(new string('a', 199) + "…"));
    }
}
