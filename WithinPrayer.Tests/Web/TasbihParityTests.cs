using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

/// <summary>Tasbih is one Core domain: the browser (WASM engine) and native paths must produce identical results.</summary>
public sealed class TasbihParityTests {
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
    private static string Canonical(object? value) => JsonSerializer.Serialize(value);

    private static readonly (string Method, object Payload)[] Script = [
        ("tasbih.getSnapshot", new { }),
        ("tasbih.increment", new { }),
        ("tasbih.increment", new { }),
        ("tasbih.reset", new { }),
        ("tasbih.selectPreset", new { id = "hundred" }),
        ("tasbih.addPreset", new { name = "Morning Adhkar" }),
        ("tasbih.addItem", new { presetId = "morning-adhkar", text = "Astaghfirullah", targetCount = 10 }),
        ("tasbih.updateItem", new { presetId = "morning-adhkar", index = 0, text = "Tasbih_SubhanAllah", targetCount = 3 }),
        ("tasbih.moveItem", new { presetId = "morning-adhkar", index = 0, direction = "down" }),
        ("tasbih.updatePreset", new { id = "morning-adhkar", name = "Morning", repeatMode = "Continue" }),
        ("tasbih.increment", new { }),
        ("tasbih.removeItem", new { presetId = "morning-adhkar", index = 1 }),
        ("tasbih.removePreset", new { id = "salawat" }),
        ("tasbih.getSnapshot", new { }),
    ];

    [Fact]
    public void Browser_and_native_paths_produce_identical_snapshots_for_the_same_script() {
        // Browser: WASM execution engine (persisted envelope between calls).
        string? state = null;
        var browser = new List<string>();
        foreach (var (method, payload) in Script) {
            var result = WebCoreExecutionEngine.Execute(state, method, Json(payload));
            state = result.State;
            browser.Add(Canonical(result.Data));
        }

        // Native: the same Core service over a settings repository (NativeAppBackend uses FileSettingsStore).
        var repository = new SettingsService(new InMemorySettingsStore());
        var native = new List<string>();
        foreach (var (method, payload) in Script) {
            native.Add(Canonical(new TasbihService(repository).Execute(method, Json(payload), "en")));
        }

        Assert.Equal(browser, native);
    }

    [Fact]
    public void Multi_phrase_presets_advance_through_the_sequence() {
        var service = new TasbihService(new SettingsService(new InMemorySettingsStore()));
        JsonElement snapshot = default;
        for (var i = 0; i < 34; i++) snapshot = JsonSerializer.SerializeToElement(service.Execute("tasbih.increment", Json(new { }), "en"));
        // After Prayer = SubhanAllah ×33, Alhamdulillah ×33, AllahuAkbar ×34: tap 34 is the first Alhamdulillah.
        Assert.Equal(WebCatalog.Translate("en", "Tasbih_Alhamdulillah"), snapshot.GetProperty("currentPhrase").GetString());
        Assert.Equal("34 / 100", snapshot.GetProperty("progressText").GetString());
    }

    [Fact]
    public void Count_survives_a_restart() {
        var store = new InMemorySettingsStore();
        new TasbihService(new SettingsService(store)).Execute("tasbih.increment", Json(new { }), "en");
        var afterRestart = JsonSerializer.SerializeToElement(new TasbihService(new SettingsService(store)).Snapshot("en"));
        Assert.Equal(1, afterRestart.GetProperty("count").GetInt32());
    }

    [Fact]
    public void Switching_presets_requires_a_reset() {
        var service = new TasbihService(new SettingsService(new InMemorySettingsStore()));
        service.Execute("tasbih.increment", Json(new { }), "en");
        Assert.Throws<InvalidOperationException>(() => service.Execute("tasbih.selectPreset", Json(new { id = "hundred" }), "en"));
    }

    [Fact]
    public void Removing_a_preset_before_the_selected_one_keeps_the_selection() {
        var service = new TasbihService(new SettingsService(new InMemorySettingsStore()));
        service.Execute("tasbih.selectPreset", Json(new { id = "salawat" }), "en");
        var snapshot = JsonSerializer.SerializeToElement(service.Execute("tasbih.removePreset", Json(new { id = "after-prayer" }), "en"));
        Assert.Equal("salawat", snapshot.GetProperty("selectedPresetId").GetString());
    }

