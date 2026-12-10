using System.Text.Json;
using System.Text.Json.Nodes;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

/// <summary>Locations settings are one Core domain: same place list, same confirmation rules, same projection.</summary>
public sealed class LocationParityTests {
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static string Canonical(object? value) {
        var node = JsonSerializer.SerializeToNode(value);
        return node?.ToJsonString() ?? "null";
    }

    private static readonly object[] Script = [
        new { },                                                                             // read
        new { useGps = false, country = "SA", countryName = "Saudi Arabia", city = "Makkah" }, // pick a catalog city
        new { useGps = false, latitude = 52.0575, longitude = 4.4931 },                        // move the pin, no name
        new { useGps = false, latitude = 52.0575, longitude = 4.4931, country = "NL", countryName = "Netherlands", city = "Zoetermeer", locationSource = "manual" }, // geocoded name
        new { useGps = false, country = "NL", countryName = "Netherlands", city = "Utrecht", qiblaReadingMode = "Smooth" },
        new { useGps = true, latitude = 51.9244, longitude = 4.4777, timeZoneId = "Europe/Amsterdam" },
    ];

    [Fact]
    public void Browser_and_native_paths_produce_identical_results_for_the_same_script() {
        string? state = null;
        var browser = new List<string>();
        foreach (var step in Script) {
            var isRead = JsonSerializer.SerializeToNode(step)!.AsObject().Count == 0;
            var result = isRead
                ? WebCoreExecutionEngine.Execute(state, "settings.getSnapshot", Json(new { section = "locations" }))
                : WebCoreExecutionEngine.Execute(state, "settings.update", Json(new { section = "locations", field = "value", value = step }));
            state = result.State;
            browser.Add(Canonical(isRead ? result.Data : JsonSerializer.SerializeToNode(result.Data)!["projection"]));
        }

        var service = new LocationService(new SettingsService(new InMemorySettingsStore()));
        var native = new List<string>();
        foreach (var step in Script) {
            var isRead = JsonSerializer.SerializeToNode(step)!.AsObject().Count == 0;
            native.Add(Canonical(isRead
                ? service.Snapshot("en")
                : JsonSerializer.SerializeToNode(service.Update(Json(step), "en"))!["projection"]));
        }

        Assert.Equal(browser, native);
    }

    [Fact]
    public void Picking_a_catalog_city_uses_its_coordinates_and_time_zone() {
        var next = LocationService.Apply(new LocationSettings { Latitude = 52.0575, Longitude = 4.4931, TimeZoneId = "Europe/Amsterdam" },
            Json(new { useGps = false, country = "SA", countryName = "Saudi Arabia", city = "Makkah" }), Now);
        Assert.Equal(21.3891, next.Latitude, 4);
        Assert.Equal(39.8579, next.Longitude, 4);
        Assert.Equal("Asia/Riyadh", next.TimeZoneId);
        Assert.Equal("manual", next.Source);
        Assert.Equal(LocationMode.Manual, next.Mode);
    }

    [Fact]
    public void A_city_picked_in_the_ui_becomes_manual_with_the_city_time_zone() {
        // Exactly what settings.locations / onboarding send: the whole current section (IP-resolved here)
        // plus MANUAL_LOCATION_EDIT (useGps false, locationSource manual, no timeZoneId).
        var current = new LocationSettings { Mode = LocationMode.Manual, City = "Zoetermeer", Country = "The Netherlands", CountryCode = "NL", Latitude = 52.057486, Longitude = 4.493052, TimeZoneId = "Europe/Amsterdam", Source = "ip" };
        var next = LocationService.Apply(current, Json(new {
            useGps = false, locationSource = "manual", latitude = 21.3891, longitude = 39.8579,
            country = "SA", countryName = "Saudi Arabia", city = "Makkah", qiblaReadingMode = "Balanced"
        }), Now);
        Assert.Equal("manual", next.Source);
        Assert.Equal("Asia/Riyadh", next.TimeZoneId);
        Assert.Equal("Makkah", next.City);
    }

    [Fact]
    public void New_coordinates_without_a_name_never_keep_the_old_city_label() {
        var next = LocationService.Apply(new LocationSettings { City = "Amsterdam", Country = "Netherlands", CountryCode = "NL", Latitude = 52.3676, Longitude = 4.9041 },
            Json(new { useGps = false, latitude = 40.7128, longitude = -74.0060 }), Now);
        Assert.Equal("", next.City);
        Assert.Equal("", next.CountryCode);
    }

    [Fact]
    public void A_catalog_name_that_does_not_match_the_coordinates_is_dropped() {
        var next = LocationService.Apply(new LocationSettings(),
            Json(new { useGps = false, latitude = 40.7128, longitude = -74.0060, country = "NL", countryName = "Netherlands", city = "Amsterdam" }), Now);
        Assert.Equal("", next.City);
    }

    [Fact]
    public void The_current_place_is_offered_in_the_picker_even_if_it_is_not_in_the_catalog() {
        var settings = new SettingsService(new InMemorySettingsStore());
        settings.Save(new AppSettings { Location = new LocationSettings { City = "Zoetermeer", Country = "Netherlands", CountryCode = "NL", Latitude = 52.0575, Longitude = 4.4931 } });
        var snapshot = JsonSerializer.SerializeToElement(new LocationService(settings).Snapshot("en"));
        var netherlands = snapshot.GetProperty("countries").EnumerateArray().First(item => item.GetProperty("code").GetString() == "NL");
        Assert.Contains("Zoetermeer", netherlands.GetProperty("cities").EnumerateArray().Select(item => item.GetString()));
    }

