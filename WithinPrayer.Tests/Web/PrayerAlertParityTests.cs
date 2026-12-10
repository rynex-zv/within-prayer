using System.Text.Json;
using System.Text.Json.Nodes;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

/// <summary>Adhan, notification and alarm-reminder settings are one typed Core domain on every platform.</summary>
public sealed class PrayerAlertParityTests {
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
    private static string Canonical(object? value) => JsonSerializer.SerializeToNode(value)?.ToJsonString() ?? "null";

    private static readonly (string Section, string Field, object? Value)[] Script = [
        ("adhan", "", null),
        ("adhan", "value", new {
            calculationMethod = "MuslimWorldLeague", madhhab = "Hanafi", highLatitudeRule = "SeventhOfTheNight",
            fajrAngle = 18.0, ishaAngle = 17.0, volume = 65, clockFormat = "24h",
            offsets = new { fajr = 2, sunrise = 0, dhuhr = 1, asr = 0, maghrib = 3, isha = 0, imsak = 0 },
            fasting = new { iftarDelay = 2, imsakAdvance = 12 },
            imsakReminders = new[] { new { value = 1, unit = "hour", direction = "before" } },
            perPrayerOverrides = new[] { new { prayer = "Fajr", soundId = "adhan_silent", vibration = "none" } },
            sounds = new object[] {
                new { id = "adhan_default", label = "Default", selected = false, isCustom = false },
                new { id = "custom-1", label = "My adhan", selected = true, isCustom = true }
            }
        }),
        ("notifications", "", null),
        ("notifications", "value", new {
            enableAdhan = true, mobilePrimaryAdhanType = "AdhanNotification", vibration = false,
            vibrationStrength = "Strong", vibrationPattern = "Heartbeat", minutesBefore = 5,
            reminderScope = "SpecificPrayer", reminderPrayer = "Isha",
            reminders = new[] { new { value = 10, unit = "minute", direction = "before", alertType = "Notification" } }
        }),
        ("notifications", "enableAdhan", false),
        ("alarmReminders", "", null),
        ("alarmReminders", "value", new {
            builtIn = new[] { new { id = "wudu", enabled = false }, new { id = "qibla", enabled = true } },
            userReminders = new[] { new { id = "r1", text = "Charge phone", enabled = true } }
        }),
        ("adhan", "", null),
    ];

    [Fact]
    public void Browser_and_native_paths_produce_identical_results_for_the_same_script() {
        string? state = null;
        var browser = new List<string>();
        foreach (var (section, field, value) in Script) {
            var result = value is null
                ? WebCoreExecutionEngine.Execute(state, "settings.getSnapshot", Json(new { section }))
                : WebCoreExecutionEngine.Execute(state, "settings.update", Json(new { section, field, value }));
            state = result.State;
            browser.Add(Canonical(result.Data));
        }

        // Native routing with the browser's capabilities (the bundled-sound list is the only intended difference).
        var service = new PrayerAlertSettingsService(new SettingsService(new InMemorySettingsStore()), PrayerAlertPlatform.Browser);
        var native = Script.Select(step => Canonical(step.Value is null
            ? service.Snapshot(step.Section, "en")
            : service.Update(step.Section, step.Field, Json(step.Value), "en"))).ToList();

        Assert.Equal(browser, native);
    }

    [Fact]
    public void Browser_settings_are_typed_and_drive_prayer_calculation() {
        var updated = WebCoreExecutionEngine.Execute(null, "settings.update", Json(new {
            section = "adhan", field = "value",
            value = new { calculationMethod = "MuslimWorldLeague", madhhab = "Hanafi", clockFormat = "12h", offsets = new { fajr = 4 } }
        }));
        var settings = LocationParityTests.SettingsOf(updated.State);
        Assert.Equal(CalculationMethod.MuslimWorldLeague, settings.Method);
        Assert.Equal(Madhhab.Hanafi, settings.Madhhab);
        Assert.Equal(ClockFormat.TwelveHour, settings.ClockFormat);
        Assert.Equal(4, settings.Offsets.Fajr);
    }

