using System.Text.Json;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// The Locations settings domain for every platform: one place list, one projection and one set of rules for
/// confirming a location (GPS, IP or a manually chosen place). Platform capabilities (GPS fixes, IP lookup,
/// reverse geocoding) stay in the hosts; they hand their result to <see cref="Update"/> like the UI does.
/// </summary>
public sealed class LocationService {
    private const double CoordinateTolerance = 0.000001;
    private const double CatalogMatchRadiusKm = 50;

    private readonly ISettingsRepository _settings;
    private readonly Func<IEnumerable<WebPlaceOption>> _rememberedPlaces;

    /// <param name="rememberedPlaces">Places this device resolved before (native geocoding cache); none in the browser.</param>
    public LocationService(ISettingsRepository settings, Func<IEnumerable<WebPlaceOption>>? rememberedPlaces = null) {
        _settings = settings;
        _rememberedPlaces = rememberedPlaces ?? (() => []);
    }

    public static bool HasUsableCoordinates(double latitude, double longitude) => QiblaProjection.HasLocation(latitude, longitude);

    /// <summary>An automatic (background) refresh may replace the stored location only if the user did not choose it by hand.</summary>
    public static bool AllowsAutomaticRefresh(LocationSettings location) =>
        SourceOf(location) != "manual" || !HasUsableCoordinates(location.Latitude, location.Longitude);

    public static string SourceOf(LocationSettings location) =>
        string.IsNullOrWhiteSpace(location.Source)
            ? location.Mode == LocationMode.Gps ? "gps" : "manual"
            : location.Source.ToLowerInvariant();

    public object Snapshot(string language) {
        var settings = _settings.Load();
        var location = settings.Location;
        string T(string key) => WebCatalog.Translate(language, key);

        // Catalog first (authoritative coordinates), then places this device resolved, then the current place
        // so the picker can always show where the user is (e.g. an IP-resolved town that is not in the catalog).
        var places = WebCatalog.Places
            .Concat(_rememberedPlaces().Where(place => place.Id is not null || !WebCatalog.Places.Any(known => SamePlace(known, place.CountryCode, place.Country, place.City))))
            .Where(place => !string.IsNullOrWhiteSpace(place.Country) && !string.IsNullOrWhiteSpace(place.City))
            .GroupBy(place => place.Id is { } id ? $"id:{id}" : $"name:{place.CountryCode}|{place.City}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        if (!string.IsNullOrWhiteSpace(location.City) &&
            !places.Any(place => location.PlaceId is { } id ? place.Id == id : SamePlace(place, location.CountryCode, location.Country, location.City))) {
            places.Insert(0, new WebPlaceOption(
                string.IsNullOrWhiteSpace(location.Country) ? T("UnknownCountry") : location.Country.Trim(),
                string.IsNullOrWhiteSpace(location.CountryCode) ? location.Country.Trim() : location.CountryCode.Trim(),
                location.City.Trim(),
                location.Latitude,
                location.Longitude,
                location.TimeZoneId, location.PlaceId, location.Region));
        }

        var countryPlaces = places
            .GroupBy(place => string.IsNullOrWhiteSpace(place.CountryCode) ? place.Country : place.CountryCode, StringComparer.OrdinalIgnoreCase)
            .Select(group => new {
                code = group.First().CountryCode,
                name = group.First().Country,
                cities = group.Select(place => place.City).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            })
            .ToArray();
        var countries = countryPlaces.Concat(GeoStarter.Countries.Select(country => new { code = country.Code, name = country.Name, cities = country.Cities }))
            .GroupBy(country => country.code, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).OrderBy(country => country.name).ToArray();

