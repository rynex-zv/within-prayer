using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Prayer;

/// <summary>
/// Above the polar circle the sun does not rise (winter) or set (summer) for weeks. The engine then had no times and
/// the app showed identical, runtime-dependent placeholder clocks (web 00:54, Windows 01:00) and scheduled them.
/// </summary>
public sealed class PolarDayTests {
    private static AppSettings Tromso(string language = "en") => new() {
        Language = language,
        Method = CalculationMethod.MuslimWorldLeague,
        HighLatitudeRule = HighLatitudeRule.SeventhOfTheNight,
        Location = new LocationSettings { Mode = LocationMode.Manual, City = "Tromsø", Country = "Norway", CountryCode = "NO",
            Latitude = 69.6492, Longitude = 18.9553, TimeZoneId = "Europe/Oslo", Source = "manual" }
    };

    private static PrayerScheduleService Service(AppSettings settings, DateTime utcNow) {
        var repository = new SettingsService(new InMemorySettingsStore());
        repository.Save(settings);
        DateTime? month = null;
        return new PrayerScheduleService(repository, () => settings.Language, () => utcNow, () => month, value => month = value);
    }

    [Theory]
    [InlineData(2026, 11, 30)] // polar night
    [InlineData(2026, 6, 21)]  // midnight sun
    public void Polar_days_report_unavailable_instead_of_placeholder_times(int year, int month, int day) {
        var factory = new WebPrayerMonthFactory();
        var date = new DateOnly(year, month, day);
        Assert.Throws<PrayerTimesUnavailableException>(() => factory.BuildDay(Tromso(), date));
        Assert.Null(factory.TryBuildDay(Tromso(), date));
        Assert.DoesNotContain(factory.BuildMonth(Tromso(), year, month).Days, item => item.Date == date);
    }

    [Theory]
    [InlineData("en", "sun does not rise or set")]
    [InlineData("ar", "لا تشرق الشمس")]
    public void Today_shows_a_localized_explanation(string language, string expected) {
        var today = JsonSerializer.SerializeToElement(Service(Tromso(language), new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc)).Today());
        Assert.Contains(expected, today.GetProperty("statusMessage").GetString());
        Assert.Empty(today.GetProperty("todayTimings").EnumerateArray());
    }

    [Fact]
    public void Calendar_keeps_every_day_and_blanks_only_polar_days() {
        var calendar = JsonSerializer.SerializeToElement(Service(Tromso(), new DateTime(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc)).Execute("calendar.getSnapshot"));
        var days = calendar.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(30, days.Count);
        Assert.Equal("—", days.Single(day => day.GetProperty("dayNumber").GetInt32() == 30).GetProperty("fajr").GetString());
        Assert.Matches(@"^\d{2}:\d{2}$", days.Single(day => day.GetProperty("dayNumber").GetInt32() == 1).GetProperty("dhuhr").GetString()!);
        Assert.False(string.IsNullOrEmpty(calendar.GetProperty("statusMessage").GetString()));
    }

    [Fact]
    public void The_last_day_with_a_sunrise_still_shows_its_times() {
        var factory = new WebPrayerMonthFactory();
        var lastLight = Enumerable.Range(1, 30).Select(day => new DateOnly(2026, 11, day))
            .Last(date => factory.TryBuildDay(Tromso(), date) is not null && factory.TryBuildDay(Tromso(), date.AddDays(1)) is null);
        var noon = lastLight.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc);
        var today = JsonSerializer.SerializeToElement(Service(Tromso(), noon).Today());
        Assert.Equal("", today.GetProperty("statusMessage").GetString());
        Assert.NotEmpty(today.GetProperty("todayTimings").EnumerateArray());
        var widget = WidgetRpcService.BuildProjection(Tromso(), LocationClock.Now(Tromso(), noon), "en");
        Assert.NotEqual("error", widget.Status);
    }

    [Fact]
    public void Ordinary_latitudes_are_unchanged() {
        var amsterdam = Tromso() with { Location = Tromso().Location with { City = "Amsterdam", CountryCode = "NL", Latitude = 52.3676, Longitude = 4.9041, TimeZoneId = "Europe/Amsterdam" } };
        var month = new WebPrayerMonthFactory().BuildMonth(amsterdam, 2026, 6);
        Assert.Equal(30, month.Days.Count);
        Assert.All(month.Days, day => Assert.True(day.Timings.Fajr < day.Timings.Sunrise && day.Timings.Maghrib < day.Timings.Isha));
    }
}
