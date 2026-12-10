using System.Globalization;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Location;

/// <summary>
/// Verifies the embedded model against NOAA's official WMM2025 test values
/// (Location/TestData, copied unchanged from the WMM2025 release).
/// </summary>
public sealed class WorldMagneticModelTests {
    private const string DeclinationTestFile = "WMM2025_TestValues.txt";   // 100 points: decimal year, HAE km, lat, lon, D, I, H, X, Y, Z, F, …
    private const string FieldTestFile = "WMM2025_TEST_VALUES.txt";        // 12 points: date, HAE km, lat, lon, X, Y, Z, H, F, I, D, …

    [Fact]
    public void Embedded_model_is_the_official_release() {
        var model = WorldMagneticModel.Current;
        Assert.Equal("WMM-2025", model.Name);
        Assert.Equal(2025.0, model.Epoch);
        Assert.Equal(12, model.Degree);
        Assert.Equal(2030.0, model.ValidUntil);
    }

    public static IEnumerable<object[]> DeclinationPoints() =>
        ReadRows(DeclinationTestFile).Select(row => new object[] { row[0], row[1], row[2], row[3], row[4], row[5] });

    [Theory]
    [MemberData(nameof(DeclinationPoints))]
    public void Declination_and_inclination_match_noaa_test_values(double year, double altitudeKm, double latitude, double longitude, double declination, double inclination) {
        var field = WorldMagneticModel.Current.Calculate(latitude, longitude, altitudeKm, year);
        // NOAA publishes these to two decimals; allow rounding.
        Assert.InRange(field.DeclinationDegrees, declination - 0.0051, declination + 0.0051);
        Assert.InRange(field.InclinationDegrees, inclination - 0.0051, inclination + 0.0051);
        Assert.True(field.WithinModelValidity);
    }

    public static IEnumerable<object[]> FieldPoints() =>
        ReadRows(FieldTestFile).Select(row => new object[] { row[0], row[1], row[2], row[3], row[4], row[5], row[6], row[10] });

    [Theory]
    [MemberData(nameof(FieldPoints))]
    public void Field_components_match_noaa_test_values(double year, double altitudeKm, double latitude, double longitude, double x, double y, double z, double declination) {
        var field = WorldMagneticModel.Current.Calculate(latitude, longitude, altitudeKm, year);
        Assert.InRange(field.NorthNt, x - 0.051, x + 0.051);
        Assert.InRange(field.EastNt, y - 0.051, y + 0.051);
        Assert.InRange(field.DownNt, z - 0.051, z + 0.051);
        Assert.InRange(field.DeclinationDegrees, declination - 0.0051, declination + 0.0051);
    }

    [Fact]
    public void Dates_outside_the_model_window_are_flagged() {
        Assert.False(WorldMagneticModel.Current.Calculate(52, 5, 0, 2031.0).WithinModelValidity);
        Assert.True(WorldMagneticModel.Current.Calculate(52, 5, 0, 2026.9).WithinModelValidity);
    }

    [Fact]
    public void Decimal_year_conversion_is_utc_based() {
        Assert.Equal(2025.0, WorldMagneticModel.ToDecimalYear(new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)), 9);
        Assert.Equal(2025.5, WorldMagneticModel.ToDecimalYear(new DateTime(2025, 7, 2, 12, 0, 0, DateTimeKind.Utc)), 9);
    }

    private static IEnumerable<double[]> ReadRows(string fileName) {
        var path = Path.Combine(AppContext.BaseDirectory, "Location", "TestData", fileName);
        foreach (var line in File.ReadLines(path)) {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            yield return trimmed
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(value => value == "NaN" ? double.NaN : double.Parse(value, CultureInfo.InvariantCulture))
                .ToArray();
        }
    }
}
