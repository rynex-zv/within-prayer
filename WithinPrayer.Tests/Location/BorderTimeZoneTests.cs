using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Location;

/// <summary>
/// Near a border the light map can be on the wrong side, so a GPS fix there takes the phone's own zone (the phone is
/// physically there). Away from borders, or when the phone's clock is none of the clocks around, the map decides:
/// a phone set to another zone (travel, VPN, a wrong setting) must not move a city's prayer times.
/// </summary>
public sealed class BorderTimeZoneTests {
    // On the Caia, the Spain-Portugal border (Elvas / Badajoz): Spain is an hour ahead of Portugal.
    private const double BorderLat = 38.88, BorderLon = -7.03;

    [Theory]
    [InlineData("Europe/Lisbon")]
    [InlineData("Europe/Madrid")]
    public void At_a_border_the_phone_decides_the_side(string phone) {
        Assert.Equal(phone, CoordinateTimeZone.For(BorderLat, BorderLon, phone));
    }

    [Fact]
    public void At_a_border_a_phone_clock_that_is_none_of_the_sides_is_ignored() {
        var map = CoordinateTimeZone.For(BorderLat, BorderLon);
        Assert.Contains(map, new[] { "Europe/Lisbon", "Europe/Madrid" });
        Assert.Equal(map, CoordinateTimeZone.For(BorderLat, BorderLon, "Asia/Tokyo"));
    }

    [Fact]
    public void Away_from_borders_the_map_decides() {
        // Madrid with a phone on Lisbon time (VPN, travel or a wrong setting): still Madrid's clock.
        Assert.Equal("Europe/Madrid", CoordinateTimeZone.For(40.42, -3.70, "Europe/Lisbon"));
        // New York with a phone on Amsterdam time: still New York.
        Assert.Equal("America/New_York", CoordinateTimeZone.For(40.71, -74.01, "Europe/Amsterdam"));
    }

    [Fact]
    public void Same_clock_zones_are_one_clock() {
        Assert.True(LocationClock.SameClock("Europe/Amsterdam", "Europe/Berlin"));
        Assert.False(LocationClock.SameClock("Europe/Lisbon", "Europe/Madrid"));
        Assert.False(LocationClock.SameClock("Asia/Riyadh", "Asia/Tehran"));
    }
}
