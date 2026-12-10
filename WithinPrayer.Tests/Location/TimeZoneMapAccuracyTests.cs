using System.Collections.Concurrent;
using System.Text;
using GeoTimeZone;
using NodaTime;
using WithinPrayer.Core.Services;
using Xunit.Abstractions;

namespace WithinPrayer.Tests.Location;

/// <summary>
/// The apps ship a light time-zone map (TimeZoneMap, 3 MB) instead of the full GeoTimeZone borders (25 MB). These
/// tests compare the two. What counts is the clock: two zones that show the same time at every moment from 2024 to 2035
/// (Amsterdam and Berlin) are the same for prayer times. The sea (Etc/GMT±N) is not compared.
/// </summary>
public sealed class TimeZoneMapAccuracyTests(ITestOutputHelper output) {
    private static readonly ConcurrentDictionary<string, string> Signatures = new(StringComparer.Ordinal);

    [Fact]
    public void Every_catalogue_city_gets_the_same_clock_as_the_full_borders() {
        var wrong = new List<string>();
        var compared = 0;
        foreach (var place in WebCatalog.Places) {
            var full = Full(place.Latitude, place.Longitude);
            if (full == null) continue;
            compared++;
            var light = TimeZoneMap.Lookup(place.Latitude, place.Longitude);
            if (light == null || Signature(light) != Signature(full)) wrong.Add($"{place.City}, {place.Country}: {light ?? "none"} instead of {full}");
        }
        output.WriteLine($"{compared} cities compared, {wrong.Count} with another clock");
        Assert.True(compared > 900, $"only {compared} cities compared");
        Assert.Empty(wrong);
    }

    [Fact]
    public void A_million_places_worldwide_get_the_same_clock_except_right_at_borders() {
        const int count = 1_000_000;
        var random = new Random(20261205);
        var points = new (double Lat, double Lon)[count];
        for (var i = 0; i < count; i++) {
            // Uniform over the globe's surface.
            points[i] = (Math.Asin(2 * random.NextDouble() - 1) * 180 / Math.PI, random.NextDouble() * 360 - 180);
        }

        var land = 0;
        var mismatches = new ConcurrentBag<(double Lat, double Lon, string? Light, string Full)>();
        Parallel.For(0, count, () => 0, (i, _, local) => {
            var (lat, lon) = points[i];
            var full = Full(lat, lon);
            if (full == null) return local;
            var light = TimeZoneMap.Lookup(lat, lon);
            if (light == null || Signature(light) != Signature(full)) mismatches.Add((lat, lon, light, full));
            return local + 1;
        }, local => Interlocked.Add(ref land, local));

        // "No answer" (the map says sea: coastal water and specks of land smaller than its samples) is not a wrong
        // clock: the app then keeps the zone it has, or the phone's own zone for GPS. A wrong clock is.
        var noAnswer = mismatches.Count(m => m.Light == null);
        var wrong = mismatches.Where(m => m.Light != null).ToArray();
        // How far each wrong clock is from a place where the full borders show that clock.
        // Measured once, in parallel: the ring search is the slow part of this test.
        var measured = wrong.AsParallel().Select(m => (Point: m, Km: DistanceToClock(m.Lat, m.Lon, Signature(m.Light!)))).OrderBy(x => x.Km).ToArray();
        var distances = measured.Select(x => x.Km).ToArray();
        var rate = (double)wrong.Length / land;
        output.WriteLine($"{land} places on land or coastal water: {wrong.Length} with another clock ({rate:P4}), " +
                         $"{noAnswer} without an answer ({(double)noAnswer / land:P4})");
        if (distances.Length > 0) {
            output.WriteLine($"distance from the border: median {distances[distances.Length / 2]:F2} km, " +
                             $"99% within {distances[(int)(distances.Length * 0.99)]:F2} km, worst {distances[^1]:F2} km");
        }
        foreach (var (m, km) in measured.Reverse().Take(10)) {
            output.WriteLine($"  {m.Lat:F4},{m.Lon:F4}: {m.Light} instead of {m.Full} ({km:F2} km)");
        }

        // With GPS the phone (physically there, its clock right) decides at borders: how many wrong clocks remain.
        var gpsWrong = wrong.Count(m => CoordinateTimeZone.For(m.Lat, m.Lon, m.Full) is not { } zone || Signature(zone) != Signature(m.Full));
        output.WriteLine($"with GPS and the phone's zone: {gpsWrong} with another clock");

        Assert.Equal(0, gpsWrong);
        Assert.True(land > 250_000, $"only {land} places on land");
        // Measured on 2026-12-05 (edge-sampled map): 0.022% another clock, every one within 0.5 km of the border,
        // no place without an answer. A rebuilt map must not be worse.
        Assert.True(rate < 0.0003, $"{rate:P4} of places get another clock");
        Assert.True((double)noAnswer / land < 0.0001, $"{noAnswer} places without an answer");
        Assert.True(distances.Length == 0 || distances[^1] <= 1.0, $"a wrong clock {distances[^1]:F2} km from the border");
    }

    [Fact]
    public void Known_places_and_the_sea() {
        Assert.Equal("Europe/Amsterdam", TimeZoneMap.Lookup(52.37, 4.90));
        Assert.Equal("America/New_York", TimeZoneMap.Lookup(40.71, -74.01));
        Assert.Equal("Asia/Riyadh", TimeZoneMap.Lookup(21.42, 39.83));
        Assert.Equal("Asia/Tokyo", TimeZoneMap.Lookup(35.68, 139.69));
        Assert.Null(TimeZoneMap.Lookup(0, -140)); // the middle of the Pacific
    }

    private static string? Full(double lat, double lon) {
        var id = TimeZoneLookup.GetTimeZone(lat, lon).Result;
        return id.StartsWith("Etc/", StringComparison.Ordinal) ? null : id;
    }

    /// <summary>Kilometres to the nearest place (searched in 0.25 km rings) where the full borders show this clock.</summary>
    private static double DistanceToClock(double lat, double lon, string signature) {
        for (var km = 0.25; km <= 50; km += 0.25) {
            for (var step = 0; step < 32; step++) {
                var angle = step * Math.PI / 16;
                var pLat = lat + km / 111.32 * Math.Cos(angle);
                var pLon = lon + km / (111.32 * Math.Max(0.01, Math.Cos(lat * Math.PI / 180))) * Math.Sin(angle);
                if (Full(Math.Clamp(pLat, -89.9999, 89.9999), Math.Clamp(pLon, -179.9999, 179.9999)) is { } zone && Signature(zone) == signature) return km;
            }
        }
        return double.PositiveInfinity;
    }

    private static string Signature(string id) => Signatures.GetOrAdd(id, key => {
        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(key);
        if (zone == null) return "?" + key;
        var text = new StringBuilder();
        for (var instant = Instant.FromUtc(2024, 1, 1, 0, 0); instant < Instant.FromUtc(2036, 1, 1, 0, 0); instant += Duration.FromHours(6))
            text.Append(zone.GetUtcOffset(instant).Seconds).Append(',');
        return text.ToString();
    });
}
