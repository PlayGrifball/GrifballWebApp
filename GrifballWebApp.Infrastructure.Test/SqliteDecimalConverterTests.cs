using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// SQLite stores a decimal as a double (GrifballContext.ConfigureConventions). Read back, it is the decimal it was: the
/// double's 15 significant digits, as .NET's own conversion gave before .NET 11, which converts the exact binary value
/// (66.667 to 66.667000000000001591615728103).
/// </summary>
[TestFixture]
public class SqliteDecimalConverterTests
{
    private static readonly SqliteDecimalConverter Converter = new();

    [TestCase(66.667, "66.667")]
    [TestCase(0.1 + 0.2, "0.3")]
    [TestCase(-0.125, "-0.125")]
    [TestCase(1e20, "100000000000000000000")]
    [TestCase(1.5e-10, "0.00000000015")]
    [TestCase(0d, "0")]
    public void Read_ADouble_IsItsFifteenSignificantDigits(double stored, string expected)
        => Assert.That(Converter.ConvertFromProvider(stored), Is.EqualTo(decimal.Parse(expected, CultureInfo.InvariantCulture)));

    [TestCase("66.667")]
    [TestCase("0.125")]
    [TestCase("-1500.5")]
    [TestCase("1.45")]
    public void AWrittenDecimal_ReadsBackAsItWas(string value)
    {
        var written = decimal.Parse(value, CultureInfo.InvariantCulture);
        Assert.That(Converter.ConvertFromProvider(Converter.ConvertToProvider(written)), Is.EqualTo(written));
    }

    // The SQLite model's decimals all use it (not EF's own cast); Postgres', which stores decimals as numeric, doesn't
    [Test]
    public void TheSqliteModel_StoresEveryDecimalThroughIt()
    {
        using var sqlite = new GrifballContext(new DbContextOptionsBuilder<GrifballContext>()
            .UseGrifballDatabase(DatabaseProvider.Sqlite, "Data Source=:memory:").Options);
        using var postgres = new GrifballContext(new DbContextOptionsBuilder<GrifballContext>()
            .UseGrifballDatabase(DatabaseProvider.Postgres, "Host=offline;Database=x").Options);

        var decimals = sqlite.Model.GetEntityTypes().SelectMany(e => e.GetProperties())
            .Where(p => (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType) == typeof(decimal)).ToList();
        var postgresDecimals = postgres.Model.GetEntityTypes().SelectMany(e => e.GetProperties())
            .Where(p => (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType) == typeof(decimal));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(decimals, Is.Not.Empty);
            Assert.That(decimals.Select(p => p.GetTypeMapping().Converter?.GetType()), Is.All.EqualTo(typeof(SqliteDecimalConverter)));
            Assert.That(postgresDecimals.Select(p => p.GetTypeMapping().Converter?.GetType()), Has.None.EqualTo(typeof(SqliteDecimalConverter)));
        }
    }
}
