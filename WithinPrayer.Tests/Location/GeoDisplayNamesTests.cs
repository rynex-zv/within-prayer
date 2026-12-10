using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
namespace WithinPrayer.Tests.Location;
public sealed class GeoDisplayNamesTests {
    [Theory]
    [InlineData("nl", "NL")]
    [InlineData(" sy ", "SY")]
    public void Iso_codes_are_canonical_when_created_or_loaded(string incoming, string expected) {
        var location = JsonSerializer.Deserialize<LocationSettings>(JsonSerializer.Serialize(new { CountryCode = incoming, Latitude = 52.3897613, Longitude = 4.9121561 }))!;
        Assert.Equal(expected, location.CountryCode);
        Assert.Equal(52.3897613, location.Latitude);
        Assert.Equal(4.9121561, location.Longitude);
    }
    [Fact]
    public void Verified_GPS_display_names_do_not_change_location_identity_or_coordinates() {
        var location = new LocationSettings { CountryCode = "nl", Country = "nl", City = "Amsterdam", Latitude = 52.3897613, Longitude = 4.9121561 };
        Assert.Equal("هولندا", GeoDisplayNames.Country(location.CountryCode, location.Country, "ar"));
        Assert.Equal("أمستردام", GeoDisplayNames.City(location, "ar"));
        Assert.Null(location.PlaceId);
        Assert.Equal(52.3897613, location.Latitude);
        Assert.Equal(4.9121561, location.Longitude);
    }
    [Fact]
    public void Arabic_city_labels_are_by_ID_and_do_not_guess_missing_names() {
        var location = new LocationSettings { PlaceId = 170063, CountryCode = "SY", City = "Aleppo" };
        Assert.Equal("حلب", GeoDisplayNames.City(location, "ar"));
        Assert.Equal("Aleppo", GeoDisplayNames.City(location with { City = "حلب" }, "en"));
        Assert.Equal("Untranslated village", GeoDisplayNames.City(location with { PlaceId = 999999999, City = "Untranslated village" }, "ar"));
    }
}
