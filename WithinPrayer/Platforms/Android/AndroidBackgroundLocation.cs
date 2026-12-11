#if ANDROID
using Android.Content;
using Android.Content.PM;
using Android.Locations;
using Android.Util;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Platforms.Android;

/// <summary>
/// Keeps the GPS location current while the app is closed, so widgets (prayer times, the Qibla dial with its sun, moon
/// and shadow) follow the user without opening the app. Reads the location Android already has (no GPS fix of our
/// own, no battery cost); while the app is in the background Android only gives it with "Allow all the time".
/// When the user moved, the new place is saved and the adhan alarms are rescheduled for it.
/// </summary>
internal static class AndroidBackgroundLocation {
    private const string LogTag = "PrayWidgets";
    private const float MeaningfulMovementMeters = 500;

    public static bool HasPermission(Context context) =>
        Granted(context, global::Android.Manifest.Permission.AccessCoarseLocation) &&
        (!OperatingSystem.IsAndroidVersionAtLeast(29) || Granted(context, global::Android.Manifest.Permission.AccessBackgroundLocation));

    /// <summary>
    /// True when the saved location changed. Asks Android for a fresh position after a boot or a clock change and
    /// at most every 20 minutes otherwise (right after a boot Android often knows no position, or still the old one);
    /// the newest of that and the last known position is used.
    /// </summary>
    public static async Task<bool> RefreshAsync(Context context, string reason = "") {
        try {
            var service = AndroidWidgetEnvironment.CreateSettingsService();
            var settings = service.Load();
            if (settings.Location.Mode != LocationMode.Gps || !Granted(context, global::Android.Manifest.Permission.AccessCoarseLocation)) return false;
            global::Android.Locations.Location? latest = null;
            if (AndroidTravelAlarms.WantsFreshFix(context, reason)) {
                latest = await AndroidCurrentLocation.GetAsync(context, TimeSpan.FromSeconds(8), CancellationToken.None).ConfigureAwait(false);
            }
            var known = GetLastKnownLocation(context);
            if (latest == null || (known != null && known.Time > latest.Time)) latest = known;
            if (latest == null) return false;

            var current = settings.Location;
            var seenUtc = DateTimeOffset.FromUnixTimeMilliseconds(latest.Time).UtcDateTime;
            if (current.LastUpdatedUtc is { } saved && seenUtc <= saved) return false;
            var moved = new float[1];
            global::Android.Locations.Location.DistanceBetween(current.Latitude, current.Longitude, latest.Latitude, latest.Longitude, moved);
            if (current.Latitude != 0 && current.Longitude != 0 && moved[0] < MeaningfulMovementMeters) return false;

            var (city, country, code) = await PlaceAsync(context, latest.Latitude, latest.Longitude).ConfigureAwait(false);
            var updated = service.Load(); // re-read: the app may have saved meanwhile
            if (updated.Location.Mode != LocationMode.Gps) return false;
            var movedTo = updated with {
                Location = new LocationSettings {
                    Mode = LocationMode.Gps,
                    Latitude = latest.Latitude,
                    Longitude = latest.Longitude,
                    City = city ?? (moved[0] < 20_000 ? current.City : ""),
                    Country = country ?? current.Country,
                    CountryCode = code ?? current.CountryCode,
                    TimeZoneId = CoordinateTimeZone.For(latest.Latitude, latest.Longitude, TimeZoneInfo.Local.Id) ?? current.TimeZoneId,
                    LastUpdatedUtc = seenUtc,
                    Source = "gps"
                }
            };
            service.Save(movedTo);
            Log.Info(LogTag, $"Background location applied: moved {moved[0]:F0} m");
            await BootNotificationRescheduler.RescheduleAsync(context).ConfigureAwait(false);
            // A prayer that had not rung at the old place but has begun here: one silent notice, never a late adhan.
            AndroidTravelAlarms.NotifyIfMissed(context, service.Load(), updated, null);
            return true;
        } catch (Exception exception) {
            Log.Warn(LogTag, $"Background location skipped: {exception.Message}");
            return false;
        }
    }

    private static bool Granted(Context context, string permission) =>
        context.CheckSelfPermission(permission) == Permission.Granted;

    internal static global::Android.Locations.Location? GetLastKnownLocation(Context context) {
        if (context.GetSystemService(Context.LocationService) is not LocationManager manager) return null;

        return (manager.GetProviders(true) ?? [])
            .Select(provider => { try { return manager.GetLastKnownLocation(provider); } catch (Java.Lang.SecurityException) { return null; } })
            .Where(location => location != null)
            .OrderByDescending(location => location!.Time)
            .FirstOrDefault();
    }

    private static Task<(string? City, string? Country, string? Code)> PlaceAsync(Context context, double latitude, double longitude) =>
        Task.Run<(string?, string?, string?)>(() => {
            try {
                if (!Geocoder.IsPresent) return (null, null, null);
#pragma warning disable CA1422 // the blocking lookup is fine here: this runs on a background thread
                var address = new Geocoder(context).GetFromLocation(latitude, longitude, 1)?.FirstOrDefault();
#pragma warning restore CA1422
                if (address == null) return (null, null, null);
                var city = new[] { address.Locality, address.SubAdminArea, address.AdminArea }.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                return (city, address.CountryName, address.CountryCode);
            } catch (Exception) {
                return (null, null, null);
            }
        });
}
#endif