    [Fact]
    public void Native_settings_without_preset_ids_get_stable_ids() {
        var settings = new SettingsService(new InMemorySettingsStore());
        settings.Save(new AppSettings { Tasbih = TasbihDefaults.BuildDefaults() with { SelectedPresetIndex = 1 } });
        var snapshot = JsonSerializer.SerializeToElement(new TasbihService(settings).Snapshot("en"));
        Assert.Equal("hundred", snapshot.GetProperty("selectedPresetId").GetString());
        Assert.Equal(new[] { "after-prayer", "hundred", "salawat" },
            snapshot.GetProperty("presets").EnumerateArray().Select(item => item.GetProperty("id").GetString()).ToArray());
    }

    [Fact]
    public void Legacy_browser_tasbih_state_is_migrated_once() {
        var legacy = WebState.Default();
        legacy.TasbihPresets = [
            new WebTasbihPreset("after-prayer", "TasbihPreset_AfterPrayer", "Sequence", [new WebTasbihItem("Tasbih_SubhanAllah", 33)]),
            new WebTasbihPreset("custom", "Custom", "Loop", [new WebTasbihItem("Dhikr", 7)]),
        ];
        legacy.SelectedTasbihPresetId = "custom";
        legacy.TasbihCount = 5;
        var migrated = WebStateMigration.ToAppSettings(legacy).Tasbih;
        Assert.Equal(1, migrated.SelectedPresetIndex);
        Assert.Equal(5, migrated.Count);
        Assert.Equal(TasbihRepeatMode.RepeatReset, migrated.Presets[0].RepeatMode);
        Assert.Equal(TasbihRepeatMode.RepeatContinue, migrated.Presets[1].RepeatMode);
        Assert.Equal("custom", migrated.Presets[1].Id);
    }

    [Fact]
    public void Tasbih_and_display_changes_do_not_trigger_a_prayer_reschedule() {
        var baseline = new AppSettings();
        var fingerprint = AppSettingsFingerprint.PrayerSchedule(baseline);
        Assert.Equal(fingerprint, AppSettingsFingerprint.PrayerSchedule(baseline with { Tasbih = baseline.Tasbih with { Count = 99 } }));
        Assert.Equal(fingerprint, AppSettingsFingerprint.PrayerSchedule(baseline with { Qibla = baseline.Qibla.With(displayMode: "map") }));
        Assert.Equal(fingerprint, AppSettingsFingerprint.PrayerSchedule(baseline with { ThemeMode = ThemeMode.Dark }));
        Assert.NotEqual(fingerprint, AppSettingsFingerprint.PrayerSchedule(baseline with { Method = CalculationMethod.MuslimWorldLeague }));
        Assert.NotEqual(fingerprint, AppSettingsFingerprint.PrayerSchedule(baseline with { Location = new LocationSettings { Latitude = 52.1, Longitude = 4.3 } }));
    }

    [Fact]
    public void Both_backends_route_tasbih_to_the_core_service() {
        var root = FindRepoRoot();
        var web = File.ReadAllText(Path.Combine(root, "WithinPrayer.Core", "Services", "WebCoreRpcDispatcher.cs"));
        var native = File.ReadAllText(Path.Combine(root, "WithinPrayer", "Services", "WebAppRpcHandler.cs"));
        Assert.Contains("_tasbih.Execute(method, payload", web, StringComparison.Ordinal);
        Assert.Contains("_tasbihService.Execute(method, payload", native, StringComparison.Ordinal);
        Assert.DoesNotContain("PatchTasbih", native, StringComparison.Ordinal);
        Assert.DoesNotContain("_state.TasbihCount", web, StringComparison.Ordinal);
    }

    private static string FindRepoRoot() {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "WithinPrayer.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    [Fact]
    public void Precomputed_next_view_matches_the_actual_increment_through_targets_and_wraps() {
        var service = new TasbihService(new SettingsService(new InMemorySettingsStore()));
        var empty = System.Text.Json.JsonSerializer.SerializeToElement(new { });
        var snapshot = System.Text.Json.JsonSerializer.SerializeToElement(service.Execute("tasbih.getSnapshot", empty, "en"));
        for (var tap = 0; tap < 120; tap++) {
            var predicted = snapshot.GetProperty("next");
            snapshot = System.Text.Json.JsonSerializer.SerializeToElement(service.Execute("tasbih.increment", empty, "en"));
            foreach (var field in new[] { "count", "currentPhrase", "progressText", "isPresetSelectionEnabled" }) {
                Assert.Equal(predicted.GetProperty(field).ToString(), snapshot.GetProperty(field).ToString());
            }
        }
    }
}
