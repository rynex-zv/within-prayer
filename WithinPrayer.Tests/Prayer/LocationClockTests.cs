using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Prayer;

/// <summary>Prayer times live in the location's clock; "now" comparisons and OS scheduling must respect that.</summary>
public sealed class LocationClockTests {
    private static readonly TimeZoneInfo Amsterdam = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");

    private static AppSettings Makkah() => new() {
        Location = new LocationSettings { Mode = LocationMode.Manual, City = "Makkah", CountryCode = "SA", Latitude = 21.3891, Longitude = 39.8579, TimeZoneId = "Asia/Riyadh", Source = "manual" }
    };

    [Fact]
    public void Now_is_the_locations_wall_clock() {
        var now = LocationClock.Now(Makkah(), new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 11, 30, 13, 0, 0), now);
    }

    [Fact]
    public void Scheduling_converts_a_distant_location_to_the_device_clock() {
        var day = new WebPrayerMonthFactory().BuildDay(Makkah(), new DateOnly(2026, 11, 30));
        var device = LocationClock.ToDeviceTime(day, Amsterdam);
        // Riyadh is UTC+3, Amsterdam UTC+1 in November: the same instant is two hours earlier on the device clock.
        Assert.Equal(day.Timings.Dhuhr.AddHours(-2), device.Timings.Dhuhr);
        Assert.Equal(day.Timings.Fajr.AddHours(-2), device.Timings.Fajr);
        Assert.Equal(day.Date, device.Date);
    }

    [Fact]
    public void Same_zone_days_are_left_untouched() {
        var settings = Makkah() with { Location = Makkah().Location with { TimeZoneId = "Europe/Amsterdam", Latitude = 52.37, Longitude = 4.89 } };
        var day = new WebPrayerMonthFactory().BuildDay(settings, new DateOnly(2026, 11, 30));
        Assert.Same(day, LocationClock.ToDeviceTime(day, Amsterdam));
    }

    [Fact]
    public void Native_widgets_and_snooze_use_the_location_clock() {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "WithinPrayer.slnx"))) root = root.Parent;
        string Read(params string[] parts) => File.ReadAllText(Path.Combine([root!.FullName, .. parts]));
        Assert.Contains("LocationClock.Now", Read("WithinPrayer", "Services", "WindowsWidgetProjectionPublisher.cs"));
        Assert.Contains("LocationClock.Now", Read("WithinPrayer", "Platforms", "Android", "AndroidWidgetEnvironment.cs"));
        Assert.Contains("LocationClock.Now", Read("WithinPrayer", "Services", "AdhanPlaybackService.cs"));
        Assert.Contains("LocationClock.ToDeviceTime", Read("WithinPrayer", "Services", "LocalNotificationScheduler.cs"));
    }
}
