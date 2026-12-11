using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace WithinPrayer.Services;

/// <summary>
/// Rynex's own place catalogue (https://api-app.rynex.nl/api/v1/geo, GeoNames data): the preferred lookup. Gives the
/// nearest place with country, region and time zone, in Arabic or English. When it is down or gone, the next
/// providers (Photon, Nominatim) take over; see <see cref="GeoService"/>.
/// </summary>
public sealed class RynexGeoProvider : IGeoProvider {
    public static readonly Uri BaseAddress = new("https://api-app.rynex.nl/api/v1/geo/");
    private readonly HttpClient _httpClient;

    public RynexGeoProvider(HttpClient httpClient) {
        _httpClient = httpClient;
    }

    public async Task<GeoLocationResult?> ReverseAsync(double latitude, double longitude, CancellationToken cancellationToken) {
        var url = $"reverse?lat={latitude.ToString(CultureInfo.InvariantCulture)}&lon={longitude.ToString(CultureInfo.InvariantCulture)}&lang={Language()}";
        using var response = await _httpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null; // no place near (open sea): the next provider may know
        response.EnsureSuccessStatusCode(); // anything else is a failure: the next provider is tried
        var body = await response.Content.ReadFromJsonAsync<ReverseResponse>(cancellationToken).ConfigureAwait(false);
        return Map(body?.Place);
    }

    public async Task<GeoLocationResult?> ForwardAsync(string query, CancellationToken cancellationToken) {
        var url = $"places?q={Uri.EscapeDataString(query)}&limit=1&lang={Language()}";
        using var response = await _httpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<SearchResponse>(cancellationToken).ConfigureAwait(false);
        return Map(body?.Places?.FirstOrDefault());
    }

    private static string Language() => LocalizationManager.CurrentLanguage.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? "ar" : "en";

    private static GeoLocationResult? Map(Place? place) =>
        place is null || string.IsNullOrWhiteSpace(place.CountryCode) ? null : new GeoLocationResult {
            City = place.Name ?? "",
            Country = place.CountryName ?? "",
            CountryCode = place.CountryCode,
            Latitude = place.Latitude,
            Longitude = place.Longitude,
            TimeZoneId = place.TimeZoneId ?? ""
        };

    private sealed class ReverseResponse {
        [JsonPropertyName("place")] public Place? Place { get; set; }
    }

    private sealed class SearchResponse {
        [JsonPropertyName("places")] public List<Place>? Places { get; set; }
    }

    private sealed class Place {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("countryCode")] public string? CountryCode { get; set; }
        [JsonPropertyName("countryName")] public string? CountryName { get; set; }
        [JsonPropertyName("latitude")] public double Latitude { get; set; }
        [JsonPropertyName("longitude")] public double Longitude { get; set; }
        [JsonPropertyName("timeZoneId")] public string? TimeZoneId { get; set; }
    }
}
