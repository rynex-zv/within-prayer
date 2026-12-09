using System.Text.Json;
using Microsoft.Maui.Storage;

namespace Pray_Ad_Free.Services;

/// <summary>
/// Keeps the last few native crashes as small files so the page can send them on the next start, when the
/// person turned diagnostic reports on (the page decides, cleans and sends; the app never sends anything itself).
/// Bounded: at most 3 files of at most 32 KB. Every method swallows its errors: a crash while saving a crash
/// must not hide the first one, and reading must never break the app.
/// </summary>
public static class NativeCrashStore {
    private const int MaxFiles = 3;
    private const int MaxStackChars = 24_000;
    private const int MaxMessageChars = 2_000;
    private static readonly object Sync = new();
    private static string? _lastKey;
    private static DateTime _lastAtUtc;

    private static string Folder() => OperatingSystem.IsWindows()
        ? Path.Combine(AppLogLocation.WindowsRoot(), "Crashes")
        : Path.Combine(FileSystem.AppDataDirectory, "PrayAdFreeCrashes");

    public static void Save(Exception exception, string mechanism, bool fatal) {
        try {
            var type = exception.GetType().FullName ?? exception.GetType().Name;
            var message = Truncate(exception.Message, MaxMessageChars);
            lock (Sync) {
                // The same exception can arrive through two handlers (Android raiser, then AppDomain): keep one.
                var key = $"{type}|{message}";
                var now = DateTime.UtcNow;
                if (key == _lastKey && now - _lastAtUtc < TimeSpan.FromSeconds(5)) return;
                _lastKey = key;
                _lastAtUtc = now;

                var folder = Folder();
                Directory.CreateDirectory(folder);
                var existing = new DirectoryInfo(folder).GetFiles("crash-*.json").OrderBy(file => file.Name).ToList();
                if (existing.Count >= MaxFiles) {
                    if (!fatal) return; // a survived error never pushes out a real crash
                    foreach (var old in existing.Take(existing.Count - MaxFiles + 1)) old.Delete();
                }
                var record = new {
                    at = now.ToString("O"),
                    mechanism,
                    type,
                    message,
                    stack = Truncate(exception.ToString(), MaxStackChars),
                };
                var path = Path.Combine(folder, $"crash-{now:yyyyMMddHHmmssfff}.json");
                File.WriteAllText(path, JsonSerializer.Serialize(record));
            }
        } catch {
        }
    }

    /// <summary>Returns the saved crashes and deletes them, whether or not the page will send them.</summary>
    public static object TakeAll() {
        var crashes = new List<JsonElement>();
        try {
            lock (Sync) {
                var folder = Folder();
                if (Directory.Exists(folder)) {
                    foreach (var file in new DirectoryInfo(folder).GetFiles("crash-*.json").OrderBy(file => file.Name).Take(MaxFiles * 2)) {
                        try {
                            if (file.Length <= 64 * 1024) {
                                using var document = JsonDocument.Parse(File.ReadAllText(file.FullName));
                                crashes.Add(document.RootElement.Clone());
                            }
                        } catch {
                        }
                        try { file.Delete(); } catch { }
                    }
                }
            }
        } catch {
        }
        return new { appVersion = AppVersion(), device = NativeDeviceProfile.Current, crashes };
    }

    private static string AppVersion() {
        try {
            return $"{AppInfo.Current.VersionString} ({AppInfo.Current.BuildString})";
        } catch {
            return "";
        }
    }

    private static string Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) ? "" : value.Length <= max ? value : value[..max];
}
