using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using GrifballWebApp.Domain.Players;

namespace GrifballWebApp.Application.Spartan;

/// <summary>A picture taken out of a model.</summary>
public sealed record SpartanModelPicture(string Id, string ContentType, byte[] Content);

/// <summary>A model without the pictures it shares with other Spartans' (it names them), and those pictures, each once.</summary>
public sealed record SplitSpartanModel(byte[] Content, IReadOnlyList<SpartanModelPicture> Pictures);

/// <summary>
/// Takes the pictures of a rendered model's armor coatings out of its GLB. Every player's file holds them, and most are the
/// same in the next player's (a wear pattern, a part's masks). In the file each becomes an image with an address
/// (<c>../../../spartan-pictures/{id}</c>, seen from <c>users/{id}/spartan/{name}</c>), which glTF allows: a viewer that
/// knows nothing of shared pictures still loads them. A viewer that draws the baked look (a phone) never asks for them.
/// </summary>
public static class SpartanModelPictures
{
    private const uint Magic = 0x46546C67, JsonChunk = 0x4E4F534A, BinChunk = 0x004E4942;
    private const int HeaderLength = 12, ChunkHeaderLength = 8;
    private const string Coating = "PLAYGRIFBALL_infinite_coating", Webp = "EXT_texture_webp";

    /// <summary>Where a file of a user's render finds a shared picture.</summary>
    public static string AddressOf(string pictureId) => "../../../spartan-pictures/" + pictureId;

    /// <summary>
    /// The model split; the file as it is, without pictures, when it is no GLB, wears no coating or cannot be read (a file
    /// is always kept, whole if need be).
    /// </summary>
    public static SplitSpartanModel Split(byte[] glb)
    {
        try
        {
            return TrySplit(glb) ?? new(glb, []);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or FormatException or IndexOutOfRangeException or OverflowException)
        {
            return new(glb, []);
        }
    }

    private static SplitSpartanModel? TrySplit(byte[] glb)
    {
        if (Read(glb) is not { } chunks || JsonNode.Parse(glb.AsSpan(chunks.Json)) is not JsonObject gltf)
            return null;
        if (gltf["materials"] is not JsonArray materials || gltf["textures"] is not JsonArray textures || gltf["images"] is not JsonArray images || gltf["bufferViews"] is not JsonArray views)
            return null;

        var shared = SharedImages(materials, textures, images);
        if (shared.Count == 0)
            return null;
        var bin = glb.AsMemory(chunks.Bin);
        var pictures = new Dictionary<string, SpartanModelPicture>(StringComparer.Ordinal);
        foreach (var image in shared)
        {
            var view = views[image["bufferView"]!.GetValue<int>()]!;
            var content = bin.Slice(IntOf(view, "byteOffset"), IntOf(view, "byteLength")).ToArray();
            var type = image["mimeType"]!.GetValue<string>();
            var id = SpartanPicture.IdOf(content);
            pictures.TryAdd(id, new(id, type, content));
            image.Remove("bufferView");
            image["uri"] = AddressOf(id);
        }
        return new(Write(gltf, views, bin), [.. pictures.Values]);
    }

    private static int IntOf(JsonNode node, string key) => node[key]?.GetValue<int>() ?? 0;

    /// <summary>The images in the file that only coatings show: one a baked look or a blade shows too stays in the file.</summary>
    private static List<JsonObject> SharedImages(JsonArray materials, JsonArray textures, JsonArray images)
    {
        var coatings = new HashSet<int>();
        var others = new HashSet<int>();
        foreach (var material in materials.OfType<JsonObject>())
        {
            foreach (var (key, value) in material)
            {
                if (key != "extensions")
                    TexturesUnder(value, others);
            }
            foreach (var (name, extension) in material["extensions"] as JsonObject ?? [])
                TexturesUnder(extension, name == Coating ? coatings : others);
        }
        int[] SourcesOf(IEnumerable<int> of) => [.. of.Select(i => SourceOf(textures[i]!)).Distinct()];
        return [.. SourcesOf(coatings).Except(SourcesOf(others)).Select(i => (JsonObject)images[i]!).Where(i => i["bufferView"] is not null && i["mimeType"] is not null)];
    }

    private static int SourceOf(JsonNode texture) => (texture["extensions"]?[Webp]?["source"] ?? texture["source"])!.GetValue<int>();

