namespace Pray_Ad_Free.Services;

/// <summary>
/// The MSIX build keeps %LOCALAPPDATA%\PrayAdFree (settings, qada, widgets) in place, but MAUI's own app-data folder
/// moves from "%LOCALAPPDATA%\User Name\com.rynex.prayer\Data" to the package's LocalState. Custom adhan recordings
/// live there, so on the first packaged start they are copied across (never moved, never overwritten).
/// </summary>
public static class WindowsPackagedDataMigration {
    public static void Run() {
#if WINDOWS && PRAY_MSIX
        try {
            var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "User Name", "com.rynex.prayer", "Data");
            var target = FileSystem.AppDataDirectory;
            if (!Directory.Exists(legacy) || string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return;
            CopyMissing(Path.Combine(legacy, "AdhanSounds"), Path.Combine(target, "AdhanSounds"));
        } catch {
            // Best effort: a failed copy leaves the recordings where they were.
        }
#endif
    }

    private static void CopyMissing(string from, string to) {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) {
            var destination = Path.Combine(to, Path.GetFileName(file));
            if (!File.Exists(destination)) File.Copy(file, destination);
        }
    }
}
