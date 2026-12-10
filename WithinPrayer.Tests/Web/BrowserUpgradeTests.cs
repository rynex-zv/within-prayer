using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

/// <summary>Upgrading the browser app must keep the user's shared settings across every migration level.</summary>
public sealed class BrowserUpgradeTests {
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Settings_written_by_an_earlier_release_survive_the_upgrade(int writtenAtLevel) {
        var settings = new AppSettings {
            OnboardingCompleted = true,
            Language = "en",
            Location = new LocationSettings { Mode = LocationMode.Manual, City = "Makkah", Country = "Saudi Arabia", CountryCode = "SA", Latitude = 21.3891, Longitude = 39.8579, TimeZoneId = "Asia/Riyadh", Source = "manual" },
            Tasbih = TasbihDefaults.BuildDefaults() with { Count = 4 }
        };
        // Domains below the written level already live in Settings; the others still live in the legacy state.
        var state = WebState.Default();
        if (writtenAtLevel < 2) state.OnboardingCompleted = true; else state.OnboardingCompleted = false;
        if (writtenAtLevel < 3) {
            state.City = "Makkah"; state.Country = "Saudi Arabia"; state.CountryCode = "SA";
            state.Latitude = 21.3891; state.Longitude = 39.8579; state.TimeZoneId = "Asia/Riyadh"; state.LocationSource = "manual";
        }
        if (writtenAtLevel < 1) state.TasbihCount = 4;
        var envelope = JsonSerializer.Serialize(new WebExecutionState(state, new AppRevision(3, new Dictionary<string, long>(), 3), settings, writtenAtLevel));

        var result = WebCoreExecutionEngine.Execute(envelope, "app.bootstrap", Json(new { }));
        var restored = LocationParityTests.SettingsOf(result.State);

        Assert.True(restored.OnboardingCompleted);
        Assert.Equal("Makkah", restored.Location.City);
        Assert.Equal(4, restored.Tasbih.Count);
    }
}