    [Theory]
    [InlineData("manual", 21.3891, 39.8579, false)]
    [InlineData("ip", 52.05, 4.49, true)]
    [InlineData("gps", 52.05, 4.49, true)]
    [InlineData("manual", 0, 0, true)]
    public void Background_refresh_never_replaces_a_manual_choice(string source, double latitude, double longitude, bool allowed) {
        Assert.Equal(allowed, LocationService.AllowsAutomaticRefresh(new LocationSettings { Mode = LocationMode.Manual, Source = source, Latitude = latitude, Longitude = longitude }));
    }

    [Fact]
    public void Background_refresh_guard_is_applied_by_the_shared_ui_and_the_native_host() {
        var root = FindRepoRoot();
        var store = File.ReadAllText(Path.Combine(root, "Pray.web", "src", "state", "appStore.ts"));
        var native = File.ReadAllText(Path.Combine(root, "WithinPrayer", "Services", "WebAppRpcHandler.cs"));
        Assert.Contains("current.data?.locationSource === \"manual\"", store, StringComparison.Ordinal);
        Assert.Contains("LocationService.AllowsAutomaticRefresh(settings.Location)", native, StringComparison.Ordinal);
    }

    [Fact]
    public void Out_of_range_coordinates_are_rejected() {
        Assert.Throws<ArgumentException>(() => LocationService.Apply(new LocationSettings(), Json(new { latitude = 123.0, longitude = 4.0 }), Now));
    }

    [Fact]
    public void A_manual_city_is_calculated_in_its_own_time_zone_in_the_browser() {
        var picked = WebCoreExecutionEngine.Execute(null, "settings.update", Json(new {
            section = "locations", field = "value",
            value = new { useGps = false, country = "SA", countryName = "Saudi Arabia", city = "Makkah" },
            _platform = new { timeZoneId = "Europe/Amsterdam" }
        }));
        var after = WebCoreExecutionEngine.Execute(picked.State, "today.getSnapshot", Json(new { _platform = new { timeZoneId = "Europe/Amsterdam" } }));
        Assert.Equal("Asia/Riyadh", SettingsOf(after.State).Location.TimeZoneId);
    }

    [Fact]
    public void Legacy_browser_location_and_qibla_preferences_are_migrated() {
        var legacy = WebState.Default();
        legacy.City = "Utrecht"; legacy.Country = "Netherlands"; legacy.CountryCode = "NL";
        legacy.Latitude = 52.0907; legacy.Longitude = 5.1214; legacy.TimeZoneId = "Europe/Amsterdam"; legacy.LocationSource = "manual";
        legacy.HeadingMode = "manual"; legacy.ManualHeading = 42; legacy.ReadingMode = "map"; legacy.FilterMode = "night";
        legacy.QiblaReadingMode = "Fast"; legacy.QiblaFilterMode = "Strict";
        var settings = WebStateMigration.ToAppSettings(legacy);
        Assert.Equal("Utrecht", settings.Location.City);
        Assert.Equal(LocationMode.Manual, settings.Location.Mode);
        Assert.Equal("manual", settings.Location.Source);
        Assert.Equal(QiblaHeadingMode.Manual, settings.Qibla.HeadingMode);
        Assert.Equal(42, settings.Qibla.ManualHeading);
        Assert.Equal("map", settings.Qibla.DisplayMode);
        Assert.Equal("night", settings.Qibla.VisualFilter);
        Assert.Equal(QiblaReadingMode.Fast, settings.Qibla.ReadingMode);
        Assert.Equal(QiblaFilterMode.Strict, settings.Qibla.FilterMode);
    }

    [Fact]
    public void Both_backends_route_locations_to_the_core_service() {
        var root = FindRepoRoot();
        var web = File.ReadAllText(Path.Combine(root, "WithinPrayer.Core", "Services", "WebCoreRpcDispatcher.cs"));
        var native = File.ReadAllText(Path.Combine(root, "WithinPrayer", "Services", "WebAppRpcHandler.cs"));
        foreach (var source in new[] { web, native }) {
            Assert.Contains("_location.Update(", source, StringComparison.Ordinal);
            Assert.Contains("_location.Snapshot(", source, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("_state.Latitude", web, StringComparison.Ordinal);
        Assert.DoesNotContain("PatchLocationConfirmed", native, StringComparison.Ordinal);
        Assert.DoesNotContain("DefaultPlaces", File.ReadAllText(Path.Combine(root, "WithinPrayer", "Services", "GeoService.cs")), StringComparison.Ordinal);
    }

    internal static AppSettings SettingsOf(string stateJson) {
        using var document = JsonDocument.Parse(stateJson);
        foreach (var property in document.RootElement.EnumerateObject()) {
            if (string.Equals(property.Name, "settings", StringComparison.OrdinalIgnoreCase)) {
                return JsonSerializer.Deserialize<AppSettings>(property.Value.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            }
        }
        throw new KeyNotFoundException("settings");
    }

    private static string FindRepoRoot() {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "WithinPrayer.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
