using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// The time zone of a place comes from its coordinates (time-zone boundary data), never from the device. Prayer
/// times are wall-clock times at the location: with the device zone, a location reported through a VPN (New York
/// for a user in Europe) showed New York's prayers on the European clock (Fajr "11:39"). Applied whenever settings
/// are loaded or saved, on every platform, so already-saved locations are corrected too. The borders come from the
/// bundled light map (<see cref="TimeZoneMap"/>); the last answer is kept, since settings load many times.
/// Near a border the map can be on the wrong side (rarely, within a few km). A GPS fix is where the phone is, so
/// there the phone's own zone decides, as long as its clock is one of the clocks around the point.
/// </summary>
public static class CoordinateTimeZone {
    /// <summary>How far around a point another clock makes it "near a border".</summary>
    public const double BorderRadiusKm = 10;

    private static (double Latitude, double Longitude, string? Phone, string? Zone)? _last;

    /// <param name="phoneZone">The phone's own zone, for a GPS fix only (the phone is physically there).</param>
    public static string? For(double latitude, double longitude, string? phoneZone = null) {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) ||
            Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180 ||
            (Math.Abs(latitude) < 0.000001 && Math.Abs(longitude) < 0.000001)) {
            return null; // no location yet
        }
        if (_last is { } last && last.Latitude == latitude && last.Longitude == longitude && last.Phone == phoneZone) return last.Zone;
        var zone = Known(TimeZoneMap.Lookup(latitude, longitude));
        if (LocationClock.IsKnown(phoneZone) && !string.Equals(zone, phoneZone, StringComparison.Ordinal) &&
            ClocksAround(latitude, longitude, zone).Any(clock => LocationClock.SameClock(clock, phoneZone!))) {
            zone = phoneZone;
        }
        _last = (latitude, longitude, phoneZone, zone);
        return zone;
    }

    /// <summary>The zones within <see cref="BorderRadiusKm"/>, only when one of them shows another clock.</summary>
    private static IEnumerable<string> ClocksAround(double latitude, double longitude, string? center) {
        var around = new List<string>();
        if (center != null) around.Add(center);
        for (var step = 0; step < 16; step++) {
            var angle = step * Math.PI / 8;
            var lat = Math.Clamp(latitude + BorderRadiusKm / 111.32 * Math.Cos(angle), -89.9999, 89.9999);
            var lon = longitude + BorderRadiusKm / (111.32 * Math.Max(0.01, Math.Cos(latitude * Math.PI / 180))) * Math.Sin(angle);
            if (lon > 180) lon -= 360;
            if (lon < -180) lon += 360;
            if (Known(TimeZoneMap.Lookup(lat, lon)) is { } zone && !around.Contains(zone)) around.Add(zone);
        }
        return around.Count > 1 && around.Skip(1).Any(zone => !LocationClock.SameClock(zone, around[0])) ? around : [];
    }

    private static string? Known(string? id) => LocationClock.IsKnown(id) ? id : null;

    public static AppSettings Normalize(AppSettings settings) {
        // A selected catalogue place carries its own IANA ID. Preserve it across load/save and API outages.
        if (settings.Location.PlaceId is > 0 && LocationService.SourceOf(settings.Location) == "manual" && LocationClock.IsKnown(settings.Location.TimeZoneId)) return settings;
        // A GPS location keeps the zone saved with the fix (the phone's) where that is right at a border.
        var phoneZone = LocationService.SourceOf(settings.Location) == "gps" ? settings.Location.TimeZoneId : null;
        var zone = For(settings.Location.Latitude, settings.Location.Longitude, phoneZone);
        return zone is null || string.Equals(zone, settings.Location.TimeZoneId, StringComparison.Ordinal)
            ? settings
            : settings with { Location = settings.Location with { TimeZoneId = zone } };
    }
}
