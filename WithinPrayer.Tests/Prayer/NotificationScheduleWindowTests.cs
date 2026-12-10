using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Prayer;

/// <summary>Every notification scheduler uses one window rule and the same offline engine as Today.</summary>
public sealed class NotificationScheduleWindowTests {
    private static PrayerMonth Month(int year, int month) => new() {
        Year = year, Month = month,
        Days = Enumerable.Range(1, DateTime.DaysInMonth(year, month)).Select(day => new PrayerDay { Date = new DateOnly(year, month, day) }).ToList()
    };

    [Fact]
    public void Late_in_the_month_the_next_month_is_added_and_the_window_is_capped() {
        var today = new DateOnly(2026, 11, 10); // 21 days left: next month added, 52 days capped to 45
        Assert.True(NotificationScheduleWindow.NeedsNextMonth(today, Month(2026, 11)));
        var days = NotificationScheduleWindow.Select(today, Month(2026, 11), Month(2026, 12));
        Assert.Equal(today, days[0].Date);
        Assert.Equal(NotificationScheduleWindow.MaxDays, days.Count);
        Assert.Equal(days.Select(day => day.Date).Distinct().Count(), days.Count);
        Assert.True(days.SequenceEqual(days.OrderBy(day => day.Date)));
    }

    [Fact]
    public void Early_in_a_long_month_only_the_current_month_is_used() {
        var today = new DateOnly(2026, 12, 1);
        Assert.False(NotificationScheduleWindow.NeedsNextMonth(today, Month(2026, 12)));
        Assert.Equal(31, NotificationScheduleWindow.Select(today, Month(2026, 12), null).Count);
    }

    [Fact]
    public async Task Build_reads_months_through_the_shared_engine() {
        var settings = new AppSettings {
            Location = new LocationSettings { Mode = LocationMode.Manual, City = "Makkah", CountryCode = "SA", Latitude = 21.3891, Longitude = 39.8579, TimeZoneId = "Asia/Riyadh", Source = "manual" }
        };
        var cache = Path.Combine(Path.GetTempPath(), "pray-window-" + Guid.NewGuid().ToString("N"));
        try {
            var service = new PrayerTimesService(new SharedCorePrayerTimesClient(new WebPrayerMonthFactory()), new PrayerTimesCache(cache));
            var days = await NotificationScheduleWindow.BuildAsync(service, settings, new DateTime(2026, 11, 30), CancellationToken.None);
            var expected = new WebPrayerMonthFactory().BuildDay(settings, new DateOnly(2026, 12, 1));
            var december1 = days.Single(day => day.Date == new DateOnly(2026, 12, 1));
            Assert.Equal(expected.Timings.Fajr, december1.Timings.Fajr);
            Assert.Equal(new DateOnly(2026, 11, 30), days[0].Date);
        } finally {
            if (Directory.Exists(cache)) Directory.Delete(cache, true);
        }
    }

    [Fact]
    public void No_app_scheduler_uses_the_online_prayer_time_client_or_its_own_window() {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "WithinPrayer.slnx"))) root = root.Parent;
        var app = Path.Combine(root!.FullName, "WithinPrayer");
        foreach (var file in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories).Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))) {
            var source = File.ReadAllText(file);
            Assert.False(source.Contains("new AladhanPrayerTimesClient", StringComparison.Ordinal), $"{file} uses the online client");
            Assert.False(source.Contains(".Take(45)", StringComparison.Ordinal), $"{file} has its own schedule window");
        }
    }
}
