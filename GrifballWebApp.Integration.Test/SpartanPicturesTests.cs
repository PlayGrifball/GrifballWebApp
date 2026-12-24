using System.Text;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Infrastructure.Preview;
using GrifballWebApp.Infrastructure.Spartan;
using GrifballWebApp.Server.Preview;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ServerProgram = GrifballWebApp.Server.Program;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The pictures rendered Spartans share, from a model kept before they were shared to what the page asks the real server for, on
/// each database. Non-parallelizable because Program.Main swaps the static Serilog logger.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[NonParallelizable]
public class SpartanPicturesTests
{
    private static readonly byte[] Mask = [1, 2, 3, 4], Swatch = [5, 6, 7, 8];

    private sealed class PreviewFactory(string connectionString) : WebApplicationFactory<ServerProgram>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Database:Provider", TestDatabase.Provider.ToString());
            builder.UseSetting("ConnectionStrings:GrifballWebApp", connectionString);
            builder.UseSetting("ApplyMigrations", "true");
            builder.UseSetting("CreateDatabase", "true");
            builder.UseSetting(PreviewMode.ConfigurationKey, "true");
            builder.UseSetting(PreviewSmokeUsers.PasswordKey, "Smoke-Test-Password-1");
            // The test does the render job's upkeep itself
            builder.UseSetting("SpartanRender:Enabled", "false");
        }
    }

    /// <summary>A model whose coating shows a mask and a swatch.</summary>
    private static byte[] Model()
    {
        const string json = """
            {"buffers":[{"byteLength":8}],"bufferViews":[{"buffer":0,"byteLength":4},{"buffer":0,"byteOffset":4,"byteLength":4}],
             "images":[{"bufferView":0,"mimeType":"image/webp"},{"bufferView":1,"mimeType":"image/webp"}],"textures":[{"source":0},{"source":1}],
             "materials":[{"extensions":{"PLAYGRIFBALL_infinite_coating":{"textures":{"mask0":0},"zones":[{"gradient":1,"normal":null}]}}}]}
            """;
        var text = Encoding.UTF8.GetBytes(json.PadRight((json.Length + 3) & ~3));
        int[] header = [0x46546C67, 2, 36 + text.Length, text.Length, 0x4E4F534A];
        int[] chunk = [8, 0x004E4942];
        return [.. header.SelectMany(BitConverter.GetBytes), .. text, .. chunk.SelectMany(BitConverter.GetBytes), .. Mask, .. Swatch];
    }

    [Test]
    public async Task AModelKeptBefore_IsSplit_AndItsPicturesAreServed_AloneAndInAPack_UntilNothingShowsThem()
    {
        var connectionString = TestDatabase.ConnectionString(SetUpFixture.DatabaseContainer, $"SpartanPicturesDb_{Guid.NewGuid():N}");
        var factory = new PreviewFactory(connectionString);
        await using (factory)
        {
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
            await using var scope = factory.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<GrifballContext>();
            var store = scope.ServiceProvider.GetRequiredService<SpartanPictureStore>();
            var user = await context.Users.OrderBy(u => u.Id).Select(u => u.Id).FirstAsync();
            context.UserSpartanRenders.Add(new UserSpartanRender { UserId = user, State = UserSpartanRenderState.Done, RequestedAt = DateTime.UtcNow, RenderedAt = DateTime.UtcNow });
            foreach (var name in new[] { "glb-lite", "fp-arms" })
                context.UserSpartanFiles.Add(new UserSpartanFile { UserId = user, Name = name, ContentType = "model/gltf-binary", Content = Model() });
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var split = await store.SplitOldFilesAsync(10, CancellationToken.None);
            var ids = new[] { Mask, Swatch }.Select(p => SpartanPicture.IdOf(p)).ToArray();
            var model = new Uri($"https://localhost/users/{user}/spartan/glb-lite");
            var served = Encoding.UTF8.GetString(await client.GetByteArrayAsync(model));
            var alone = await client.GetAsync(new Uri(model, "../../../spartan-pictures/" + ids[0]));
            var pack = await client.GetByteArrayAsync($"spartan-pictures?ids={ids[1]},{ids[0]}");
            await context.SpartanPictures.ExecuteUpdateAsync(u => u.SetProperty(p => p.NamedAt, DateTime.UtcNow - SpartanPicture.KeptUnused - TimeSpan.FromDays(1)));
            var shown = await store.LetGoOfUnusedAsync(CancellationToken.None);
            await context.UserSpartanFiles.Where(f => f.UserId == user).ExecuteDeleteAsync();
            var unused = await store.LetGoOfUnusedAsync(CancellationToken.None);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(split, Is.EqualTo(2));
                Assert.That(ids, Has.All.Matches<string>(id => served.Contains($"\"uri\":\"../../../spartan-pictures/{id}\"")));
                Assert.That((alone.Content.Headers.ContentType!.MediaType, await alone.Content.ReadAsByteArrayAsync()), Is.EqualTo(("image/webp", Mask)));
                Assert.That(pack, Is.EqualTo(new byte[] { 4, 0, 0, 0, 5, 6, 7, 8, 4, 0, 0, 0, 1, 2, 3, 4 }));
                Assert.That((shown, unused), Is.EqualTo((0, 2)), "kept while a file shows them, however old");
            }
        }
        await TestDatabase.DropDatabase(connectionString, ifExists: true);
    }
}
