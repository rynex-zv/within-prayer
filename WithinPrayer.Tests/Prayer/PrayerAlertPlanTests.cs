using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Prayer;

/// <summary>Browser prayer alerts (notification + adhan) come from Core, with the native scheduling rules.</summary>
public sealed class PrayerAlertPlanTests {
    private static AppSettings Makkah(NotificationSettings? notifications = null) => new() {
        Language = "en",
        Location = new LocationSettings { Mode = LocationMode.Manual, City = "Makkah", Country = "Saudi Arabia", CountryCode = "SA",
            Latitude = 21.3891, Longitude = 39.8579, TimeZoneId = "Asia/Riyadh", Source = "manual" },
        Notifications = notifications ?? new NotificationSettings { SoundKey = "adhan_builtin_09" }
    };

    private static JsonElement Plan(AppSettings settings, DateTime utcNow) =>
        JsonSerializer.SerializeToElement(PrayerAlertPlan.Upcoming(settings, utcNow, "en", new WebPrayerMonthFactory()));

    [Fact]
    public void Upcoming_alerts_are_future_location_clock_instants_with_the_native_prayers() {
        var now = new DateTime(2026, 11, 30, 21, 30, 0, DateTimeKind.Utc); // 00:30 on Dec 1 in Makkah
        var plan = Plan(Makkah(), now);
        Assert.True(plan.GetProperty("enabled").GetBoolean());
        var items = plan.GetProperty("items").EnumerateArray().ToList();
        // Two location days, five prayers each (no Imsak/Sunrise, like PrayerSchedulePlanner), all still ahead.
        Assert.Equal(10, items.Count);
        var nowMs = new DateTimeOffset(now).ToUnixTimeMilliseconds();
        Assert.All(items, item => Assert.True(item.GetProperty("atUnixMilliseconds").GetInt64() > nowMs));
        Assert.Equal("Fajr", items[0].GetProperty("prayer").GetString());
        Assert.Equal("Prayer time: Fajr", items[0].GetProperty("title").GetString());
        Assert.Equal("adhan_builtin_09", items[0].GetProperty("soundId").GetString());

        // The instant matches the location's wall clock: Fajr on Dec 1 in Makkah, converted from Asia/Riyadh.
        var fajr = new WebPrayerMonthFactory().BuildDay(Makkah(), new DateOnly(2026, 12, 1)).Timings.Fajr;
        var expected = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(fajr, DateTimeKind.Unspecified), TimeZoneInfo.FindSystemTimeZoneById("Asia/Riyadh"));
        Assert.Equal(new DateTimeOffset(expected).ToUnixTimeMilliseconds(), items[0].GetProperty("atUnixMilliseconds").GetInt64());
    }

    [Fact]
    public void Per_prayer_sound_override_and_disabled_adhan_are_respected() {
        var overridden = Makkah(new NotificationSettings {
            SoundKey = "adhan_builtin_01",
            PrayerOverrides = [new AdhanPrayerOverride { Prayer = PrayerId.Maghrib, SoundKey = "adhan_silent" }]
        });
        var items = Plan(overridden, new DateTime(2026, 11, 30, 21, 30, 0, DateTimeKind.Utc)).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal("adhan_silent", items.First(item => item.GetProperty("prayer").GetString() == "Maghrib").GetProperty("soundId").GetString());
        Assert.Equal("adhan_builtin_01", items.First(item => item.GetProperty("prayer").GetString() == "Dhuhr").GetProperty("soundId").GetString());

        var off = Plan(Makkah(new NotificationSettings { EnableAdhan = false }), DateTime.UtcNow);
        Assert.False(off.GetProperty("enabled").GetBoolean());
        Assert.Empty(off.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public void Browser_offers_the_same_builtin_adhan_recordings_as_native() {
        Assert.Equal(
            Enumerable.Range(1, 9).Select(index => $"adhan_builtin_{index:00}"),
            PrayerAlertPlatform.Browser.BuiltinSounds.Select(sound => sound.Key));
    }
}
