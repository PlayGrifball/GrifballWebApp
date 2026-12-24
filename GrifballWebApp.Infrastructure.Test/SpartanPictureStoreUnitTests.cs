using System.Buffers.Binary;
using System.Text;
using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.Spartan;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>The rendered models' shared pictures as they are kept: once each, as long as a file shows them.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SpartanPictureStoreUnitTests : SqliteContextFixture
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Common = [1, 1, 1, 1], Mine = [2, 2, 2, 2], Yours = [3, 3, 3, 3];

    private readonly FakeTimeProvider _time = new(Start);
    private SpartanPictureStore Store => new(Context, _time);

    /// <summary>A model whose one coating shows these pictures (of four bytes each).</summary>
    private static byte[] Model(params byte[][] pictures)
    {
        string List(Func<int, string> each) => string.Join(",", Enumerable.Range(0, pictures.Length).Select(each));
        var json = $$"""
            {"buffers":[{"byteLength":{{pictures.Length * 4}} }],
             "bufferViews":[{{List(i => $$"""{"buffer":0,"byteOffset":{{i * 4}},"byteLength":4}""")}}],
             "images":[{{List(i => $$"""{"bufferView":{{i}},"mimeType":"image/webp"}""")}}],
             "textures":[{{List(i => $$"""{"source":{{i}} }""")}}],
             "materials":[{"extensions":{"PLAYGRIFBALL_infinite_coating":{"textures":{ {{List(i => $"\"t{i}\":{i}")}} } } } }]}
            """;
        var text = Encoding.UTF8.GetBytes(json.PadRight((json.Length + 3) & ~3));
        var glb = new List<byte>();
        foreach (var number in new[] { 0x46546C67, 2, 28 + text.Length + (pictures.Length * 4), text.Length, 0x4E4F534A })
            Add(number);
        glb.AddRange(text);
        Add(pictures.Length * 4);
        Add(0x004E4942);
        glb.AddRange(pictures.SelectMany(p => p));
        return [.. glb];

        void Add(int number)
        {
            var bytes = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, number);
            glb.AddRange(bytes);
        }
    }

    private async Task<int> RenderAsync(int n, params (string Name, byte[] Content)[] oldFiles)
    {
        var user = User.Seed(userName: $"u{n}", displayName: $"Player {n}", xboxUser: XboxUser.FromXbox(900 + n, $"gt{n}"));
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        Context.UserSpartanRenders.Add(new UserSpartanRender { UserId = user.Id, State = UserSpartanRenderState.Done, RequestedAt = Start.UtcDateTime });
        foreach (var (name, content) in oldFiles)
            Context.UserSpartanFiles.Add(new UserSpartanFile { UserId = user.Id, Name = name, ContentType = SpartanPictureStore.ModelType, Content = content });
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        return user.Id;
    }

    private async Task KeepAsync(int userId, string name, byte[] content, string type = SpartanPictureStore.ModelType)
    {
        await Store.KeepAsync(new UserSpartanFile { UserId = userId, Name = name, ContentType = type, Content = content }, CancellationToken.None);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    private Task<List<string>> KeptAsync() => Context.SpartanPictures.AsNoTracking().OrderBy(p => p.Id).Select(p => p.Id).ToListAsync();
    private static string[] IdsOf(params byte[][] pictures) => [.. pictures.Select(p => SpartanPicture.IdOf(p)).Order(StringComparer.Ordinal)];
    private Task<UserSpartanFile> FileAsync(int userId, string name) => Context.UserSpartanFiles.AsNoTracking().Include(f => f.Pictures).SingleAsync(f => f.UserId == userId && f.Name == name);

    [Test]
    public async Task KeepAsync_KeepsAPictureTwoPlayersShowOnce()
    {
        var (first, second) = (await RenderAsync(1), await RenderAsync(2));

        await KeepAsync(first, "glb-lite", Model(Common, Mine));
        await KeepAsync(second, "glb-lite", Model(Common, Yours));

        var file = await FileAsync(second, "glb-lite");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await KeptAsync(), Is.EqualTo(IdsOf(Common, Mine, Yours)));
            Assert.That(file.Pictures.Select(p => p.PictureId), Is.EquivalentTo(IdsOf(Common, Yours)));
            Assert.That(Encoding.UTF8.GetString(file.Content), Does.Contain("spartan-pictures/" + SpartanPicture.IdOf(Common)));
            Assert.That((await Store.GetAsync(SpartanPicture.IdOf(Common), CancellationToken.None))!.Content, Is.EqualTo(Common));
            Assert.That(await Store.GetAsync(SpartanPicture.IdOf([9]), CancellationToken.None), Is.Null);
        }
    }

    [Test]
    public async Task KeepAsync_KeepsAFileWithoutSharedPictures_AsItIs()
    {
        var user = await RenderAsync(1);

        await KeepAsync(user, "stance-body", Model(Common), "image/png");
        await KeepAsync(user, "glb", [1, 2, 3]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await FileAsync(user, "stance-body")).Content, Is.EqualTo(Model(Common)));
            Assert.That((await FileAsync(user, "glb")).Content, Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(await KeptAsync(), Is.Empty);
        }
    }

    [Test]
    public async Task SplitOldFilesAsync_SplitsTheFilesKeptBefore_AFewARun_WithoutARender()
    {
        var user = await RenderAsync(1, ("glb", Model(Common, Mine)), ("glb-lite", Model(Common)), ("glb-phone", [7]), ("fp-arms", Model(Yours)));

        var none = await Store.SplitOldFilesAsync(0, CancellationToken.None);
        var first = await Store.SplitOldFilesAsync(3, CancellationToken.None);
        var second = await Store.SplitOldFilesAsync(3, CancellationToken.None);
        var last = await Store.SplitOldFilesAsync(3, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((none, first, second, last), Is.EqualTo((0, 3, 1, 0)));
            Assert.That(await KeptAsync(), Is.EqualTo(IdsOf(Common, Mine, Yours)));
            Assert.That((await FileAsync(user, "glb")).Pictures.Select(p => p.PictureId), Is.EquivalentTo(IdsOf(Common, Mine)));
            Assert.That((await FileAsync(user, "glb-phone")).Content, Is.EqualTo(new byte[] { 7 }));
            Assert.That((await Context.UserSpartanRenders.AsNoTracking().SingleAsync()).State, Is.EqualTo(UserSpartanRenderState.Done), "nothing is asked for again");
            Assert.That(Context.ChangeTracker.Entries(), Is.Empty);
        }
    }

    [Test]
    public async Task LetGoOfUnusedAsync_DeletesAPicture_OnceNoFileHasShownItForLong()
    {
        var (first, second) = (await RenderAsync(1), await RenderAsync(2));
        await KeepAsync(first, "glb-lite", Model(Common, Mine));
        await KeepAsync(second, "glb-lite", Model(Common));
        await Context.UserSpartanFiles.Where(f => f.UserId == first).ExecuteDeleteAsync();

        _time.Advance(SpartanPicture.KeptUnused);
        var early = await Store.LetGoOfUnusedAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(1));
        var gone = await Store.LetGoOfUnusedAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((early, gone), Is.EqualTo((0, 1)));
            Assert.That(await KeptAsync(), Is.EqualTo(IdsOf(Common)), "one still shown stays, however old");
        }
    }

    [Test]
    public async Task KeepAsync_APictureNamedAgain_StaysAsLongAsANewOne()
    {
        var user = await RenderAsync(1);
        await KeepAsync(user, "glb-lite", Model(Mine));
        _time.Advance(SpartanPicture.KeptUnused + TimeSpan.FromDays(1));
        await KeepAsync(user, "glb", Model(Mine));
        await Context.UserSpartanFiles.ExecuteDeleteAsync();

        Assert.That(await Store.LetGoOfUnusedAsync(CancellationToken.None), Is.Zero);
    }
}
