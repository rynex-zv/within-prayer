using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Maui.Networking;

namespace WithinPrayer.Services;

/// <summary>
/// Location from the public IP address, used only while GPS is not allowed. One geolocation lookup per public-IP
/// change: every refresh first asks the unlimited IP echo (api.ipify.org) and reuses the saved result while the
/// address is the same. Refreshing every 15 minutes used to call ipapi.co each time and got the app rate-limited
/// (HTTP 429). ipwho.is is the fallback provider. Same rule as the browser (webPlatformAdapter.ts).
/// </summary>
public sealed class IpLocationService : IIpLocationService {
    private const string PublicIpUrl = "https://api.ipify.org?format=json";
    private const string PrimaryUrl = "https://ipapi.co/json/";
    private const string FallbackUrl = "https://ipwho.is/";
    private readonly HttpClient _httpClient;
    private readonly IAppLogger _logger;
    private readonly string _cachePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public IpLocationService(HttpClient httpClient, IAppLogger logger) {
        _httpClient = httpClient;
        _logger = logger;
        _cachePath = Path.Combine(AutomationRuntime.DataRoot, "ip_location_cache.json");
    }

    public async Task<GeoLocationResult?> GetCurrentLocationAsync(CancellationToken cancellationToken) {
        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet) return null;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
            var cached = ReadCache();
            var ip = await TryGetPublicIpAsync(cancellationToken).ConfigureAwait(false);
            if (cached is not null && ip is not null && cached.Ip == ip) return cached.Result;

            var result = await TryPrimaryAsync(cancellationToken).ConfigureAwait(false)
                ?? await TryFallbackAsync(cancellationToken).ConfigureAwait(false);
            if (result is null) {
                // Both providers failed (offline, rate limit): the last known IP location is still the best answer.
                return cached?.Result;
            }
            if (ip is not null) WriteCache(new IpLocationCache(ip, result));
            _logger.LogEvent("IpLocation.Lookup", $"ipChanged={(cached?.Ip != ip)};city={result.City};country={result.CountryCode}");
            return result;
        } finally {
            _gate.Release();
        }
    }

    private async Task<string?> TryGetPublicIpAsync(CancellationToken cancellationToken) {
        try {
            var response = await _httpClient.GetFromJsonAsync<JsonElement>(PublicIpUrl, cancellationToken).ConfigureAwait(false);
            return response.TryGetProperty("ip", out var ip) ? ip.GetString() : null;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger.LogException(ex, "IpLocationService.PublicIp");
            return null;
        }
    }

    private async Task<GeoLocationResult?> TryPrimaryAsync(CancellationToken cancellationToken) {
        try {
            var response = await _httpClient.GetFromJsonAsync<IpApiResponse>(PrimaryUrl, cancellationToken).ConfigureAwait(false);
            if (response == null || !HasValidCoordinates(response.Latitude, response.Longitude)) return null;
            return new GeoLocationResult {
                City = response.City ?? "",
                Country = response.CountryName ?? "",
                CountryCode = response.CountryCode ?? "",
                Latitude = response.Latitude,
                Longitude = response.Longitude,
                TimeZoneId = response.TimeZone ?? ""
            };
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger.LogException(ex, "IpLocationService.Primary");
            return null;
        }
    }

    private async Task<GeoLocationResult?> TryFallbackAsync(CancellationToken cancellationToken) {
        try {
            var response = await _httpClient.GetFromJsonAsync<JsonElement>(FallbackUrl, cancellationToken).ConfigureAwait(false);
            if (!response.TryGetProperty("success", out var success) || !success.GetBoolean()) return null;
            var latitude = response.GetProperty("latitude").GetDouble();
            var longitude = response.GetProperty("longitude").GetDouble();
            if (!HasValidCoordinates(latitude, longitude)) return null;
            return new GeoLocationResult {
                City = response.TryGetProperty("city", out var city) ? city.GetString() ?? "" : "",
                Country = response.TryGetProperty("country", out var country) ? country.GetString() ?? "" : "",
                CountryCode = response.TryGetProperty("country_code", out var code) ? code.GetString() ?? "" : "",
                Latitude = latitude,
                Longitude = longitude,
                TimeZoneId = response.TryGetProperty("timezone", out var zone) && zone.TryGetProperty("id", out var id) ? id.GetString() ?? "" : ""
            };
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger.LogException(ex, "IpLocationService.Fallback");
            return null;
        }
    }

    private IpLocationCache? ReadCache() {
        try {
            return File.Exists(_cachePath)
                ? JsonSerializer.Deserialize<IpLocationCache>(File.ReadAllText(_cachePath))
                : null;
        } catch {
            return null; // a cache only: a bad file just means one extra lookup
        }
    }

    private void WriteCache(IpLocationCache cache) {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            var temp = $"{_cachePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(cache));
            File.Move(temp, _cachePath, overwrite: true);
        } catch (Exception ex) {
            _logger.LogException(ex, "IpLocationService.WriteCache");
        }
    }

    private static bool HasValidCoordinates(double latitude, double longitude) {
        return latitude is >= -90 and <= 90
            && longitude is >= -180 and <= 180
            && (Math.Abs(latitude) > 0.000001 || Math.Abs(longitude) > 0.000001);
    }

    private sealed record IpLocationCache(string Ip, GeoLocationResult Result);

    private sealed class IpApiResponse {
        [JsonPropertyName("city")]
        public string? City { get; set; }

        [JsonPropertyName("country_name")]
        public string? CountryName { get; set; }

        [JsonPropertyName("country_code")]
        public string? CountryCode { get; set; }

        [JsonPropertyName("latitude")]
        public double Latitude { get; set; }

        [JsonPropertyName("longitude")]
        public double Longitude { get; set; }

        [JsonPropertyName("timezone")]
        public string? TimeZone { get; set; }
    }
}
