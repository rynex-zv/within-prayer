namespace WithinPrayer.Core.Models;

public enum LocationMode {
    Gps,
    Manual
}

public sealed record LocationSettings {
    public long? PlaceId { get; init; }
    public string Region { get; init; } = "";
    public LocationMode Mode { get; init; } = LocationMode.Gps;
    public string City { get; init; } = "";
    public string Country { get; init; } = "";
    private string _countryCode = "";
    public string CountryCode { get => _countryCode; init => _countryCode = (value ?? "").Trim().ToUpperInvariant(); }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public string TimeZoneId { get; init; } = "";
    public DateTime? LastUpdatedUtc { get; init; }
    public string Source { get; init; } = "";
}
