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
    public void Adhan_settings_save_the_minutes_and_bring_every_value_inside_its_limits() {
        var dispatcher = new WebCoreRpcDispatcher();
        object? Set(string field, object value) => dispatcher.Dispatch("settings.update", JsonSerializer.SerializeToElement(new { section = "adhan", field, value }));
        JsonElement Snapshot() => JsonSerializer.SerializeToElement(dispatcher.Dispatch("settings.getSnapshot", JsonSerializer.SerializeToElement(new { section = "adhan" })));
        Set("calculationMethod", "Custom");

        Set("ishaMinutes", 80);
        Assert.Equal(80, Snapshot().GetProperty("ishaMinutes").GetInt32());
        Set("ishaMinutes", 10);
        Assert.Equal(SunAngleSettings.MinIshaMinutesAfterMaghrib, Snapshot().GetProperty("ishaMinutes").GetInt32());
        Set("ishaMinutes", 500);
        Assert.Equal(SunAngleSettings.MaxIshaMinutesAfterMaghrib, Snapshot().GetProperty("ishaMinutes").GetInt32());
        Set("ishaMinutes", 0);
        Assert.Equal(0, Snapshot().GetProperty("ishaMinutes").GetInt32());

        Set("fajrAngle", 30.0);
        Set("ishaAngle", 2.0);
        var snapshot = Snapshot();
        Assert.Equal(SunAngleSettings.MaxFajrAngle, snapshot.GetProperty("fajrAngle").GetDouble());
        Assert.Equal(SunAngleSettings.MinIshaAngle, snapshot.GetProperty("ishaAngle").GetDouble());
        var limits = snapshot.GetProperty("angleLimits");
        Assert.Equal(45, limits.GetProperty("ishaMinutesMin").GetInt32());
        Assert.Equal(150, limits.GetProperty("ishaMinutesMax").GetInt32());
    }

    [Fact]
    public void Values_stored_before_the_limits_existed_are_calculated_inside_them() {
        var factory = new WebPrayerMonthFactory();
        var date = new DateOnly(2026, 12, 15);
        var old = new AppSettings { Method = CalculationMethod.Custom, Location = Amsterdam, SunAngles = new SunAngleSettings { Fajr = 18, Isha = 17, IshaMinutesAfterMaghrib = 300 } };
        var day = factory.BuildDay(old, date).Timings;
        Assert.Equal(TimeSpan.FromMinutes(150), day.Isha - day.Maghrib);
    }
}
