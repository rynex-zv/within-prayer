using System.Text.Json;
using System.Text.Json.Nodes;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

/// <summary>Today and Calendar are one Core domain, computed in the location's time zone on every platform.</summary>
public sealed class ScheduleParityTests {
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static AppSettings Makkah() => new() {
        Language = "en",
        Location = new LocationSettings {
            Mode = LocationMode.Manual, City = "Makkah", Country = "Saudi Arabia", CountryCode = "SA",
            Latitude = 21.3891, Longitude = 39.8579, TimeZoneId = "Asia/Riyadh", Source = "manual"
        }
    };

    private static PrayerScheduleService Service(AppSettings settings, DateTime utcNow, string language = "en") {
        var repository = new SettingsService(new InMemorySettingsStore());
        repository.Save(settings);
        DateTime? month = null;
        return new PrayerScheduleService(repository, () => language, () => utcNow, () => month, value => month = value);
    }

    [Fact]
    public void Next_prayer_is_decided_in_the_location_time_zone_not_the_device_zone() {
        // 10:00 UTC = 13:00 in Makkah: Dhuhr (~12:00 local) has passed, so Asr is next, whatever the device zone is.
        var today = JsonSerializer.SerializeToElement(Service(Makkah(), new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc)).Today());
        Assert.Equal("Asr", today.GetProperty("nextPrayerId").GetString());
        Assert.StartsWith("13:00", today.GetProperty("currentTime").GetString());
        var nextAt = DateTimeOffset.FromUnixTimeMilliseconds(today.GetProperty("nextPrayerAt").GetInt64());
        Assert.True(nextAt > new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Arabic_dates_are_localized_and_stay_gregorian() {
        var today = JsonSerializer.SerializeToElement(Service(Makkah(), new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc), "ar").Today());
        var gregorian = today.GetProperty("gregorianDate").GetString()!;
        Assert.Contains("2026", gregorian);                       // not the Um al-Qura year 1448
        Assert.Contains(WebCatalog.Translate("ar", "hijriMonth_6"), today.GetProperty("hijriDate").GetString()); // Jumada al-thani in Arabic
        Assert.DoesNotContain("Jumada", today.GetProperty("hijriDate").GetString());
    }

    [Fact]
    public void The_browser_engine_ships_culture_data_for_every_app_language() {
        // The WASM runtime otherwise loads only the ICU slice for the *browser* locale (EFIGS for English), so an
        // Arabic app on an English browser printed English dates while native printed Arabic.
        var project = File.ReadAllText(Path.Combine(FindRepoRoot(), "WithinPrayer.WebBridge", "WithinPrayer.WebBridge.csproj"));
        Assert.Contains("<BlazorIcuDataFileName>icudt_no_CJK.dat</BlazorIcuDataFileName>", project, StringComparison.Ordinal);
        // icudt_no_CJK covers every non-CJK language; adding a CJK UI language needs the full ICU file instead.
        Assert.All(WebCatalog.Languages, language => Assert.DoesNotContain(language.Code, new[] { "zh", "ja", "ko" }));
        var arabic = PrayerScheduleService.GregorianDate(new DateTime(2026, 11, 30), "ar");
        Assert.Contains("نوفمبر", arabic);
        Assert.Contains("الاثنين", arabic);
    }

    [Fact]
    public void Calendar_navigation_is_session_state_and_marks_today_in_the_location_zone() {
        var service = Service(Makkah(), new DateTime(2026, 11, 30, 22, 30, 0, DateTimeKind.Utc)); // 01:30 Dec 1 in Makkah
        var current = JsonSerializer.SerializeToElement(service.Execute("calendar.getSnapshot"));
        Assert.Equal("2026-12", current.GetProperty("selectedMonthValue").GetString());
        Assert.Equal("2026-12-01", current.GetProperty("days").EnumerateArray().First(day => day.GetProperty("isToday").GetBoolean()).GetProperty("sourceDate").GetString());
        var next = JsonSerializer.SerializeToElement(service.Execute("calendar.nextMonth"));
        Assert.Equal("2027-01", next.GetProperty("selectedMonthValue").GetString());
        Assert.Throws<ArgumentException>(() => service.Execute("calendar.setMonth", "2026-13"));
    }

    [Fact]
    public void Browser_and_native_paths_produce_identical_today_and_calendar() {
        var location = new { useGps = false, country = "SA", countryName = "Saudi Arabia", city = "Makkah", locationSource = "manual" };
        var state = WebCoreExecutionEngine.Execute(null, "settings.update", Json(new { section = "locations", field = "value", value = location })).State;
        var steps = new[] { "today.getSnapshot", "calendar.getSnapshot", "calendar.nextMonth", "calendar.previousMonth", "today.refresh" };
        var browser = new List<string>();
        foreach (var method in steps) {
            var result = WebCoreExecutionEngine.Execute(state, method, Json(new { }));
            state = result.State;
            browser.Add(Stable(result.Data));
        }

        var repository = new SettingsService(new InMemorySettingsStore());
        new LocationService(repository).Update(Json(location), "en");
        DateTime? month = null;
        var native = new PrayerScheduleService(repository, () => "en", () => DateTime.UtcNow, () => month, value => month = value);
        var nativeResults = steps.Select(method => Stable(native.Execute(method))).ToList();

        Assert.Equal(browser, nativeResults);
    }

    [Fact]
    public void Both_backends_route_today_and_calendar_to_the_core_service() {
        var root = FindRepoRoot();
        var web = File.ReadAllText(Path.Combine(root, "WithinPrayer.Core", "Services", "WebCoreRpcDispatcher.cs"));
        var native = File.ReadAllText(Path.Combine(root, "WithinPrayer", "Services", "WebAppRpcHandler.cs"));
        foreach (var source in new[] { web, native }) {
            Assert.Contains("_schedule.Today()", source, StringComparison.Ordinal);
            Assert.Contains("_schedule.Execute(method", source, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("BuildCalendarSnapshot", native, StringComparison.Ordinal);
        Assert.DoesNotContain("DateTime.Now", web, StringComparison.Ordinal);
    }

    // The ticking clock fields differ by milliseconds between the two runs, not by platform.
    private static string Stable(object? value) {
        var node = JsonSerializer.SerializeToNode(value)!;
        if (node is JsonObject obj) {
            foreach (var field in new[] { "currentTime", "countdown", "nextFastingCountdown" }) obj.Remove(field);
        }
        return node.ToJsonString();
    }

    private static string FindRepoRoot() {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "WithinPrayer.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
