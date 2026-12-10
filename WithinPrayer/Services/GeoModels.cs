namespace WithinPrayer.Services;

public sealed class GeoLocationResult {
    public string City { get; init; } = "";
    public string Country { get; init; } = "";
    private string _countryCode = "";
    public string CountryCode { get => _countryCode; init => _countryCode = (value ?? "").Trim().ToUpperInvariant(); }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public string TimeZoneId { get; init; } = "";
}
