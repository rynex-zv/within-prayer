using System.Text.Json;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>The interface's languages as the interface last sent them (<c>app.setLabels</c>).</summary>
public sealed class InterfaceLabelDocument {
    public string Version { get; set; } = "";
    public List<WebLanguageOption> Languages { get; set; } = new();
    public Dictionary<string, InterfaceLanguageLabels> Labels { get; set; } = new(StringComparer.Ordinal);
}

public sealed class InterfaceLanguageLabels {
    public string Direction { get; set; } = "ltr";
    public Dictionary<string, string> Labels { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// One language system with a single source of truth: the web interface. It ships every language and text with
/// each web update, and when its languages differ from what the program holds (first launch, or a new update) it
/// sends all of them with their version. The program keeps them on disk so every backend (Windows, Android,
/// browser) works the same while the interface is closed: alarms, notifications, widgets.
/// The program itself only knows a few basics (app name, prayer names, alarm and notification texts) for the
/// moment before the interface has ever run; the interface's texts replace them. A key nobody has shows as the
/// key and never throws, so adding or renaming keys can never break the program.
/// </summary>
public static class InterfaceLabelStore {
    private static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly string[] RtlLanguages = ["ar", "fa", "he", "ur"];
    private static readonly object Gate = new();
    private static string? _path = DefaultPath();
    private static Snapshot? _snapshot;

    private sealed record Snapshot(
        string Version,
        IReadOnlyList<WebLanguageOption> Languages,
        IReadOnlyDictionary<string, (string Direction, IReadOnlyDictionary<string, string> Labels)> Labels);

    /// <summary>Basics for the first moment, before the interface has sent its languages. Replaced by them.</summary>
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> BuiltIn =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal) {
            ["en"] = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["AppTitle"] = "Within Prayer – Muslim Companion", ["appShortTitle"] = "Within Prayer",
                ["prayer_Imsak"] = "Imsak", ["prayer_Fajr"] = "Fajr", ["prayer_Sunrise"] = "Sunrise", ["prayer_Dhuhr"] = "Dhuhr",
                ["prayer_Asr"] = "Asr", ["prayer_Maghrib"] = "Maghrib", ["prayer_Isha"] = "Isha",
                ["AlarmScreenTitle"] = "Prayer alarm", ["AlarmStopButton"] = "Stop", ["AlarmSnoozeButton"] = "Snooze",
                ["AdhanPlaybackStopHint"] = "Adhan is playing. Tap Stop to silence.", ["Stop"] = "Stop", ["StopAdhan"] = "Stop adhan",
                ["AdhanReminder"] = "Adhan reminder", ["Notification_PrayerTitle"] = "Prayer time: {0}",
                ["Notification_PrayerBody"] = "It is time for {0}", ["TrayExitApp"] = "Exit app", ["clockAm"] = "AM", ["clockPm"] = "PM"
            },
            ["ar"] = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["AppTitle"] = "في رحب الصلاة – رفيق المسلم", ["appShortTitle"] = "في رحب الصلاة",
                ["prayer_Imsak"] = "الإمساك", ["prayer_Fajr"] = "الفجر", ["prayer_Sunrise"] = "الشروق", ["prayer_Dhuhr"] = "الظهر",
                ["prayer_Asr"] = "العصر", ["prayer_Maghrib"] = "المغرب", ["prayer_Isha"] = "العشاء",
                ["AlarmScreenTitle"] = "منبّه الصلاة", ["AlarmStopButton"] = "إيقاف", ["AlarmSnoozeButton"] = "تأخير",
                ["AdhanPlaybackStopHint"] = "الأذان قيد التشغيل. اضغط إيقاف لكتمه.", ["Stop"] = "إيقاف", ["StopAdhan"] = "إيقاف الأذان",
                ["AdhanReminder"] = "تذكير الأذان", ["Notification_PrayerTitle"] = "وقت الصلاة: {0}",
                ["Notification_PrayerBody"] = "حان وقت {0}", ["TrayExitApp"] = "إغلاق البرنامج", ["clockAm"] = "ص", ["clockPm"] = "م"
            }
        };

    /// <summary>Where the languages are kept; null keeps them in memory only (tests).</summary>
    public static void UseFile(string? path) {
        lock (Gate) {
            _path = path;
            _snapshot = null;
        }
    }

    /// <summary>The version of the languages the interface last sent; empty before the first launch.</summary>
    public static string Version => Current.Version;

    public static IReadOnlyList<WebLanguageOption> Languages => Current.Languages;

    /// <summary>Before the interface has ever sent its languages, any well-formed code is accepted.</summary>
    public static bool Knows(string? language) {
        if (string.IsNullOrWhiteSpace(language)) return false;
        var languages = Current.Languages;
        return languages.Count == 0
            ? IsLanguageCode(language)
            : languages.Any(item => string.Equals(item.Code, language, StringComparison.Ordinal));
    }

    public static IReadOnlyDictionary<string, string> Labels(string language) =>
        Current.Labels.TryGetValue(language, out var entry) ? entry.Labels : Empty;

    /// <summary>The program's own basics, used only for a key the interface's languages do not have.</summary>
    public static string? BuiltInText(string language, string key) =>
        (BuiltIn.TryGetValue(language, out var labels) ? labels : BuiltIn["en"]).TryGetValue(key, out var value) ? value : null;

    public static bool IsRtl(string language) {
        var labels = Current.Labels;
        if (labels.TryGetValue(language, out var entry)) return entry.Direction == "rtl";
        var known = Current.Languages.FirstOrDefault(item => string.Equals(item.Code, language, StringComparison.Ordinal));
        return known is not null ? known.Direction == "rtl" : RtlLanguages.Contains(language);
    }

    /// <summary>Replaces everything with the interface's languages. Returns true when the version changed.</summary>
    public static bool Apply(string version, IReadOnlyList<WebLanguageOption> languages, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> labels) {
        if (string.IsNullOrWhiteSpace(version)) throw new ArgumentException("app.setLabels requires a version.", nameof(version));
        if (labels.Count == 0) throw new ArgumentException("app.setLabels requires languages.", nameof(labels));
        lock (Gate) {
            if (Current.Version == version) return false;
            var next = labels
                .Where(pair => IsLanguageCode(pair.Key))
                .ToDictionary(
                    pair => pair.Key,
                    pair => {
                        var direction = languages.FirstOrDefault(item => item.Code == pair.Key)?.Direction == "rtl" ? "rtl" : "ltr";
                        return (direction, (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(pair.Value, StringComparer.Ordinal));
                    },
                    StringComparer.Ordinal);
            _snapshot = new Snapshot(version, languages.Where(item => next.ContainsKey(item.Code)).ToArray(), next);
            Save(_snapshot);
            return true;
        }
    }

    private static Snapshot Current {
        get {
            var snapshot = Volatile.Read(ref _snapshot);
            if (snapshot is not null) return snapshot;
            lock (Gate) {
                return _snapshot ??= Load();
            }
        }
    }

    private static bool IsLanguageCode(string language) =>
        language.Length is >= 2 and <= 3 && language.All(ch => ch is >= 'a' and <= 'z');

    private static string? DefaultPath() {
        if (OperatingSystem.IsBrowser()) return null;
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(root) ? null : Path.Combine(root, "PrayAdFree", "interface-labels.json");
    }

    private static Snapshot Load() {
        var empty = new Snapshot("", Array.Empty<WebLanguageOption>(), new Dictionary<string, (string, IReadOnlyDictionary<string, string>)>(StringComparer.Ordinal));
        if (_path is null || !File.Exists(_path)) return empty;
        try {
            using var stream = File.OpenRead(_path);
            var document = (InterfaceLabelDocument?)JsonSerializer.Deserialize(stream, typeof(InterfaceLabelDocument), CoreJsonContext.Default);
            if (document is null) return empty;
            return new Snapshot(
                document.Version ?? "",
                document.Languages.ToArray(),
                document.Labels.ToDictionary(
                    pair => pair.Key,
                    pair => (pair.Value.Direction == "rtl" ? "rtl" : "ltr", (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(pair.Value.Labels, StringComparer.Ordinal)),
                    StringComparer.Ordinal));
        } catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) {
            return empty;
        }
    }

    private static void Save(Snapshot snapshot) {
        if (_path is null) return;
        try {
            var document = new InterfaceLabelDocument {
                Version = snapshot.Version,
                Languages = snapshot.Languages.ToList(),
                Labels = snapshot.Labels.ToDictionary(
                    pair => pair.Key,
                    pair => new InterfaceLanguageLabels { Direction = pair.Value.Direction, Labels = new Dictionary<string, string>(pair.Value.Labels, StringComparer.Ordinal) },
                    StringComparer.Ordinal)
            };
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(document, typeof(InterfaceLabelDocument), CoreJsonContext.Default));
            File.Move(temp, _path, overwrite: true);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // The languages stay in memory; the interface sends them again on its next start (the version differs).
        }
    }
}
