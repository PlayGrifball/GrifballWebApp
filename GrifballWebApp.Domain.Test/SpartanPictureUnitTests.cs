using GrifballWebApp.Domain.Players;

namespace GrifballWebApp.Domain.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SpartanPictureUnitTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Of_IsKnownByItsContent()
    {
        var picture = SpartanPicture.Of([1, 2, 3], "image/webp", Now);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(picture.Id, Is.EqualTo("039058c6f2c0cb492c533b0a4d14ef77"), "the start of the content's SHA-256");
            Assert.That(picture.Id, Is.EqualTo(SpartanPicture.IdOf([1, 2, 3])).And.Not.EqualTo(SpartanPicture.IdOf([1, 2, 4])));
            Assert.That((picture.ContentType, picture.Content, picture.NamedAt), Is.EqualTo(("image/webp", new byte[] { 1, 2, 3 }, Now)));
        }
    }

    [TestCase(0, "image/webp")]
    [TestCase(1, " ")]
    [TestCase(1, null)]
    public void Of_RefusesAPicture_WithoutContentOrType(int length, string? type)
        => Assert.Throws<ArgumentException>(() => SpartanPicture.Of(new byte[length], type!, Now));

    [Test]
    public void Of_RefusesATypeTooLongToKeep()
        => Assert.Throws<ArgumentException>(() => SpartanPicture.Of([1], new string('x', SpartanPicture.MaxContentTypeLength + 1), Now));

    [TestCase("039058c6f2c0cb492c533b0a4d14ef77", true)]
    [TestCase("039058C6F2C0CB492C533B0A4D14EF77", false)]
    [TestCase("039058c6f2c0cb492c533b0a4d14ef7", false)]
    [TestCase("../058c6f2c0cb492c533b0a4d14ef77", false)]
    [TestCase(null, false)]
    public void IsId_IsHowAnIdIsWritten(string? id, bool expected) => Assert.That(SpartanPicture.IsId(id), Is.EqualTo(expected));
}
