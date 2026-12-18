using Android.App;
using Android.Content;
using Microsoft.Maui.ApplicationModel;
using Xamarin.Google.Android.Play.Core.AppUpdate;
using GmsTask = Android.Gms.Tasks.Task;

namespace WithinPrayer.Platforms.Android;

/// <summary>
/// Updates for a copy installed from Google Play go through Play, not the APK on the website: Play knows the
/// newest version, and its own update screen (in-app update) installs it. A copy from anywhere else reports
/// "none" and the page keeps offering the website APK. A copy from Huawei AppGallery reports "appgallery": AppGallery
/// updates it (its rules allow no other way), so the page only opens the app's AppGallery page.
/// </summary>
internal static class PlayStoreUpdates {
    private const string PlayStorePackage = "com.android.vending";
    private const string AppGalleryPackage = "com.huawei.appmarket";
    // Play Core constants (com.google.android.play.core.install.model): UpdateAvailability and AppUpdateType.
    private const int UpdateAvailable = 2;
    private const int DeveloperTriggeredUpdateInProgress = 3;
    private const int ImmediateUpdate = 1;

    public static bool InstalledFromPlay() => Installer() == PlayStorePackage;

    public static bool InstalledFromAppGallery() => Installer() == AppGalleryPackage;

    private static string? Installer() {
        try {
            var context = Platform.AppContext;
            var packageName = context.PackageName!;
            var manager = context.PackageManager!;
            var installer = OperatingSystem.IsAndroidVersionAtLeast(30)
                ? manager.GetInstallSourceInfo(packageName).InstallingPackageName
#pragma warning disable CA1422, CS0618 // the only way before Android 11
                : manager.GetInstallerPackageName(packageName);
#pragma warning restore CA1422, CS0618
            return installer;
        } catch (Exception) {
            return null;
        }
    }

    public static async Task<object> StatusAsync() {
        if (InstalledFromAppGallery()) return new { source = "appgallery", installedVersionCode = InstalledVersionCode() };
        if (!InstalledFromPlay()) return new { source = "none" };
        var installedVersionCode = InstalledVersionCode();
        try {
            var info = await Await<AppUpdateInfo>(AppUpdateManagerFactory.Create(Platform.AppContext).GetAppUpdateInfo()).ConfigureAwait(false);
            var availability = info.UpdateAvailability();
            return new {
                source = "play",
                checkedOk = true,
                available = availability == UpdateAvailable || availability == DeveloperTriggeredUpdateInProgress,
                installedVersionCode,
                availableVersionCode = info.AvailableVersionCode(),
                inAppUpdate = info.IsUpdateTypeAllowed(ImmediateUpdate)
            };
        } catch (Exception error) {
            // Play could not be asked (offline, Play signed out). The Play page can still be opened.
            return new { source = "play", checkedOk = false, available = false, installedVersionCode, error = error.Message };
        }
    }

    /// <summary>Shows Play's own update screen when Play offers one; otherwise opens the app's Play page.</summary>
    public static async Task<object> OpenAsync() {
        if (InstalledFromAppGallery()) {
            await MainThread.InvokeOnMainThreadAsync(OpenAppGalleryPage).ConfigureAwait(false);
            return new { opened = "appGalleryPage" };
        }
        var activity = Platform.CurrentActivity;
        if (activity is not null && InstalledFromPlay()) {
            try {
                var manager = AppUpdateManagerFactory.Create(activity);
                var info = await Await<AppUpdateInfo>(manager.GetAppUpdateInfo()).ConfigureAwait(false);
                var availability = info.UpdateAvailability();
                if ((availability == UpdateAvailable || availability == DeveloperTriggeredUpdateInProgress) &&
                    info.IsUpdateTypeAllowed(ImmediateUpdate)) {
                    var started = await MainThread.InvokeOnMainThreadAsync(() =>
                        manager.StartUpdateFlow(info, activity, AppUpdateOptions.DefaultOptions(ImmediateUpdate))).ConfigureAwait(false);
                    if (started is not null) return new { opened = "inAppUpdate" };
                }
            } catch (Exception) {
                // Fall through to the Play page.
            }
        }
        await MainThread.InvokeOnMainThreadAsync(OpenPlayPage).ConfigureAwait(false);
        return new { opened = "playPage" };
    }

    private static void OpenPlayPage() {
        var context = (Context?)Platform.CurrentActivity ?? Platform.AppContext;
        var packageName = context.PackageName!;
        var market = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse($"market://details?id={packageName}"));
        market.SetPackage(PlayStorePackage);
        market.AddFlags(ActivityFlags.NewTask);
        try {
            context.StartActivity(market);
        } catch (ActivityNotFoundException) {
            var web = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse($"https://play.google.com/store/apps/details?id={packageName}"));
            web.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(web);
        }
    }

    private static void OpenAppGalleryPage() {
        var context = (Context?)Platform.CurrentActivity ?? Platform.AppContext;
        var packageName = context.PackageName!;
        foreach (var uri in new[] { $"appmarket://details?id={packageName}", $"market://details?id={packageName}" }) {
            var store = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(uri));
            store.SetPackage(AppGalleryPackage);
            store.AddFlags(ActivityFlags.NewTask);
            try {
                context.StartActivity(store);
                return;
            } catch (ActivityNotFoundException) {
            }
        }
        var web = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse("https://appgallery.huawei.com/"));
        web.AddFlags(ActivityFlags.NewTask);
        context.StartActivity(web);
    }

    private static long InstalledVersionCode() {
        try {
            var context = Platform.AppContext;
            var info = context.PackageManager!.GetPackageInfo(context.PackageName!, 0)!;
            return OperatingSystem.IsAndroidVersionAtLeast(28) ? info.LongVersionCode :
#pragma warning disable CA1422, CS0618
                info.VersionCode;
#pragma warning restore CA1422, CS0618
        } catch (Exception) {
            return 0;
        }
    }

    private static Task<T> Await<T>(GmsTask task) where T : Java.Lang.Object {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        task.AddOnCompleteListener(new CompleteListener(done => {
            if (done.IsSuccessful && done.Result is T result) completion.TrySetResult(result);
            else completion.TrySetException(new InvalidOperationException(done.Exception?.Message ?? "Google Play did not answer."));
        }));
        return completion.Task;
    }

    private sealed class CompleteListener(Action<GmsTask> onComplete) : Java.Lang.Object, global::Android.Gms.Tasks.IOnCompleteListener {
        public void OnComplete(GmsTask task) => onComplete(task);
    }
}