        var source = SourceOf(location);
        return new {
            useGps = location.Mode == LocationMode.Gps,
            latitude = location.Latitude,
            longitude = location.Longitude,
            timeZoneId = location.TimeZoneId,
            locationSource = source,
            country = location.CountryCode,
            countryName = GeoDisplayNames.Country(location.CountryCode, location.Country, language),
            city = location.City,
            placeId = location.PlaceId,
            region = location.Region,
            vpnWarning = source == "ip",
            qiblaReadingMode = settings.Qibla.ReadingMode.ToString(),
            qiblaFilterMode = settings.Qibla.FilterMode.ToString(),
            qiblaReadingModes = WebCatalog.LocalizedOptions(WebCatalog.QiblaReadingModes, language),
            qiblaFilterModes = WebCatalog.LocalizedOptions(WebCatalog.QiblaFilterModes, language),
            countries,
            places = places.Select(place => new {
                country = place.Country,
                countryCode = place.CountryCode,
                city = place.City,
                latitude = place.Latitude,
                longitude = place.Longitude,
                id = place.Id, region = place.Region, timeZoneId = place.TimeZoneId
            }).ToArray()
        };
    }

    /// <summary>`settings.update` for section "locations", field "value".</summary>
    public object Update(JsonElement value, string language) {
        if (value.ValueKind != JsonValueKind.Object) throw new ArgumentException("Locations update requires an object value.", "value");
        var settings = _settings.Load();
        var next = settings with {
            Location = Apply(settings.Location, value, DateTime.UtcNow),
            Qibla = settings.Qibla.With(
                readingMode: ParseEnum(CorePayload.String(value, "qiblaReadingMode"), settings.Qibla.ReadingMode, "qiblaReadingMode"),
                filterMode: ParseEnum(CorePayload.String(value, "qiblaFilterMode"), settings.Qibla.FilterMode, "qiblaFilterMode"))
        };
        _settings.Save(next);
        var snapshot = Snapshot(language);
        return new { ok = true, section = "locations", field = "value", value = value.Clone(), calculated = snapshot, projection = snapshot };
    }

    /// <summary>The single rule set for confirming a location (pure; unit-tested).</summary>
    public static LocationSettings Apply(LocationSettings current, JsonElement payload, DateTime utcNow) {
        var useGps = ReadBool(payload, "useGps") ?? current.Mode == LocationMode.Gps;
        var latitude = ReadDouble(payload, "latitude") ?? current.Latitude;
        var longitude = ReadDouble(payload, "longitude") ?? current.Longitude;
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180) {
            throw new ArgumentException("Location coordinates are out of range.", "latitude");
        }

        var coordinatesChanged = Math.Abs(latitude - current.Latitude) > CoordinateTolerance ||
                                 Math.Abs(longitude - current.Longitude) > CoordinateTolerance;
        // New coordinates without a new place name mean an unnamed point: never keep the old city label.
        var countryCode = Clean(CorePayload.String(payload, "country") ?? (coordinatesChanged ? "" : current.CountryCode));
        var country = Clean(CorePayload.String(payload, "countryName") ?? (coordinatesChanged ? "" : current.Country));
        var city = Clean(CorePayload.String(payload, "city") ?? (coordinatesChanged ? "" : current.City));
        var placeChanged = (countryCode.Length > 0 || country.Length > 0 || city.Length > 0) &&
            (!Same(countryCode, current.CountryCode) || !Same(country, current.Country) || !Same(city, current.City));
        var timeZoneId = Clean(CorePayload.String(payload, "timeZoneId"));
        var placeId = payload.TryGetProperty("placeId", out var idValue)
            ? idValue.ValueKind == JsonValueKind.Null ? (long?)null : idValue.GetInt64()
            : coordinatesChanged || placeChanged ? null : current.PlaceId;
        if (placeId is <= 0) throw new ArgumentException("Place ID must be positive.", "placeId");
        var region = Clean(CorePayload.String(payload, "region") ?? (coordinatesChanged || placeChanged ? "" : current.Region));
        // A provider resolved these names for this exact point. A small GPS move can
        // legitimately return the same town; that is not a stale manual city label.
        var addressResolved = ReadBool(payload, "addressResolved") == true && countryCode.Length > 0;

