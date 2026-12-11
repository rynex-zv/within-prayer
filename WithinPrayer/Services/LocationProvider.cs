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
            return new LocationSettings {
                Mode = LocationMode.Gps,
                Latitude = location.Latitude,
                Longitude = location.Longitude,
                City = city,
                Country = country,
                CountryCode = reverse?.CountryCode ?? "",
                // The place's own zone (Core rule); at a border the phone's, since the phone is there.
                TimeZoneId = CoordinateTimeZone.For(location.Latitude, location.Longitude, TimeZoneInfo.Local.Id) ?? TimeZoneInfo.Local.Id,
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
        var context = global::Android.App.Application.Context;
        if (context.CheckSelfPermission(global::Android.Manifest.Permission.AccessFineLocation) !=
            global::Android.Content.PM.Permission.Granted) {
            // Approximate access only: MAUI's location API would ask for precise access again.
            return ReadApproximateLocationAsync(context, cancellationToken);
        }
#endif
        var request = new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(10));
        return MainThread.IsMainThread
            ? Geolocation.GetLocationAsync(request, cancellationToken)
            : MainThread.InvokeOnMainThreadAsync(() => Geolocation.GetLocationAsync(request, cancellationToken));
    }

#if ANDROID
    /// <summary>A fresh approximate fix from Android (11+); the newest fix any app left behind when none arrives.</summary>
    private static async Task<Location?> ReadApproximateLocationAsync(global::Android.Content.Context context, CancellationToken cancellationToken) {
        var fix = await Platforms.Android.AndroidCurrentLocation.GetAsync(context, TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false)
            ?? Platforms.Android.AndroidBackgroundLocation.GetLastKnownLocation(context);
        return fix is null ? null : new Location(fix.Latitude, fix.Longitude, DateTimeOffset.FromUnixTimeMilliseconds(fix.Time));
    }
#endif

    private static Task<PermissionStatus> CheckLocationPermissionAsync() => LocationPermissionStatus.CheckAsync();
}
