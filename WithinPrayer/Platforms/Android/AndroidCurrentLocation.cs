using Android.Content;
using Android.Locations;
using Android.OS;

namespace WithinPrayer.Platforms.Android;

/// <summary>
/// A fresh location from Android's own location service, for when only approximate access is granted: MAUI's location
/// API asks for precise access in that case. Uses the fused or network provider, both of which work with approximate
/// access. Android 11+ only; returns null when no fix arrives in time.
/// </summary>
internal static class AndroidCurrentLocation {
    public static async Task<global::Android.Locations.Location?> GetAsync(Context context, TimeSpan timeout, CancellationToken cancellationToken) {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30)) return null;
        if (context.GetSystemService(Context.LocationService) is not LocationManager manager) return null;
        var provider = PickProvider(manager);
        if (provider == null || context.MainExecutor is not { } executor) return null;

        var result = new TaskCompletionSource<global::Android.Locations.Location?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var signal = new CancellationSignal();
        using var timer = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timer.Token, cancellationToken);
        using var registration = linked.Token.Register(() => {
            signal.Cancel();
            result.TrySetResult(null);
        });
        try {
            manager.GetCurrentLocation(provider, signal, executor, new Callback(result));
        } catch (Java.Lang.SecurityException) {
            return null;
        } catch (Java.Lang.IllegalArgumentException) {
            return null;
        }
        return await result.Task.ConfigureAwait(false);
    }

    private static string? PickProvider(LocationManager manager) {
        if (OperatingSystem.IsAndroidVersionAtLeast(31)
            && manager.HasProvider(LocationManager.FusedProvider)
            && manager.IsProviderEnabled(LocationManager.FusedProvider)) {
            return LocationManager.FusedProvider;
        }
        return manager.IsProviderEnabled(LocationManager.NetworkProvider) ? LocationManager.NetworkProvider : null;
    }

    private sealed class Callback(TaskCompletionSource<global::Android.Locations.Location?> result) : Java.Lang.Object, Java.Util.Functions.IConsumer {
        public void Accept(Java.Lang.Object? location) => result.TrySetResult(location as global::Android.Locations.Location);
    }
}
