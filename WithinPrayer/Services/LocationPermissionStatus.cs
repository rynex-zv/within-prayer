using Microsoft.Maui.ApplicationModel;

namespace WithinPrayer.Services;

/// <summary>
/// Reads whether the app may use location, without asking. On Windows, MAUI's
/// <c>Permissions.CheckStatusAsync&lt;LocationWhenInUse&gt;</c> calls <c>Geolocator.RequestAccessAsync</c>, which in the
/// packaged (MSIX) app shows Windows' location prompt even though the user never chose GPS. Windows' app-capability
/// check only reads the current state. The prompt belongs to the moment the user picks "use my location".
/// </summary>
internal static class LocationPermissionStatus {
    public static Task<PermissionStatus> CheckAsync() {
#if WINDOWS
        try {
            var access = Windows.Security.Authorization.AppCapabilityAccess.AppCapability.Create("location").CheckAccess();
            return Task.FromResult(access switch {
                Windows.Security.Authorization.AppCapabilityAccess.AppCapabilityAccessStatus.Allowed => PermissionStatus.Granted,
                Windows.Security.Authorization.AppCapabilityAccess.AppCapabilityAccessStatus.UserPromptRequired => PermissionStatus.Unknown,
                _ => PermissionStatus.Denied
            });
        } catch (Exception) {
            return Task.FromResult(PermissionStatus.Unknown);
        }
#else
#if ANDROID
        var context = global::Android.App.Application.Context;
        if (context?.CheckSelfPermission(global::Android.Manifest.Permission.AccessCoarseLocation) ==
            global::Android.Content.PM.Permission.Granted) {
            return Task.FromResult(PermissionStatus.Granted);
        }
#endif
        return MainThread.IsMainThread
            ? Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>()
            : MainThread.InvokeOnMainThreadAsync(() => Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>());
#endif
    }
}
