using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

public sealed class GeoCatalogueTests {
    [Fact]
    public async Task Native_archive_path_verifies_compressed_hash_and_decodes_exactly_once() {
        var json = System.Text.Encoding.UTF8.GetBytes("{\"name\":\"المدينة\"}");
        using var output = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(output, System.IO.Compression.CompressionLevel.SmallestSize, leaveOpen: true)) gzip.Write(json);
        var bytes = output.ToArray();
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        Assert.Equal(System.Text.Encoding.UTF8.GetString(json), await GeoArchive.DecodeAsync(bytes, hash, bytes.Length, json.Length));
        await Assert.ThrowsAsync<InvalidDataException>(() => GeoArchive.DecodeAsync(bytes, new string('0', 64), bytes.Length, json.Length));
        await Assert.ThrowsAsync<InvalidDataException>(() => GeoArchive.DecodeAsync(bytes, hash, bytes.Length, json.Length - 1));
        await Assert.ThrowsAsync<InvalidDataException>(() => GeoArchive.DecodeAsync(bytes, hash, bytes.Length + 1, json.Length));
    }

    [Fact]
    public void Bundled_starter_is_small_and_preserves_original_coordinates() {
        using var stream = typeof(GeoStarter).Assembly.GetManifestResourceStream("WithinPrayer.Core.Resources.Geo.starter.json")!;
        Assert.True(stream.Length < 300_000);
        Assert.True(GeoStarter.Countries.Count > 200);
        Assert.True(GeoStarter.Places.Count > 500);
        var amsterdam = WebCatalog.Places.Single(p => p.Id == 2759794);
        Assert.Equal(52.3676, amsterdam.Latitude);
        Assert.Equal(4.9041, amsterdam.Longitude);
        Assert.All(GeoStarter.Places, p => Assert.True(LocationClock.IsKnown(p.TimeZoneId), p.TimeZoneId));
    }

    [Fact]
    public void Selecting_external_place_persists_identity_and_zone_through_browser_reload() {
        var payload = JsonSerializer.SerializeToElement(new { section = "locations", field = "value", value = new {
            useGps = false, locationSource = "manual", country = "AQ", countryName = "Antarctica", city = "Troll",
            placeId = 9990001L, region = "Research station", latitude = -72.0117, longitude = 2.535,
            timeZoneId = "Antarctica/Troll"
        }});
        var saved = WebCoreExecutionEngine.Execute(null, "settings.update", payload);
        var reloaded = WebCoreExecutionEngine.Execute(saved.State, "settings.getSnapshot", JsonSerializer.SerializeToElement(new { section = "locations" }));
        var snapshot = JsonSerializer.SerializeToElement(reloaded.Data);
        Assert.Equal(9990001L, snapshot.GetProperty("placeId").GetInt64());
        Assert.Equal("Antarctica/Troll", snapshot.GetProperty("timeZoneId").GetString());
        Assert.Equal(-72.0117, snapshot.GetProperty("latitude").GetDouble());
        Assert.Contains(snapshot.GetProperty("places").EnumerateArray(), p => p.GetProperty("id").ValueKind == JsonValueKind.Number && p.GetProperty("id").GetInt64() == 9990001L);
    }

    [Fact]
    public void Same_name_towns_with_different_ids_remain_distinct() {
        var settings = new InMemorySettingsRepository(new AppSettings());
        var service = new LocationService(settings, () => [
            new("France", "FR", "Saint-Martin", 46, 1, "Europe/Paris", 9000001, "Region A"),
            new("France", "FR", "Saint-Martin", 47, 2, "Europe/Paris", 9000002, "Region B")
        ]);
        var snapshot = JsonSerializer.SerializeToElement(service.Snapshot("en"));
        Assert.Equal(2, snapshot.GetProperty("places").EnumerateArray().Count(p => p.GetProperty("city").GetString() == "Saint-Martin"));
    }

    [Fact]
    public void Manual_coordinate_edit_clears_catalogue_identity() {
        var before = new LocationSettings { Mode = LocationMode.Manual, Source = "manual", PlaceId = 2745912,
            City = "Utrecht", Country = "Netherlands", CountryCode = "NL", Latitude = 52.09, Longitude = 5.12, TimeZoneId = "Europe/Amsterdam" };
        var after = LocationService.Apply(before, JsonSerializer.SerializeToElement(new { latitude = 40.7, longitude = -74.0, placeId = (long?)null }), DateTime.UtcNow);
        Assert.Null(after.PlaceId);
        Assert.Empty(after.City);
    }

    [Fact]
    public void Tzdb_only_zone_obeys_summer_and_winter_rules_without_a_Windows_mapping() {
        Assert.True(LocationClock.IsKnown("Antarctica/Troll"));
        Assert.Equal(14, LocationClock.FromUtc(new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), "Antarctica/Troll").Hour);
        Assert.Equal(12, LocationClock.FromUtc(new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc), "Antarctica/Troll").Hour);
        Assert.Equal(10, LocationClock.ToUtc(new DateTime(2026, 6, 1, 12, 0, 0), "Antarctica/Troll").Hour);
    }
}
