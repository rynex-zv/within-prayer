using Microsoft.Maui.ApplicationModel;

namespace WithinPrayer.Services;

/// <summary>
/// The location permission the app asks for. On Android only approximate location (ACCESS_COARSE_LOCATION): prayer
/// times and the Qibla need no more (2-3 km moves the times by seconds), and the app does not hold precise location.
/// MAUI's <see cref="Permissions.LocationWhenInUse"/> requires precise location to be declared on Android, so it is not
/// used there. Elsewhere it is MAUI's own.
/// </summary>
#if ANDROID
public sealed class AppLocationPermission : Permissions.BasePlatformPermission {
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
        [(global::Android.Manifest.Permission.AccessCoarseLocation, true)];
}
#else
public sealed class AppLocationPermission : Permissions.LocationWhenInUse {
}
#endif