    /// <summary>
    /// Every texture named under <paramref name="node"/>: a texture info's <c>index</c>, each value of a <c>textures</c>
    /// object, and a coating zone's <c>gradient</c> and <c>normal</c> (our extensions name textures by plain numbers).
    /// </summary>
    private static void TexturesUnder(JsonNode? node, HashSet<int> found)
    {
        if (node is JsonArray list)
        {
            foreach (var item in list)
                TexturesUnder(item, found);
            return;
        }
        foreach (var (key, value) in node as JsonObject ?? [])
        {
            if (key == "textures" && value is JsonObject slots)
                found.UnionWith(slots.Select(s => s.Value).OfType<JsonValue>().Select(v => v.GetValue<int>()));
            else if (key is "index" or "gradient" or "normal" && value is JsonValue number && number.TryGetValue<int>(out var texture))
                found.Add(texture);
            else
                TexturesUnder(value, found);
        }
    }

    private static (Range Json, Range Bin)? Read(byte[] glb)
    {
        if (glb.Length < HeaderLength + ChunkHeaderLength || At(glb, 0) != Magic || At(glb, HeaderLength + 4) != JsonChunk)
            return null;
        var json = HeaderLength + ChunkHeaderLength;
        var jsonEnd = checked(json + (int)At(glb, HeaderLength));
        var bin = jsonEnd + ChunkHeaderLength;
        if (bin > glb.Length || At(glb, jsonEnd + 4) != BinChunk)
            return null;
        return (json..jsonEnd, bin..checked(bin + (int)At(glb, jsonEnd)));
    }

    private static uint At(byte[] glb, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(offset));

    /// <summary>The GLB anew, holding only the buffer views something in it still reads.</summary>
    private static byte[] Write(JsonObject gltf, JsonArray views, ReadOnlyMemory<byte> bin)
    {
        var users = ViewUsers(gltf).ToList();
        var parts = new List<ReadOnlyMemory<byte>>();
        var kept = new JsonArray();
        var places = new Dictionary<int, int>();
        var length = 0;
        foreach (var old in users.Select(u => u["bufferView"]!.GetValue<int>()).Distinct().Order())
        {
            var view = views[old]!.DeepClone();
            // A compressed view's bytes are where its extension says; the view itself is of a buffer that is not in the file
            var stored = view["extensions"]?["EXT_meshopt_compression"] ?? view;
            if (IntOf(stored, "buffer") == 0)
            {
                parts.Add(bin.Slice(IntOf(stored, "byteOffset"), IntOf(stored, "byteLength")));
                stored["byteOffset"] = length;
                length = Padded(checked(length + parts[^1].Length));
            }
            places[old] = kept.Count;
            kept.Add(view);
        }
        foreach (var user in users)
            user["bufferView"] = places[user["bufferView"]!.GetValue<int>()];
        gltf["bufferViews"] = kept;
        gltf["buffers"]![0]!["byteLength"] = length;

        var json = JsonSerializer.SerializeToUtf8Bytes(gltf);
        var jsonLength = Padded(json.Length);
        var glb = new byte[HeaderLength + ChunkHeaderLength + jsonLength + ChunkHeaderLength + length];
        uint[] header = [Magic, 2, (uint)glb.Length, (uint)jsonLength, JsonChunk];
        for (var i = 0; i < header.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(i * 4), header[i]);
        var at = HeaderLength + ChunkHeaderLength;
        glb.AsSpan(at, jsonLength).Fill((byte)' ');
        json.CopyTo(glb, at);
        at += jsonLength;
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(at), (uint)length);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(at + 4), BinChunk);
        at += ChunkHeaderLength;
        foreach (var part in parts)
        {
            part.CopyTo(glb.AsMemory(at));
            at += Padded(part.Length);
        }
        return glb;
    }

    private static int Padded(int length) => (length + 3) & ~3;

    /// <summary>What names a buffer view: accessors (a sparse one's two parts) and images.</summary>
    private static IEnumerable<JsonNode> ViewUsers(JsonObject gltf)
    {
        var accessors = (gltf["accessors"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        return accessors
            .Concat(accessors.Select(a => a["sparse"]).OfType<JsonObject>().SelectMany(s => new[] { s["indices"], s["values"] }).OfType<JsonObject>())
            .Concat((gltf["images"] as JsonArray ?? []).OfType<JsonObject>())
            .Where(user => user["bufferView"] is not null);
    }
}
