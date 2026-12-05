namespace Pray_Ad_Free.Services;

/// <summary>
/// Cold-start marks in logcat (tag "PrayStartup"): milliseconds since Android started the process. Cheap enough to
/// keep, so every startup change can be measured on the phone with: adb logcat -s PrayStartup
/// </summary>
public static class StartupTiming {
    public static void Mark(string step) {
#if ANDROID
        if (!OperatingSystem.IsAndroidVersionAtLeast(24)) return;
        var ms = Android.OS.SystemClock.ElapsedRealtime() - Android.OS.Process.StartElapsedRealtime;
        Android.Util.Log.Info("PrayStartup", $"{ms,5} ms  {step}");
#endif
    }
}
