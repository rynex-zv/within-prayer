namespace WithinPrayer.Services;

/// <summary>
/// Settings, qada and widgets stay in %LOCALAPPDATA%\PrayAdFree. Copy custom adhan recordings from the previous
/// Windows package and the unpackaged app into the current package's LocalState.
/// </summary>
public static class WindowsPackagedDataMigration {
    public static void Run() {
#if WINDOWS && PRAY_MSIX
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var target = Path.Combine(FileSystem.AppDataDirectory, "AdhanSounds");
        CopyMissing(Path.Combine(local, "Packages", "Rynex.WithinPrayer_srqje1704ntxj", "LocalState", "AdhanSounds"), target);
        CopyMissing(Path.Combine(local, "User Name", "Rynex.WithinPrayer", "Data", "AdhanSounds"), target);
        CopyMissing(Path.Combine(local, "User Name", "com.rynex.withinprayer", "Data", "AdhanSounds"), target);
#endif
    }

    private static void CopyMissing(string from, string to) {
        try {
            if (!Directory.Exists(from) || string.Equals(Path.GetFullPath(from), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) return;
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from)) {
                var destination = Path.Combine(to, Path.GetFileName(file));
                if (!File.Exists(destination)) File.Copy(file, destination);
            }
        } catch (IOException) {
            // A source file may be busy or already copied by another instance. Keep the originals for retry.
        } catch (UnauthorizedAccessException) {
            // An inaccessible legacy folder can be retried on the next launch.
        }
    }
}
