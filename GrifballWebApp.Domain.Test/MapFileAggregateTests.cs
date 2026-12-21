using GrifballWebApp.Domain.Halo;

namespace GrifballWebApp.Domain.Test;

[TestFixture]
public class MapFileAggregateTests
{
    private static readonly Guid Asset = Guid.Parse("b529f70d-0989-4d74-b688-baf51ca20f60");
    private static readonly Guid Version = Guid.Parse("f991948d-cf1e-4288-8ae7-7f3e64c88b74");
    private static readonly DateTime At = new(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Keep_Should_KeepTheFileAsHaloGaveIt()
    {
        var file = MapFile.Keep(Asset, Version, [1, 2, 3], At);

        Assert.That((file.MapAssetID, file.MapVersionID, file.Content, file.KeptAt), Is.EqualTo((Asset, Version, new byte[] { 1, 2, 3 }, At)));
    }

    [Test]
    public void Keep_Should_Refuse_When_TheFileIsEmptyOrMissing()
    {
        Assert.That(() => MapFile.Keep(Asset, Version, [], At), Throws.ArgumentException.With.Property("ParamName").EqualTo("content"));
        Assert.That(() => MapFile.Keep(Asset, Version, null!, At), Throws.ArgumentNullException);
    }
}
