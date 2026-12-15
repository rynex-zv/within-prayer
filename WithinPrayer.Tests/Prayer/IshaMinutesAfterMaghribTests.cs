using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Prayer;

/// <summary>Isha can be set the way mosques say it: a number of minutes after Maghrib.</summary>
public sealed class IshaMinutesAfterMaghribTests {
    private static readonly LocationSettings Amsterdam = new() {
        CountryCode = "NL", City = "Amsterdam", Latitude = 52.3676, Longitude = 4.9041, TimeZoneId = "Europe/Amsterdam"
    };

    [Fact]
    public void Custom_minutes_put_Isha_exactly_that_long_after_Maghrib() {
        var settings = new AppSettings {
            Method = CalculationMethod.Custom, Location = Amsterdam,
            SunAngles = new SunAngleSettings { Fajr = 18, Isha = 17, IshaMinutesAfterMaghrib = 75 }
        };
        var day = new WebPrayerMonthFactory().BuildDay(settings, new DateOnly(2026, 12, 15)).Timings;
        Assert.Equal(TimeSpan.FromMinutes(75), day.Isha - day.Maghrib);
    }

    [Fact]
    public void Zero_minutes_keeps_the_Isha_angle() {
        var factory = new WebPrayerMonthFactory();
        var date = new DateOnly(2026, 12, 15);
        var angle = new AppSettings { Method = CalculationMethod.Custom, Location = Amsterdam, SunAngles = new SunAngleSettings { Fajr = 18, Isha = 17 } };
        var minutes = angle with { SunAngles = new SunAngleSettings { Fajr = 18, Isha = 17, IshaMinutesAfterMaghrib = 60 } };
        Assert.NotEqual(factory.BuildDay(angle, date).Timings.Isha, factory.BuildDay(minutes, date).Timings.Isha);
        Assert.Equal("17", CalculationMethodPresetCatalog.ResolvePreset(angle).Isha);
        Assert.Equal("60 min", CalculationMethodPresetCatalog.ResolvePreset(minutes).Isha);
    }

    [Fact]
    public void Settings_page_starts_from_the_current_method_so_switching_to_Custom_keeps_the_times() {
        var ummAlQura = new AppSettings { Method = CalculationMethod.UmmAlQura, Location = Amsterdam };
        var effective = CalculationMethodPresetCatalog.EffectiveSunAngles(ummAlQura);
        Assert.Equal(18.5, effective.Fajr);
        Assert.Equal(90, effective.IshaMinutesAfterMaghrib);

        var factory = new WebPrayerMonthFactory();
        var date = new DateOnly(2026, 12, 15);
        var custom = factory.BuildDay(ummAlQura with { Method = CalculationMethod.Custom, SunAngles = effective }, date).Timings;
        var original = factory.BuildDay(ummAlQura, date).Timings;
        Assert.Equal(original.Fajr, custom.Fajr);
        Assert.Equal(original.Isha, custom.Isha);

        var egypt = CalculationMethodPresetCatalog.EffectiveSunAngles(ummAlQura with { Method = CalculationMethod.Egypt });
        Assert.Equal(17.5, egypt.Isha);
        Assert.Equal(0, egypt.IshaMinutesAfterMaghrib);

        var noPlace = new AppSettings { Method = CalculationMethod.Auto };
        Assert.Same(noPlace.SunAngles, CalculationMethodPresetCatalog.EffectiveSunAngles(noPlace));
    }

    [Fact]
    public void Adhan_settings_save_and_report_the_minutes_and_reject_impossible_values() {
        var dispatcher = new WebCoreRpcDispatcher();
        dispatcher.Dispatch("settings.update", JsonSerializer.SerializeToElement(new { section = "adhan", field = "calculationMethod", value = "Custom" }));
        dispatcher.Dispatch("settings.update", JsonSerializer.SerializeToElement(new { section = "adhan", field = "ishaMinutes", value = 80 }));
        var snapshot = JsonSerializer.SerializeToElement(dispatcher.Dispatch("settings.getSnapshot", JsonSerializer.SerializeToElement(new { section = "adhan" })));
        Assert.Equal(80, snapshot.GetProperty("ishaMinutes").GetInt32());

        Assert.Throws<ArgumentException>(() => dispatcher.Dispatch("settings.update", JsonSerializer.SerializeToElement(new { section = "adhan", field = "ishaMinutes", value = -5 })));
        var after = JsonSerializer.SerializeToElement(dispatcher.Dispatch("settings.getSnapshot", JsonSerializer.SerializeToElement(new { section = "adhan" })));
        Assert.Equal(80, after.GetProperty("ishaMinutes").GetInt32());
    }
}
