using Android.App;
using Android.Content;
using Microsoft.Maui.ApplicationModel;
#if PLAY_UPDATES
using Xamarin.Google.Android.Play.Core.AppUpdate;
using GmsTask = Android.Gms.Tasks.Task;
#endif

namespace WithinPrayer.Platforms.Android;

/// <summary>
/// A copy installed from a store is updated by that store, never by the APK on the website (store rules allow no
/// other way, and a website APK signed differently would not even install over it).
/// - Google Play: Play knows the newest version, and its own update screen (in-app update) installs it. Only in
///   builds with the Play library (PLAY_UPDATES; the F-Droid build has no Google code at all).
/// - Huawei AppGallery, Amazon Appstore, HONOR App Market, Galaxy Store, F-Droid: they cannot be asked without their
///   own SDK, so the page says where updates come from and opens the app's page in that store.
/// A copy from anywhere else reports "none" and the page keeps offering the website APK.
/// </summary>
internal static class PlayStoreUpdates {
    private const string PlayStorePackage = "com.android.vending";
#if PLAY_UPDATES
    // Play Core constants (com.google.android.play.core.install.model): UpdateAvailability and AppUpdateType.
    private const int UpdateAvailable = 2;
    private const int DeveloperTriggeredUpdateInProgress = 3;
    private const int ImmediateUpdate = 1;
#endif

    /// <summary>A store other than Play: the installer package names that mean it, and how to open the app's page there.</summary>
    private sealed record Store(string Source, string[] Installers, Func<string, string[]> AppUris, Func<string, string> WebPage);

    private static readonly Store[] OtherStores = [
        new("appgallery", ["com.huawei.appmarket"],
            id => [$"appmarket://details?id={id}", $"market://details?id={id}"],
            id => "https://appgallery.huawei.com/"),
        new("amazon", ["com.amazon.venezia"],
            id => [$"amzn://apps/android?p={id}"],
            id => $"https://www.amazon.com/gp/mas/dl/android?p={id}"),
        new("honor", ["com.hihonor.appmarket"],
            id => [$"market://details?id={id}"],
            id => "https://www.honor.com/global/"),
        new("galaxy", ["com.sec.android.app.samsungapps"],
            id => [$"samsungapps://ProductDetail/{id}"],
            id => $"https://galaxystore.samsung.com/detail/{id}"),
        // The F-Droid app itself and the common F-Droid clients.
        new("fdroid", ["org.fdroid.fdroid", "org.fdroid.basic", "com.looker.droidify", "com.machiav3lli.fdroid"],
            id => [$"market://details?id={id}"],
            id => $"https://f-droid.org/packages/{id}/"),
    ];

    public static bool InstalledFromPlay() => Installer() == PlayStorePackage;

    private static Store? InstalledFromOtherStore() {
        var installer = Installer();
        return installer is null ? null : OtherStores.FirstOrDefault(store => store.Installers.Contains(installer));
    }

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
        var other = InstalledFromOtherStore();
        if (other is not null) return new { source = other.Source, installedVersionCode = InstalledVersionCode() };
        if (!InstalledFromPlay()) return new { source = "none" };
        var installedVersionCode = InstalledVersionCode();
#if PLAY_UPDATES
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
#else
        await Task.CompletedTask.ConfigureAwait(false);
        return new { source = "play", checkedOk = false, available = false, installedVersionCode };
#endif
    }

    /// <summary>Shows Play's own update screen when Play offers one; otherwise opens the app's page in its store.</summary>
    public static async Task<object> OpenAsync() {
        var other = InstalledFromOtherStore();
        if (other is not null) {
            await MainThread.InvokeOnMainThreadAsync(() => OpenStorePage(other)).ConfigureAwait(false);
            return new { opened = other.Source + "Page" };
        }
#if PLAY_UPDATES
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
#endif
        await MainThread.InvokeOnMainThreadAsync(OpenPlayPage).ConfigureAwait(false);
        return new { opened = "playPage" };
    }

    private static void OpenStorePage(Store store) {
        var context = (Context?)Platform.CurrentActivity ?? Platform.AppContext;
        var packageName = context.PackageName!;
        // The store that installed this copy opens the page itself (for F-Droid: whichever F-Droid client it was).
        var storePackage = Installer() ?? store.Installers[0];
        foreach (var uri in store.AppUris(packageName)) {
            var page = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(uri));
            page.SetPackage(storePackage);
            page.AddFlags(ActivityFlags.NewTask);
            try {
                context.StartActivity(page);
                return;
            } catch (ActivityNotFoundException) {
            }
        }
        var web = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(store.WebPage(packageName)));
        web.AddFlags(ActivityFlags.NewTask);
        context.StartActivity(web);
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

#if PLAY_UPDATES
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
#endif
}
