using System.Buffers.Binary;
using System.Text.Json.Nodes;
using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Domain.Players;

namespace GrifballWebApp.Application.Test;

/// <summary>Taking the coatings' pictures out of a rendered model's GLB.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SpartanModelPicturesUnitTests
{
    private static readonly byte[] Baked = [1, 1, 1, 1, 1], Mask = [2, 2, 2], Swatch = [3, 3, 3, 3], Blade = [4, 4], Vertices = [5, 5, 5, 5, 5, 5], Packed = [6, 6, 6];

    /// <summary>A model in small: a baked picture, a coating's mask and swatch (the swatch twice), one picture a coating and a
    /// blade both show, and two accessors, one of a compressed view.</summary>
    private static byte[] Model()
    {
        byte[][] views = [Baked, Mask, Swatch, Swatch, Blade, Vertices, Packed];
        var places = new List<int>();
        var bin = new List<byte>();
        foreach (var view in views)
        {
            places.Add(bin.Count);
            bin.AddRange(view);
            while (bin.Count % 4 != 0)
                bin.Add(0);
        }
        string View(int i) => $$"""{"buffer":0,"byteOffset":{{places[i]}},"byteLength":{{views[i].Length}} }""";
        var json = $$"""
            {
              "asset": {"version": "2.0"},
              "buffers": [{"byteLength": {{bin.Count}}}, {"byteLength": 99, "extensions": {"EXT_meshopt_compression": {"fallback": true} } }],
              "bufferViews": [{{string.Join(",", Enumerable.Range(0, 6).Select(View))}},
                {"buffer": 1, "byteOffset": 8, "byteLength": 24, "extensions": {"EXT_meshopt_compression": {"buffer": 0, "byteOffset": {{places[6]}}, "byteLength": 3, "byteStride": 12, "count": 2, "mode": "ATTRIBUTES"} } }],
              "accessors": [{"bufferView": 5, "count": 1}, {"bufferView": 6, "count": 2}, {"count": 3, "sparse": {"count": 1, "indices": {"bufferView": 5}, "values": {"bufferView": 5} } }],
              "images": [{"bufferView": 0, "mimeType": "image/jpeg"}, {"bufferView": 1, "mimeType": "image/webp"}, {"bufferView": 2, "mimeType": "image/webp"},
                {"bufferView": 3, "mimeType": "image/webp"}, {"bufferView": 4, "mimeType": "image/png"}],
              "textures": [{"source": 0}, {"extensions": {"EXT_texture_webp": {"source": 1} } }, {"extensions": {"EXT_texture_webp": {"source": 2} } },
                {"extensions": {"EXT_texture_webp": {"source": 3} } }, {"source": 4}],
              "materials": [
                {"name": "armor", "pbrMetallicRoughness": {"baseColorTexture": {"index": 0, "texCoord": 1}, "metallicFactor": 1}, "extensions": {"PLAYGRIFBALL_infinite_coating": {
                  "texCoord": 1, "textures": {"mask0": 1, "asg": 4}, "zones": [{"gradient": 2, "normal": 3}, null, {"gradient": 2, "normal": null}]} } },
                {"name": "blade", "extensions": {"PLAYGRIFBALL_energy_sword": {"textures": {"AlphaMap": 4}, "values": {"index": 0.5} } } }]
            }
            """;
        return Glb(json, [.. bin]);
    }

    private static byte[] Glb(string json, byte[] bin)
    {
        var text = System.Text.Encoding.UTF8.GetBytes(json.PadRight((json.Length + 3) & ~3));
        var glb = new byte[28 + text.Length + bin.Length];
        uint[] header = [0x46546C67, 2, (uint)glb.Length, (uint)text.Length, 0x4E4F534A];
        for (var i = 0; i < header.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(i * 4), header[i]);
        text.CopyTo(glb, 20);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(20 + text.Length), (uint)bin.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(24 + text.Length), 0x004E4942);
        bin.CopyTo(glb, 28 + text.Length);
        return glb;
    }

    private static (JsonNode Json, byte[] Bin) Read(byte[] glb)
    {
        var length = BitConverter.ToInt32(glb, 12);
        Assert.That(BitConverter.ToInt32(glb, 8), Is.EqualTo(glb.Length), "the length the header gives");
        Assert.That(BitConverter.ToInt32(glb, 20 + length), Is.EqualTo(glb.Length - 28 - length), "the length of its bytes");
        return (JsonNode.Parse(glb.AsSpan(20, length))!, glb[(28 + length)..]);
    }

    private static byte[] Bytes((JsonNode Json, byte[] Bin) model, int view)
    {
        var at = model.Json["bufferViews"]![view]!;
        at = at["extensions"]?["EXT_meshopt_compression"] ?? at;
        var from = at["byteOffset"]?.GetValue<int>() ?? 0;
        return model.Bin[from..(from + at["byteLength"]!.GetValue<int>())];
    }

    [Test]
    public void Split_TakesOutWhatOnlyCoatingsShow_EachPictureOnce()
    {
        var split = SpartanModelPictures.Split(Model());

        var images = Read(split.Content).Json["images"]!.AsArray();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(split.Pictures.Select(p => (p.Id, p.ContentType)), Is.EqualTo(new[] { (SpartanPicture.IdOf(Mask), "image/webp"), (SpartanPicture.IdOf(Swatch), "image/webp") }));
            Assert.That(split.Pictures.Select(p => p.Content), Is.EqualTo(new[] { Mask, Swatch }));
            Assert.That(images.Select(i => i!["uri"]?.GetValue<string>()), Is.EqualTo(new[]
            {
                null, SpartanModelPictures.AddressOf(SpartanPicture.IdOf(Mask)), SpartanModelPictures.AddressOf(SpartanPicture.IdOf(Swatch)), SpartanModelPictures.AddressOf(SpartanPicture.IdOf(Swatch)), null,
            }), "the baked look's picture and the blade's stay in the file");
            Assert.That(images[1]!["bufferView"], Is.Null);
        }
    }

    [Test]
    public void AddressOf_LeadsFromAUsersFileToThePicture()
        => Assert.That(new Uri(new Uri("https://x/api/users/7/spartan/glb-lite?v=1"), SpartanModelPictures.AddressOf("ab")).AbsoluteUri, Is.EqualTo("https://x/api/spartan-pictures/ab"));

    [Test]
    public void Split_KeepsEverythingElse_AsItWas()
    {
        var before = Read(Model());
        var after = Read(SpartanModelPictures.Split(Model()).Content);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(after.Json["bufferViews"]!.AsArray(), Has.Count.EqualTo(4));
            Assert.That(Bytes(after, after.Json["images"]![0]!["bufferView"]!.GetValue<int>()), Is.EqualTo(Baked));
            Assert.That(Bytes(after, after.Json["images"]![4]!["bufferView"]!.GetValue<int>()), Is.EqualTo(Blade));
            Assert.That(Bytes(after, after.Json["accessors"]![0]!["bufferView"]!.GetValue<int>()), Is.EqualTo(Vertices));
            var packed = after.Json["accessors"]![1]!["bufferView"]!.GetValue<int>();
            Assert.That(Bytes(after, packed), Is.EqualTo(Packed));
            Assert.That(after.Json["bufferViews"]![packed]!["byteOffset"]!.GetValue<int>(), Is.EqualTo(8), "a compressed view's own place is in the buffer that is not in the file");
            Assert.That(Bytes(after, after.Json["accessors"]![2]!["sparse"]!["values"]!["bufferView"]!.GetValue<int>()), Is.EqualTo(Vertices));
            Assert.That(after.Bin, Has.Length.EqualTo(after.Json["buffers"]![0]!["byteLength"]!.GetValue<int>()).And.Length.LessThan(before.Bin.Length));
            foreach (var key in new[] { "materials", "textures" })
                Assert.That(JsonNode.DeepEquals(after.Json[key], before.Json[key]), Is.True, key);
        }
    }

    [Test]
    public void Split_ASplitModelAgain_FindsNothing()
    {
        var once = SpartanModelPictures.Split(Model()).Content;

        var again = SpartanModelPictures.Split(once);

        Assert.That((again.Content, again.Pictures.Count), Is.EqualTo((once, 0)));
    }

    private static IEnumerable<TestCaseData> NotSplit()
    {
        yield return new TestCaseData(System.Text.Encoding.UTF8.GetBytes("no model")).SetArgDisplayNames("text");
        yield return new TestCaseData(new byte[40]).SetArgDisplayNames("zeros");
        yield return new TestCaseData(Glb("""{"asset":{"version":"2.0"}}""", [])).SetArgDisplayNames("no materials");
        yield return new TestCaseData(Glb("not json", [])).SetArgDisplayNames("broken JSON");
        yield return new TestCaseData(Model()[..60]).SetArgDisplayNames("cut off");
        yield return new TestCaseData(Glb("""{"materials":[{"extensions":{"PLAYGRIFBALL_infinite_coating":{"textures":{"asg":7}}}}],"textures":[],"images":[],"bufferViews":[]}""", [])).SetArgDisplayNames("a texture that is not there");
    }

    [TestCaseSource(nameof(NotSplit))]
    public void Split_LeavesAFileItCannotSplit_AsItIs(byte[] file)
    {
        var split = SpartanModelPictures.Split(file);

        Assert.That((split.Content, split.Pictures.Count), Is.EqualTo((file, 0)));
    }
}
