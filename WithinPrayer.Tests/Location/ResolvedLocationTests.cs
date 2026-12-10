using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Location;

public sealed class ResolvedLocationTests {
    [Theory]
    [InlineData("gps", true)]
    [InlineData("ip", false)]
    [InlineData("manual", false)]
    public void Repeated_provider_fix_in_same_town_keeps_its_names_and_exact_new_point(string source, bool gps) {
        var current = new LocationSettings { Mode = gps ? LocationMode.Gps : LocationMode.Manual, Source = source,
            City = "Wassenaar", Country = "Nederland", CountryCode = "NL", Latitude = 52.1439, Longitude = 4.3946 };
        var next = LocationService.Apply(current, JsonSerializer.SerializeToElement(new {
            useGps = gps, locationSource = source, addressResolved = true, country = "nl", countryName = "Nederland", city = "Wassenaar",
            latitude = 52.14396286010742, longitude = 4.394692420959473, placeId = (long?)null, region = ""
        }), DateTime.UtcNow);
        Assert.Equal("Wassenaar", next.City);
        Assert.Equal("NL", next.CountryCode);
        Assert.Equal(52.14396286010742, next.Latitude);
        Assert.Equal(4.394692420959473, next.Longitude);
        Assert.Null(next.PlaceId);
    }

    [Fact]
    public void Reverse_geocoding_is_not_replaced_by_a_sparse_catalogue_neighbour() {
        var next = LocationService.Apply(new LocationSettings(), JsonSerializer.SerializeToElement(new {
            useGps = true, addressResolved = true, country = "NL", countryName = "Netherlands", city = "Amsterdam",
            latitude = 52.3, longitude = 4.8
        }), DateTime.UtcNow);
        Assert.Equal("Amsterdam", next.City);
        Assert.Equal("NL", next.CountryCode);
        Assert.Equal(52.3, next.Latitude);
        Assert.Equal(4.8, next.Longitude);
    }
}
