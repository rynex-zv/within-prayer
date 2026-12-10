using System.Text.Json;
using System.Text.Json.Nodes;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Settings;

/// <summary>
/// Settings files written by older releases lack fields added later. Source-generated JSON can materialize those
/// init-only properties as null instead of their defaults (found by the Windows end-to-end test: Qibla failed with
/// "Invalid qibla.displayMode: '&lt;missing&gt;'"). Every shared service must work with such files.
/// </summary>
public sealed class LegacySettingsCompatibilityTests {
    private static string LegacyJson(bool explicitNulls) {
        var service = new SettingsService(new InMemorySettingsStore());
        service.Save(new AppSettings {
            Location = new LocationSettings { City = "Amsterdam", Country = "Netherlands", CountryCode = "NL", Latitude = 52.3676, Longitude = 4.9041, TimeZoneId = "Europe/Amsterdam" },
            Tasbih = TasbihDefaults.BuildDefaults()
        });
        var store = new InMemorySettingsStore();
        var json = JsonNode.Parse(new SettingsServiceProbe(service).Json)!.AsObject();
        var qibla = json["Qibla"]!.AsObject();
        foreach (var removed in new[] { "DisplayMode", "VisualFilter" }) {
            qibla.Remove(removed);
            if (explicitNulls) qibla[removed] = null;
        }
        foreach (var preset in json["Tasbih"]!["Presets"]!.AsArray()) preset!.AsObject().Remove("Id");
        json["Tasbih"]!.AsObject().Remove("Count");
        json["Location"]!.AsObject()["Source"] = null;
        return json.ToJsonString();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Old_settings_files_load_with_valid_defaults_and_every_service_works(bool explicitNulls) {
        var store = new InMemorySettingsStore();
        store.Set("app_settings", LegacyJson(explicitNulls));
        var settings = new SettingsService(store);

        var loaded = settings.Load();
        Assert.Equal("compass", loaded.Qibla.DisplayMode);
        Assert.Equal("night", loaded.Qibla.VisualFilter);

        var qibla = QiblaProjection.Build(new QiblaInputs("en", loaded.Location.Latitude, loaded.Location.Longitude,
            loaded.Location.City, loaded.Location.Country, "auto", loaded.Qibla.ManualHeading, loaded.Qibla.DisplayMode,
            loaded.Qibla.VisualFilter, loaded.Qibla.ReadingMode.ToString(), loaded.Qibla.FilterMode.ToString(), DateTime.UtcNow));
        Assert.NotNull(qibla);

        var tasbih = JsonSerializer.SerializeToElement(new TasbihService(settings).Snapshot("en"));
        Assert.Equal("after-prayer", tasbih.GetProperty("selectedPresetId").GetString());

        Assert.NotNull(new LocationService(settings).Snapshot("en"));
        Assert.NotNull(new AppShellService(settings, () => "en").Shell());
        foreach (var section in PrayerAlertSettingsService.Sections) {
            Assert.NotNull(new PrayerAlertSettingsService(settings, PrayerAlertPlatform.Browser).Snapshot(section, "en"));
        }
    }

    /// <summary>Reads the JSON a SettingsService persisted, through its public store contract.</summary>
    private sealed class SettingsServiceProbe {
        public SettingsServiceProbe(SettingsService service) {
            var store = new InMemorySettingsStore();
            new SettingsService(store).Save(service.Load());
            Json = store.Get("app_settings", "");
        }

        public string Json { get; }
    }
}
