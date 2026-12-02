using GeoTimeZone;
using PrayAdFree.Core.Models;

namespace PrayAdFree.Core.Services;

/// <summary>
/// The time zone of a place comes from its coordinates (time-zone boundary data), never from the device. Prayer
/// times are wall-clock times at the location: with the device zone, a location reported through a VPN (New York
/// for a user in Europe) showed New York's prayers on the European clock (Fajr "11:39"). Applied whenever settings
/// are loaded or saved, on every platform, so already-saved locations are corrected too.
/// </summary>
public static class CoordinateTimeZone {
    public static string? For(double latitude, double longitude) {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) ||
            Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180 ||
            (Math.Abs(latitude) < 0.000001 && Math.Abs(longitude) < 0.000001)) {
            return null; // no location yet
        }
        try {
            var id = TimeZoneLookup.GetTimeZone(latitude, longitude).Result;
            return LocationClock.IsKnown(id) ? id : null;
        } catch (Exception exception) when (exception is ArgumentException or InvalidOperationException) {
            return null;
        }
    }

    public static AppSettings Normalize(AppSettings settings) {
        // A selected catalogue place carries its own IANA ID. Preserve it across load/save and API outages.
        if (settings.Location.PlaceId is > 0 && LocationService.SourceOf(settings.Location) == "manual" && LocationClock.IsKnown(settings.Location.TimeZoneId)) return settings;
        var zone = For(settings.Location.Latitude, settings.Location.Longitude);
        return zone is null || string.Equals(zone, settings.Location.TimeZoneId, StringComparison.Ordinal)
            ? settings
            : settings with { Location = settings.Location with { TimeZoneId = zone } };
    }
}
