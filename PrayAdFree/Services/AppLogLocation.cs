namespace Pray_Ad_Free.Services;

/// <summary>
/// Where the native logs go. Development builds keep the Desktop folder the acceptance runbooks read
/// (`Desktop/PrayAdFreeLogs`); release builds on Windows write to the app's own LocalAppData folder, so users
/// never get a log folder on their Desktop. Android/iOS always use the app data directory.
/// </summary>
internal static class AppLogLocation {
    public static string WindowsRoot() {
#if DEBUG
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "PrayAdFreeLogs");
#else
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrayAdFree", "Logs");
#endif
    }
}
