using System.Text.Json;
using System.Text.RegularExpressions;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Location;

public sealed partial class QiblaProjectionTests {
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    // Independent check of the great-circle initial bearing (vector form, not the atan2 form in QiblaCalculator).
    private static double IndependentBearing(double latitude, double longitude) {
        static (double X, double Y, double Z) Vector(double lat, double lon) {
            var la = lat * Math.PI / 180; var lo = lon * Math.PI / 180;
            return (Math.Cos(la) * Math.Cos(lo), Math.Cos(la) * Math.Sin(lo), Math.Sin(la));
        }
        var p = Vector(latitude, longitude);
        var k = Vector(QiblaCalculator.KaabaLatitudeDegrees, QiblaCalculator.KaabaLongitudeDegrees);
        var north = (X: -Math.Sin(latitude * Math.PI / 180) * Math.Cos(longitude * Math.PI / 180), Y: -Math.Sin(latitude * Math.PI / 180) * Math.Sin(longitude * Math.PI / 180), Z: Math.Cos(latitude * Math.PI / 180));
        var east = (X: -Math.Sin(longitude * Math.PI / 180), Y: Math.Cos(longitude * Math.PI / 180), Z: 0d);
        // Direction of the great circle towards the Kaaba = component of k perpendicular to p.
        var dot = (p.X * k.X) + (p.Y * k.Y) + (p.Z * k.Z);
        var d = (X: k.X - (dot * p.X), Y: k.Y - (dot * p.Y), Z: k.Z - (dot * p.Z));
        var e = (d.X * east.X) + (d.Y * east.Y) + (d.Z * east.Z);
        var n = (d.X * north.X) + (d.Y * north.Y) + (d.Z * north.Z);
        return QiblaProjection.Normalize(Math.Atan2(e, n) * 180 / Math.PI);
    }

    [Theory]
    // City, latitude, longitude, widely published Qibla bearing (degrees from true north, ±1°)
    [InlineData("New York", 40.7128, -74.0060, 58.5)]
    [InlineData("London", 51.5074, -0.1278, 119.0)]
    [InlineData("Jakarta", -6.2088, 106.8456, 295.2)]
    [InlineData("Sydney", -33.8688, 151.2093, 277.5)]
    [InlineData("Tokyo", 35.6762, 139.6503, 293.0)]
    [InlineData("Cape Town", -33.9249, 18.4241, 23.0)]
    public void Bearing_matches_an_independent_great_circle_calculation_and_published_values(string city, double latitude, double longitude, double published) {
        var bearing = QiblaCalculator.CalculateBearing(latitude, longitude);
        Assert.InRange(Math.Abs(QiblaProjection.SignedDelta(IndependentBearing(latitude, longitude), bearing)), 0, 1e-6);
        Assert.True(Math.Abs(QiblaProjection.SignedDelta(published, bearing)) <= 1.0, $"{city}: {bearing:0.00}° vs published {published}°");
    }

    [Fact]
    public void Snapshot_carries_wmm_declination_for_the_location() {
        var snapshot = Build(latitude: 52.3676, longitude: 4.9041);
        var expected = WorldMagneticModel.Current.Declination(52.3676, 4.9041, Now);
        Assert.Equal(expected, snapshot.GetProperty("declination").GetDouble(), 9);
        Assert.Equal("WMM-2025", snapshot.GetProperty("declinationModel").GetString());
        Assert.Equal("true", snapshot.GetProperty("headingReference").GetString());
    }

    [Fact]
    public void Auto_mode_never_exposes_a_stored_heading() {
        var snapshot = Build(headingMode: "auto", manualHeading: 42);
        Assert.Equal(JsonValueKind.Null, snapshot.GetProperty("heading").ValueKind);
        Assert.Equal("sensor", snapshot.GetProperty("state").GetString());
    }

    [Fact]
    public void Manual_mode_is_aligned_within_the_core_threshold() {
        var bearing = QiblaCalculator.CalculateBearing(52.3676, 4.9041);
        Assert.Equal("aligned", Build(headingMode: "manual", manualHeading: bearing - 2).GetProperty("state").GetString());
        Assert.Equal("manual", Build(headingMode: "manual", manualHeading: bearing - 10).GetProperty("state").GetString());
    }

