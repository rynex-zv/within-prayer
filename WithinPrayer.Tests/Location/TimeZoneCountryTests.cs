using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Location;

/// <summary>A location whose place-name lookup failed still has a country: its time zone's.</summary>
public sealed class TimeZoneCountryTests {
    [Theory]
    [InlineData("Asia/Damascus", "SY")]
    [InlineData("Europe/Istanbul", "TR")]
    [InlineData("Asia/Jakarta", "ID")]
    [InlineData("America/New_York", "US")]
    [InlineData("Asia/Calcutta", "IN")] // old alias
    public void Every_zone_knows_its_country(string zone, string country) => Assert.Equal(country, TimeZoneCountry.Of(zone));

    [Theory]
    [InlineData("UTC")]
    [InlineData("Etc/GMT+3")]
    [InlineData("")]
    [InlineData(null)]
    public void Zones_without_a_country_give_none(string? zone) => Assert.Null(TimeZoneCountry.Of(zone));

    [Fact]
    public void Auto_calculation_without_a_country_code_uses_the_zone_country() {
        Assert.Equal(MethodResolver.ResolveRequired("TR"), MethodResolver.ResolveRequired("", "Europe/Istanbul"));
        Assert.Equal(MethodResolver.ResolveRequired("ID"), MethodResolver.ResolveRequired(null, "Asia/Jakarta"));
    }

    [Fact]
    public void Prayer_times_load_for_a_gps_fix_without_place_name() {
        var settings = new AppSettings {
            Location = new LocationSettings { Mode = LocationMode.Gps, Latitude = 41.0082, Longitude = 28.9784, TimeZoneId = "Europe/Istanbul", Source = "gps" }
        };
        var day = new WebPrayerMonthFactory().BuildDay(settings, new DateOnly(2026, 12, 11));
        Assert.True(day.Timings.Dhuhr > day.Timings.Fajr);
    }
}
