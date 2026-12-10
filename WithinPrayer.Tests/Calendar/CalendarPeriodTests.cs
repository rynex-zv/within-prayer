using System.Globalization;
using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests;

public sealed class CalendarPeriodTests {
    [Theory]
    [InlineData(2026, 28, 4)]
    [InlineData(2028, 29, 6)]
    public void Gregorian_year_has_real_weekdays_and_leap_day(int year, int februaryDays, int januaryWeekday) {
        var period = CalendarPeriodPresenter.Build(new DateTime(year, 11, 20), false);
        Assert.Equal(12, period.Months.Length);
        Assert.Equal(februaryDays, period.Months[1].DayCount);
        Assert.Equal(januaryWeekday, period.Months[0].StartWeekday);
        Assert.Equal($"{year}-01-01", period.YearStartDate);
        Assert.Equal($"{year}-12-31", period.YearEndDate);
        Assert.All(period.Months, month => Assert.Equal((int)DateTime.ParseExact(month.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture).DayOfWeek, month.StartWeekday));
    }

    [Fact]
    public void Hijri_year_uses_12_complete_Umm_al_Qura_months_and_rolls_over() {
        var calendar = new UmAlQuraCalendar();
        var period = CalendarPeriodPresenter.Build(new DateTime(2026, 11, 20), true);
        Assert.Equal(1448, period.Year);
        Assert.All(period.Months, month => {
            Assert.InRange(month.DayCount, 29, 30);
            var start = DateTime.ParseExact(month.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            Assert.Equal(month.Number, calendar.GetMonth(start));
            Assert.Equal(1, calendar.GetDayOfMonth(start));
            Assert.Equal(month.DayCount, calendar.GetDaysInMonth(period.Year, month.Number));
        });
        var next = CalendarPeriodPresenter.Build(DateTime.Parse(period.NextYear, CultureInfo.InvariantCulture), true);
        Assert.Equal(1449, next.Year);
        Assert.Equal(1, next.Month);
        Assert.Equal(period.YearStartDate, next.PreviousYear);
    }

    [Fact]
    public void Picking_a_Hijri_month_keeps_its_anchor_and_complete_prayer_rows_across_Gregorian_months() {
        var settings = new AppSettings {
            Method = CalculationMethod.UmmAlQura,
            Location = new LocationSettings { Latitude = 21.3891, Longitude = 39.8579, CountryCode = "SA", TimeZoneId = "Asia/Riyadh" }
        };
        var repository = new SettingsService(new InMemorySettingsStore());
        repository.Save(settings);
        DateTime? selected = null;
        var service = new PrayerScheduleService(repository, () => "ar", () => new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc), () => selected, value => selected = value);
        var year = CalendarPeriodPresenter.Build(new DateTime(2026, 11, 20), true);
        foreach (var month in year.Months) {
            var snapshot = JsonSerializer.SerializeToElement(service.Execute("calendar.setMonth", month.StartDate));
            var days = snapshot.GetProperty("hijriDays").EnumerateArray().ToArray();
            Assert.Equal(month.StartDate, snapshot.GetProperty("anchorDate").GetString());
            Assert.Equal(month.DayCount, days.Length);
            Assert.Equal(month.StartDate, days[0].GetProperty("sourceDate").GetString());
            Assert.Equal(Enumerable.Range(1, month.DayCount), days.Select(day => day.GetProperty("hijriDay").GetInt32()));
            Assert.All(days, day => {
                Assert.Equal(month.Number, day.GetProperty("hijriMonth").GetInt32());
                Assert.Equal(1448, day.GetProperty("hijriYear").GetInt32());
                Assert.Matches(@"^\d{2}:\d{2}$", day.GetProperty("fajr").GetString()!);
            });
            // Week/day navigation can include the complete week at both edges.
            Assert.True(snapshot.GetProperty("contextDays").GetArrayLength() >= days.Length + 14);
        }
    }
}