        if (!useGps && placeChanged && !coordinatesChanged && !addressResolved) {
            // A place picked from the list: its catalog coordinates and time zone are authoritative.
            var known = WebCatalog.FindPlace(countryCode, country, city);
            if (placeId is { } selectedId) known = WebCatalog.Places.FirstOrDefault(place => place.Id == selectedId);
            if (known is not null) {
                latitude = known.Latitude;
                longitude = known.Longitude;
                countryCode = known.CountryCode;
                country = known.Country;
                city = known.City;
                if (timeZoneId.Length == 0) timeZoneId = known.TimeZoneId;
            }
        } else if (coordinatesChanged && !placeChanged && placeId is null && !addressResolved) {
            countryCode = country = city = "";
        }

        // A catalog name must describe the stored coordinates; otherwise it is dropped (reverse geocoding names it).
        var named = WebCatalog.FindPlace(countryCode, country, city);
        if (placeId is { } namedId) named = WebCatalog.Places.FirstOrDefault(place => place.Id == namedId);
        if (named is not null && !addressResolved) {
            var nearest = WebCatalog.FindNearestPlace(latitude, longitude, CatalogMatchRadiusKm);
            if (nearest is null || !SamePlace(nearest, named.CountryCode, named.Country, named.City)) {
                countryCode = country = city = "";
            } else if (timeZoneId.Length == 0 && coordinatesChanged) {
                timeZoneId = named.TimeZoneId;
            }
        }

        var incomingSource = NormalizeSource(CorePayload.String(payload, "locationSource"));
        var source = useGps ? "gps"
            : incomingSource.Length > 0 ? incomingSource
            : coordinatesChanged || placeChanged || payload.TryGetProperty("useGps", out _) ? "manual"
            : current.Source;

        return current with {
            Mode = useGps ? LocationMode.Gps : LocationMode.Manual,
            Latitude = latitude,
            Longitude = longitude,
            CountryCode = countryCode,
            Country = country,
            City = city,
            PlaceId = placeId,
            Region = region,
            TimeZoneId = timeZoneId.Length > 0 ? timeZoneId : current.TimeZoneId,
            Source = source,
            LastUpdatedUtc = utcNow
        };
    }

    private static bool SamePlace(WebPlaceOption place, string? countryCode, string? country, string? city) =>
        (Same(place.CountryCode, countryCode) || Same(place.Country, country)) && Same(place.City, city);

    private static bool Same(string? left, string? right) => string.Equals(left ?? "", right ?? "", StringComparison.OrdinalIgnoreCase);

    private static string Clean(string? value) => string.IsNullOrWhiteSpace(value) ? "" : value.Trim();

    private static string NormalizeSource(string? value) => Clean(value).ToLowerInvariant() switch {
        "gps" => "gps",
        "ip" => "ip",
        "manual" => "manual",
        "" => "",
        var other => throw new ArgumentException($"Unknown location source '{other}'.", "locationSource")
    };

    private static TEnum ParseEnum<TEnum>(string? value, TEnum fallback, string field) where TEnum : struct, Enum =>
        string.IsNullOrWhiteSpace(value) ? fallback
        : Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) ? parsed
        : throw new ArgumentException($"Unknown {field} '{value}'.", field);

    private static bool? ReadBool(JsonElement payload, string name) =>
        payload.TryGetProperty(name, out var value)
            ? value.ValueKind switch {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => throw new ArgumentException($"'{name}' must be a boolean.", name)
            }
            : null;

    private static double? ReadDouble(JsonElement payload, string name) =>
        payload.TryGetProperty(name, out var value)
            ? value.ValueKind switch {
                JsonValueKind.Number => value.GetDouble(),
                JsonValueKind.Null => null,
                _ => throw new ArgumentException($"'{name}' must be a number.", name)
            }
            : null;
}
