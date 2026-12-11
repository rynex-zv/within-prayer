using Microsoft.Maui.ApplicationModel;

namespace WithinPrayer.Services;

/// <summary>
/// The location permission the app asks for. On Android precise location (ACCESS_FINE_LOCATION, with approximate as
/// Android requires): an approximate fix can be kilometres off, which shows in the Qibla. When the user picks
/// "Approximate" in Android's prompt the app still works with that (see <see cref="LocationPermissionStatus"/>), and
/// asking again offers the upgrade to precise. Elsewhere it is MAUI's own.
/// </summary>
#if ANDROID
public sealed class AppLocationPermission : Permissions.BasePlatformPermission {
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
        [(global::Android.Manifest.Permission.AccessFineLocation, true), (global::Android.Manifest.Permission.AccessCoarseLocation, true)];

    /// <summary>Whether the user allowed precise location (not only approximate).</summary>
    public static bool IsPreciseGranted() =>
        global::Android.App.Application.Context?.CheckSelfPermission(global::Android.Manifest.Permission.AccessFineLocation) ==
        global::Android.Content.PM.Permission.Granted;
}
#else
public sealed class AppLocationPermission : Permissions.LocationWhenInUse {
}
#endif