    [Fact]
    public void Invalid_values_are_rejected_on_every_platform() {
        var service = new PrayerAlertSettingsService(new SettingsService(new InMemorySettingsStore()), PrayerAlertPlatform.Browser);
        Assert.Throws<ArgumentException>(() => service.Update("adhan", "value", Json(new { madhhab = "Unknown" }), "en"));
        Assert.Throws<ArgumentException>(() => service.Update("notifications", "value", Json(new { reminders = new[] { new { value = 5, unit = "week" } } }), "en"));
        Assert.Throws<ArgumentException>(() => WebCoreExecutionEngine.Execute(null, "settings.update", Json(new { section = "adhan", field = "value", value = new { clockFormat = "36h" } })));
    }

    [Fact]
    public void Imported_sounds_are_registered_and_removed_through_the_sound_list() {
        var repository = new SettingsService(new InMemorySettingsStore());
        var service = new PrayerAlertSettingsService(repository, PrayerAlertPlatform.Browser);
        service.Update("adhan", "value", Json(new { sounds = new object[] { new { id = "c1", label = "Mine", selected = true, isCustom = true } } }), "en");
        Assert.Equal("c1", repository.Load().Notifications.SoundKey);
        Assert.Single(repository.Load().Notifications.CustomSounds);
        service.Update("adhan", "value", Json(new { sounds = new object[] { new { id = "adhan_default", label = "Default", selected = true, isCustom = false } } }), "en");
        Assert.Empty(repository.Load().Notifications.CustomSounds);
        Assert.Equal("adhan_default", repository.Load().Notifications.SoundKey);
    }

    [Fact]
    public void Native_bundled_sounds_are_a_platform_capability() {
        var native = new PrayerAlertPlatform("android", [new BuiltinAdhanSound("adhan_builtin_01", "Sound_Builtin_1", "adhan_builtin_01.m4a", 1)], _ => true);
        var snapshot = JsonSerializer.SerializeToElement(new PrayerAlertSettingsService(new SettingsService(new InMemorySettingsStore()), native).Snapshot("adhan", "en"));
        var ids = snapshot.GetProperty("sounds").EnumerateArray().Select(item => item.GetProperty("id").GetString()).ToArray();
        Assert.Equal(new[] { "adhan_default", "adhan_silent", "adhan_builtin_01" }, ids);
        var windows = new PrayerAlertPlatform("windows", [], _ => true);
        var notifications = JsonSerializer.SerializeToElement(new PrayerAlertSettingsService(new SettingsService(new InMemorySettingsStore()), windows).Snapshot("notifications", "en"));
        Assert.True(notifications.GetProperty("showWindowsControls").GetBoolean());
    }

    [Fact]
    public void Legacy_browser_json_sections_are_migrated_through_the_validated_patch() {
        var legacy = WebState.Default();
        legacy.AdhanSettingsJson = JsonSerializer.Serialize(new { calculationMethod = "Egypt", madhhab = "Hanafi", offsets = new { isha = 2 } });
        legacy.NotificationSettingsJson = JsonSerializer.Serialize(new { enableAdhan = false, minutesBefore = 7 });
        legacy.AlarmRemindersSettingsJson = "{ not json";
        legacy.ClockFormat = "24h";
        var settings = WebStateMigration.ToAppSettings(legacy);
        Assert.Equal(CalculationMethod.Egypt, settings.Method);
        Assert.Equal(Madhhab.Hanafi, settings.Madhhab);
        Assert.Equal(2, settings.Offsets.Isha);
        Assert.False(settings.Notifications.EnableAdhan);
        Assert.Equal(7, settings.Notifications.MinutesBefore);
        Assert.Equal(ClockFormat.TwentyFourHour, settings.ClockFormat);
        Assert.Empty(settings.AlarmReminders.DisabledBuiltInIds); // corrupt section keeps defaults instead of failing
    }

    [Fact]
    public void Both_backends_route_alert_settings_to_the_core_service() {
        var root = FindRepoRoot();
        var web = File.ReadAllText(Path.Combine(root, "WithinPrayer.Core", "Services", "WebCoreRpcDispatcher.cs"));
        var native = File.ReadAllText(Path.Combine(root, "WithinPrayer", "Services", "WebAppRpcHandler.cs"));
        foreach (var source in new[] { web, native }) {
            Assert.Contains("_alerts.Update(", source, StringComparison.Ordinal);
            Assert.Contains("_alerts.Snapshot(", source, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("AdhanSettingsJson", web, StringComparison.Ordinal);
        Assert.DoesNotContain("PatchAdhan", native, StringComparison.Ordinal);
    }

    private static string FindRepoRoot() {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "WithinPrayer.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
