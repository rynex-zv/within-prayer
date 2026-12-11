using WithinPrayer.Core.Services;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices.Sensors;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Services;

public sealed class LocationProvider : ILocationProvider {
    private readonly GeoService _geoService;
    private readonly IAppLogger _logger;

    public LocationProvider(GeoService geoService, IAppLogger logger) {
        _geoService = geoService;
        _logger = logger;
    }

    public async Task<LocationSettings> GetLocationAsync(LocationSettings current, CancellationToken cancellationToken) {
        return current.Mode == LocationMode.Gps
            ? await GetFromGpsAsync(current, cancellationToken).ConfigureAwait(false)
            : await GetFromManualAsync(current, cancellationToken).ConfigureAwait(false);
    }

    private async Task<LocationSettings> GetFromGpsAsync(LocationSettings current, CancellationToken cancellationToken) {
        try {
            var status = await CheckLocationPermissionAsync().ConfigureAwait(false);
            if (status != PermissionStatus.Granted) {
                return current;
            }

            var location = await ReadLocationAsync(cancellationToken).ConfigureAwait(false);
            if (location == null) {
                return current;
            }
            // When the fix was taken, not when it was read: a cached fix can be hours old, and the widgets' background
            // update only takes a fix newer than this time.
            var fixUtc = location.Timestamp == default ? DateTime.UtcNow : location.Timestamp.UtcDateTime;

            var reverse = await _geoService.ReverseAsync(location.Latitude, location.Longitude, cancellationToken)
                .ConfigureAwait(false);
            var city = reverse?.City ?? LocalizationManager.Translate("UnknownCity");
            var country = reverse?.Country ?? LocalizationManager.Translate("UnknownCountry");
            // The place's own zone (Core rule); at a border the phone's, since the phone is there.
            var zone = CoordinateTimeZone.For(location.Latitude, location.Longitude, TimeZoneInfo.Local.Id) ?? TimeZoneInfo.Local.Id;
            return new LocationSettings {
                Mode = LocationMode.Gps,
                Latitude = location.Latitude,
                Longitude = location.Longitude,
                City = city,
                Country = country,
                // Without a place name the zone still tells the country (Auto calculation needs one).
                CountryCode = reverse?.CountryCode ?? TimeZoneCountry.Of(zone) ?? "",
                TimeZoneId = zone,
                LastUpdatedUtc = fixUtc,
                Source = "gps"
            };
        } catch (Exception ex) {
            _logger.LogException(ex, "LocationProvider.GetFromGpsAsync");
            return current;
        }
    }

    private async Task<LocationSettings> GetFromManualAsync(LocationSettings current, CancellationToken cancellationToken) {
        try {
            if (current.Latitude != 0 && current.Longitude != 0) {
                return current;
            }

            if (!string.IsNullOrWhiteSpace(current.City) && !string.IsNullOrWhiteSpace(current.Country)) {
                var result = await _geoService.ForwardAsync($"{current.City}, {current.Country}", cancellationToken)
                    .ConfigureAwait(false);
                if (result != null) {
                    return new LocationSettings {
                        Mode = LocationMode.Manual,
                        City = current.City,
                        Country = current.Country,
                        CountryCode = current.CountryCode,
                        Latitude = result.Latitude,
                        Longitude = result.Longitude,
                        TimeZoneId = CoordinateTimeZone.For(result.Latitude, result.Longitude) ?? TimeZoneInfo.Local.Id,
                        LastUpdatedUtc = DateTime.UtcNow,
                        Source = string.IsNullOrWhiteSpace(current.Source) ? "manual" : current.Source
                    };
                }
            }

            return current;
        } catch (Exception ex) {
            _logger.LogException(ex, "LocationProvider.GetFromManualAsync");
            return current;
        }
    }

    private static Task<Location?> ReadLocationAsync(CancellationToken cancellationToken) {
#if ANDROID
        // Precise access: an accurate fix (the Qibla shows a few kilometres). Approximate only: MAUI's location API would
        // ask for precise again, so Android's own location service is read.
        return AppLocationPermission.IsPreciseGranted()
            ? ReadPreciseLocationAsync(global::Android.App.Application.Context, cancellationToken)
            : ReadApproximateLocationAsync(global::Android.App.Application.Context, cancellationToken);
#else
        var request = new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(10));
        return MainThread.IsMainThread
            ? Geolocation.GetLocationAsync(request, cancellationToken)
            : MainThread.InvokeOnMainThreadAsync(() => Geolocation.GetLocationAsync(request, cancellationToken));
#endif
    }

#if ANDROID
    /// <summary>Precise access: the phone's own fix when it is fresh and accurate, otherwise an accurate fix of our own;
    /// the approximate path when none arrives.</summary>
    private static async Task<Location?> ReadPreciseLocationAsync(global::Android.Content.Context context, CancellationToken cancellationToken) {
        var known = Platforms.Android.AndroidBackgroundLocation.GetLastKnownLocation(context);
        if (known != null
            && DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(known.Time) < TimeSpan.FromMinutes(2)
            && known.HasAccuracy && known.Accuracy <= 100) {
            return new Location(known.Latitude, known.Longitude, DateTimeOffset.FromUnixTimeMilliseconds(known.Time));
        }
        try {
            var request = new GeolocationRequest(GeolocationAccuracy.High, TimeSpan.FromSeconds(10));
            var fix = await (MainThread.IsMainThread
                ? Geolocation.GetLocationAsync(request, cancellationToken)
                : MainThread.InvokeOnMainThreadAsync(() => Geolocation.GetLocationAsync(request, cancellationToken))).ConfigureAwait(false);
            if (fix != null) return fix;
        } catch (Exception exception) when (exception is not OperationCanceledException) {
            // no fix: the approximate path below
        }
        return await ReadApproximateLocationAsync(context, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The fix Android already has when it is recent (no wait for the user); otherwise a fresh approximate fix,
    /// and the newest fix any app left behind when none arrives.</summary>
    private static async Task<Location?> ReadApproximateLocationAsync(global::Android.Content.Context context, CancellationToken cancellationToken) {
        var known = Platforms.Android.AndroidBackgroundLocation.GetLastKnownLocation(context);
        if (known != null
            && DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(known.Time) < TimeSpan.FromMinutes(5)
            && (!known.HasAccuracy || known.Accuracy <= 3000)) {
            return new Location(known.Latitude, known.Longitude, DateTimeOffset.FromUnixTimeMilliseconds(known.Time));
        }
        var fix = await Platforms.Android.AndroidCurrentLocation.GetAsync(context, TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false)
            ?? known;
        return fix is null ? null : new Location(fix.Latitude, fix.Longitude, DateTimeOffset.FromUnixTimeMilliseconds(fix.Time));
    }
#endif

    private static Task<PermissionStatus> CheckLocationPermissionAsync() => LocationPermissionStatus.CheckAsync();
}
