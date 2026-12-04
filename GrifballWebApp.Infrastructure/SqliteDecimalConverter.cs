using System.Globalization;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GrifballWebApp.Infrastructure;

/// <summary>
/// A decimal on SQLite, stored as a double so SQLite can sum, sort and compare it (GrifballContext.ConfigureConventions).
/// Read back as the decimal it was: the double's 15 significant digits (66.667). Since .NET 11, a double converts to the
/// decimal of its exact binary value (66.667000000000001591615728103m); before, to its 15 significant digits, which is
/// what EF's own decimal-to-double conversion read back, and what the other servers' decimal columns hold.
/// </summary>
public sealed class SqliteDecimalConverter() : ValueConverter<decimal, double>(
    v => (double)v,
    v => FromDouble(v))
{
    /// <summary>A double as the decimal of its 15 significant digits.</summary>
    public static decimal FromDouble(double value)
        => decimal.Parse(value.ToString("G15", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
}
