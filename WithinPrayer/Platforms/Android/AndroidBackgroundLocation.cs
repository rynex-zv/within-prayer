#if ANDROID
using Android.Content;
using Android.Content.PM;
using Android.Locations;
using Android.Util;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using WithinPrayer.Services;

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
            var zone = CoordinateTimeZone.For(latest.Latitude, latest.Longitude, TimeZoneInfo.Local.Id) ?? current.TimeZoneId;
            var near = moved[0] < 20_000; // still the same place: keep its names when the lookup fails
            var movedTo = updated with {
                Location = new LocationSettings {
                    Mode = LocationMode.Gps,
                    Latitude = latest.Latitude,
                    Longitude = latest.Longitude,
                    City = city ?? (near ? current.City : ""),
                    Country = country ?? (near ? current.Country : ""),
                    // Far away the old country is wrong (its calculation method too): the zone tells the new one.
                    CountryCode = code ?? (near ? current.CountryCode : TimeZoneCountry.Of(zone) ?? ""),
                    TimeZoneId = zone,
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

    // The same lookups as the open app, in the same order: Rynex's catalogue, then Photon and Nominatim.
    private static readonly Lazy<GeoService> Lookups = new(() => {
        static HttpClient Client(Uri baseAddress) {
            var client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("WithinPrayer/1.0 (contact: info@rynex.nl)");
            return client;
        }
        return new GeoService(
            [
                new RynexGeoProvider(Client(RynexGeoProvider.BaseAddress)),
                new PhotonGeoProvider(Client(new Uri("https://photon.komoot.io/"))),
                new NominatimGeoProvider(Client(new Uri("https://nominatim.openstreetmap.org/")))
            ],
            Path.Combine(AutomationRuntime.DataRoot, "geo_cache_background.json"),
            NetworkUsable);
    });

    /// <summary>Whether Android lets this app use the network right now. It has no default network while it is blocked
    /// (battery saver, or an app in the background on Android 15 and later).</summary>
    private static bool NetworkUsable() {
        try {
            var connectivity = global::Android.App.Application.Context.GetSystemService(Context.ConnectivityService) as global::Android.Net.ConnectivityManager;
            return connectivity?.ActiveNetwork != null;
        } catch (Exception) {
            return true;
        }
    }

    /// <summary>A job woken in the background gets network access a moment after it starts: wait for it, up to a limit.
    /// With battery saver on, Android gives a closed app no network at all, so there is nothing to wait for.</summary>
    private static async Task<bool> WaitForNetworkAsync(TimeSpan limit) {
        if (NetworkUsable()) return true;
        try {
            var power = global::Android.App.Application.Context.GetSystemService(Context.PowerService) as global::Android.OS.PowerManager;
            if (power?.IsPowerSaveMode == true) return false;
        } catch (Exception) {
            // unknown: wait as usual
        }
        var until = DateTime.UtcNow + limit;
        while (!NetworkUsable()) {
            if (DateTime.UtcNow >= until) return false;
            await Task.Delay(250).ConfigureAwait(false);
        }
        return true;
    }

    /// <summary>The place name and country: the online lookups first, Android's own geocoder when they all fail.</summary>
    private static async Task<(string? City, string? Country, string? Code)> PlaceAsync(Context context, double latitude, double longitude) {
        try {
            var waited = DateTime.UtcNow;
            var online = await WaitForNetworkAsync(TimeSpan.FromSeconds(6)).ConfigureAwait(false);
            Log.Info(LogTag, online
                ? $"Network for the app after {(DateTime.UtcNow - waited).TotalMilliseconds:0} ms"
                : "No network for the app (battery saver or background limits); saved lookups or the geocoder");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            if (await Lookups.Value.ReverseAsync(latitude, longitude, timeout.Token).ConfigureAwait(false) is { } found) {
                return (NullIfBlank(found.City), NullIfBlank(found.Country), NullIfBlank(found.CountryCode));
            }
        } catch (Exception) {
            // offline or every service failed: Android's geocoder below
        }
        return await Task.Run<(string?, string?, string?)>(() => {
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
        }).ConfigureAwait(false);
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
#endif