    [Fact]
    public void Missing_location_is_an_explicit_state_not_a_needle() {
        var snapshot = Build(latitude: 0, longitude: 0);
        Assert.False(snapshot.GetProperty("hasLocation").GetBoolean());
        Assert.Equal("noLocation", snapshot.GetProperty("state").GetString());
    }

    [Theory]
    [InlineData("Smooth", 400)]
    [InlineData("Balanced", 200)]
    [InlineData("Fast", 80)]
    [InlineData("Raw", 0)]
    public void Smoothing_preferences_map_to_one_time_constant(string smoothing, int expectedMs) {
        Assert.Equal(expectedMs, Build(smoothing: smoothing).GetProperty("sensor").GetProperty("timeConstantMs").GetInt32());
    }

    [Fact]
    public void Browser_backend_does_not_persist_live_headings_and_only_adjusts_in_manual_mode() {
        var state = WebCoreExecutionEngine.Execute(null, "settings.update", Json(new {
            section = "locations", field = "value",
            value = new { latitude = 52.3676, longitude = 4.9041, timeZoneId = "Europe/Amsterdam", locationSource = "manual", useGps = false },
        })).State;
        var afterHeading = WebCoreExecutionEngine.Execute(state, "qibla.updateHeading", Json(new { heading = 123.0 }));
        Assert.Equal(JsonValueKind.Null, ToJson(afterHeading.Data).GetProperty("heading").ValueKind);

        var adjustedInAuto = WebCoreExecutionEngine.Execute(afterHeading.State, "qibla.adjustManualHeading", Json(new { delta = 15.0 }));
        var beforeAuto = WebCoreExecutionEngine.Execute(afterHeading.State, "qibla.setHeadingMode", Json(new { mode = "manual" }));
        var manual = WebCoreExecutionEngine.Execute(adjustedInAuto.State, "qibla.setHeadingMode", Json(new { mode = "manual" }));
        var initial = ToJson(beforeAuto.Data).GetProperty("heading").GetDouble();
        // The delta sent while in auto mode was ignored.
        Assert.Equal(initial, ToJson(manual.Data).GetProperty("heading").GetDouble(), 9);

        var adjusted = WebCoreExecutionEngine.Execute(manual.State, "qibla.adjustManualHeading", Json(new { delta = 15.0 }));
        Assert.Equal(QiblaProjection.Normalize(initial + 15), ToJson(adjusted.Data).GetProperty("heading").GetDouble(), 9);
    }

    [Fact]
    public void Both_backends_build_qibla_from_the_shared_projection_without_platform_specific_corrections() {
        var root = FindRepoRoot();
        var web = File.ReadAllText(Path.Combine(root, "WithinPrayer.Core", "Services", "WebCoreRpcDispatcher.cs"));
        var native = File.ReadAllText(Path.Combine(root, "WithinPrayer", "Services", "WebAppRpcHandler.cs"));
        Assert.Contains("QiblaProjection.Build(", web, StringComparison.Ordinal);
        Assert.Contains("QiblaProjection.Build(", native, StringComparison.Ordinal);
        // Declination is applied once, in the shared UI pipeline with Core's WMM value — never natively.
        Assert.DoesNotContain("GeomagneticField", native, StringComparison.Ordinal);
        // One smoothing step (UI, Core parameters): no platform low-pass filter, no per-process location cache.
        Assert.DoesNotMatch(LowPassEnabled(), native);
        Assert.DoesNotContain("_qiblaLoaded", native, StringComparison.Ordinal);
    }

    private static JsonElement Build(
        double latitude = 52.3676,
        double longitude = 4.9041,
        string headingMode = "auto",
        double manualHeading = 0,
        string smoothing = "Balanced") =>
        ToJson(QiblaProjection.Build(new QiblaInputs("en", latitude, longitude, "Amsterdam", "Netherlands", headingMode, manualHeading, "compass", "none", smoothing, "Normal", Now)));

    private static JsonElement ToJson(object? value) => JsonSerializer.SerializeToElement(value);
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    [GeneratedRegex(@"applyLowPassFilter:\s*true")]
    private static partial Regex LowPassEnabled();

    private static string FindRepoRoot() {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "WithinPrayer.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
