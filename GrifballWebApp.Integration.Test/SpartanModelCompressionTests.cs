using System.IO.Compression;
using GrifballWebApp.Server.Profile;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;

namespace GrifballWebApp.Integration.Test;

/// <summary>The response compression a Spartan's 3D model goes out with, over a test server: only the model is compressed.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class SpartanModelCompressionTests
{
    // Compressible like a model's mesh and animation data: repeated floats
    private static readonly byte[] Model = Enumerable.Range(0, 20_000).SelectMany(i => BitConverter.GetBytes((float)(i % 50))).ToArray();

    /// <summary>The encoding a response of this type goes out with, and its body as sent.</summary>
    private static async Task<(string Encoding, byte[] Body)> Get(string contentType, string acceptEncoding)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSpartanModelCompression();
        await using var app = builder.Build();
        app.UseResponseCompression();
        app.Run(async context =>
        {
            context.Response.ContentType = contentType;
            await context.Response.Body.WriteAsync(Model);
        });
        await app.StartAsync();
        var context = await app.GetTestServer().SendAsync(c =>
        {
            c.Request.Scheme = "https";
            c.Request.Headers.AcceptEncoding = acceptEncoding;
        });
        using var body = new MemoryStream();
        await context.Response.Body.CopyToAsync(body);
        return (context.Response.Headers.ContentEncoding.ToString(), body.ToArray());
    }

    private static byte[] Decompress(byte[] sent, string encoding)
    {
        using var body = new MemoryStream(sent);
        using Stream decompressing = encoding == "br" ? new BrotliStream(body, CompressionMode.Decompress) : new GZipStream(body, CompressionMode.Decompress);
        using var copy = new MemoryStream();
        decompressing.CopyTo(copy);
        return copy.ToArray();
    }

    [TestCase("br, gzip", "br", TestName = "Model_Should_GoOutAsBrotli_WhenTheBrowserTakesIt")]
    [TestCase("gzip", "gzip", TestName = "Model_Should_GoOutAsGzip_WhenTheBrowserTakesOnlyThat")]
    public async Task Model_Should_GoOutCompressed_OverHttps(string accepted, string expected)
    {
        var (encoding, body) = await Get(SpartanModelCompression.ModelType, accepted);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(encoding, Is.EqualTo(expected));
            Assert.That(body, Has.Length.LessThan(Model.Length));
            Assert.That(Decompress(body, expected), Is.EqualTo(Model));
        }
    }

    [Test]
    public async Task OtherResponses_Should_GoOutAsTheyAre()
    {
        var (encoding, body) = await Get("image/png", "br, gzip");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(encoding, Is.Empty);
            Assert.That(body, Is.EqualTo(Model));
        }
    }
}
