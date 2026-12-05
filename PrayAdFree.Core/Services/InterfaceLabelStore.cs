using System.Text.Json;
using PrayAdFree.Core.Models;

namespace PrayAdFree.Core.Services;

/// <summary>The interface's language files as the interface last sent them (<c>app.setLabels</c>).</summary>
public sealed class InterfaceLabelDocument {
    public List<WebLanguageOption> Languages { get; set; } = new();
    public Dictionary<string, InterfaceLanguageLabels> Labels { get; set; } = new(StringComparer.Ordinal);
}

public sealed class InterfaceLanguageLabels {
    public string Direction { get; set; } = "ltr";
    public Dictionary<string, string> Labels { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// One language system: the web interface owns every text and every language, and ships them with each web update.
/// The program keeps no language files of its own. The interface sends its labels on start and on every language
/// change; they are kept on disk so background work (alarms, notifications, widgets) has them while the interface
/// is closed. A key the program does not have yet shows as the key and never throws, so a new or renamed key can
/// never break the program.
/// </summary>
public static class InterfaceLabelStore {
    private static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly string[] RtlLanguages = ["ar", "fa", "he", "ur"];
    private static readonly object Gate = new();
    private static string? _path = DefaultPath();
    private static Snapshot? _snapshot;

    private sealed record Snapshot(
        IReadOnlyList<WebLanguageOption> Languages,
        IReadOnlyDictionary<string, (string Direction, IReadOnlyDictionary<string, string> Labels)> Labels);

    /// <summary>Where the labels are kept; null keeps them in memory only (browser, tests).</summary>
    public static void UseFile(string? path) {
        lock (Gate) {
            _path = path;
            _snapshot = null;
        }
    }

    public static IReadOnlyList<WebLanguageOption> Languages => Current.Languages;

    /// <summary>Before the interface has ever sent its languages, any well-formed code is accepted.</summary>
    public static bool Knows(string? language) {
        if (string.IsNullOrWhiteSpace(language)) return false;
        var languages = Current.Languages;
        return languages.Count == 0
            ? IsLanguageCode(language)
            : languages.Any(item => string.Equals(item.Code, language, StringComparison.Ordinal));
    }

    public static IReadOnlyDictionary<string, string> Labels(string language) {
        var labels = Current.Labels;
        if (labels.TryGetValue(language, out var entry)) return entry.Labels;
        // The interface sends the active language; anything else falls back to it rather than to nothing.
        return labels.Values.Select(item => item.Labels).FirstOrDefault() ?? Empty;
    }

    public static bool IsRtl(string language) {
        var labels = Current.Labels;
        if (labels.TryGetValue(language, out var entry)) return entry.Direction == "rtl";
        var known = Current.Languages.FirstOrDefault(item => string.Equals(item.Code, language, StringComparison.Ordinal));
        return known is not null ? known.Direction == "rtl" : RtlLanguages.Contains(language);
    }

    /// <summary>Stores the interface's labels for one language and its language list. Returns true when anything changed.</summary>
    public static bool Apply(string language, string? direction, IReadOnlyDictionary<string, string> labels, IReadOnlyList<WebLanguageOption>? languages) {
        if (!IsLanguageCode(language)) throw new ArgumentException($"Unsupported language: '{language}'.", nameof(language));
        lock (Gate) {
            var current = Current;
            var dir = direction == "rtl" ? "rtl" : "ltr";
            var nextLanguages = languages is { Count: > 0 } ? languages.ToArray() : current.Languages;
            var unchanged = current.Labels.TryGetValue(language, out var existing)
                && existing.Direction == dir
                && SameLabels(existing.Labels, labels)
                && nextLanguages.SequenceEqual(current.Languages);
            if (unchanged) return false;

            var nextLabels = new Dictionary<string, (string, IReadOnlyDictionary<string, string>)>(current.Labels, StringComparer.Ordinal) {
                [language] = (dir, new Dictionary<string, string>(labels, StringComparer.Ordinal))
            };
            _snapshot = new Snapshot(nextLanguages, nextLabels);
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

    private static bool SameLabels(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var value) && value == pair.Value);

    private static bool IsLanguageCode(string language) =>
        language.Length is >= 2 and <= 3 && language.All(ch => ch is >= 'a' and <= 'z');

    private static string? DefaultPath() {
        if (OperatingSystem.IsBrowser()) return null;
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(root) ? null : Path.Combine(root, "PrayAdFree", "interface-labels.json");
    }

    private static Snapshot Load() {
        var empty = new Snapshot(Array.Empty<WebLanguageOption>(), new Dictionary<string, (string, IReadOnlyDictionary<string, string>)>(StringComparer.Ordinal));
        if (_path is null || !File.Exists(_path)) return empty;
        try {
            using var stream = File.OpenRead(_path);
            var document = (InterfaceLabelDocument?)JsonSerializer.Deserialize(stream, typeof(InterfaceLabelDocument), CoreJsonContext.Default);
            if (document is null) return empty;
            return new Snapshot(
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
            // The labels stay in memory; the interface sends them again on its next start.
        }
    }
}
