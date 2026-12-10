using System.Text.RegularExpressions;
using Microsoft.Maui.Storage;
using WithinPrayer.Models;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Services;

public static class AdhanSoundLibrary {
    public const string DefaultBuiltinKey = WithinPrayer.Core.Services.PrayerAlertPlatform.BundledBuiltinKey;
    public const string UseGlobalKey = "use_global";

    // All nine recordings are offered. The app ships one (Default); the user downloads the others from the website
    // into AdhanDownloads. A saved choice that is not on this device plays Default instead of falling silent.
    private static readonly BuiltinSound[] BuiltinSounds = WithinPrayer.Core.Services.PrayerAlertPlatform.SharedBuiltinCatalog
        .Select(sound => new BuiltinSound(sound.Key, sound.FileName, sound.LabelKey)).ToArray();

    private static BuiltinSound? Builtin(string? key) =>
        BuiltinSounds.FirstOrDefault(item => item.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    private static bool IsBundled(BuiltinSound sound) => sound.Key.Equals(DefaultBuiltinKey, StringComparison.OrdinalIgnoreCase);

    public static string GetDownloadsDirectory() => Path.Combine(FileSystem.AppDataDirectory, "AdhanDownloads");

    private static string DownloadPath(BuiltinSound sound) => Path.Combine(GetDownloadsDirectory(), sound.FileName);

    /// <summary>True for the shipped recording and for downloaded ones.</summary>
    public static bool IsBuiltinOnDevice(string key) =>
        Builtin(key) is { } sound && (IsBundled(sound) || File.Exists(DownloadPath(sound)));

    /// <summary>Downloads a built-in recording from the website (<c>adhan/&lt;file&gt;</c> next to the web app).</summary>
    public static async Task DownloadAsync(string key, Uri websiteBase, HttpClient http, CancellationToken cancellationToken = default) {
        var sound = Builtin(key) ?? throw new ArgumentException($"Unknown adhan {key}.", nameof(key));
        if (IsBuiltinOnDevice(sound.Key)) return;
        Directory.CreateDirectory(GetDownloadsDirectory());
        var target = DownloadPath(sound);
        var partial = target + ".part";
        try {
            using (var response = await http.GetAsync(new Uri(websiteBase, $"adhan/{sound.FileName}"), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false)) {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var file = File.Create(partial);
                await source.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            }
            var expected = WithinPrayer.Core.Services.PrayerAlertPlatform.SharedBuiltinCatalog.First(item => item.Key == sound.Key).Bytes;
            var length = new FileInfo(partial).Length;
            if (length != expected) throw new InvalidDataException($"Downloaded adhan has {length} bytes, expected {expected}.");
            File.Move(partial, target, overwrite: true);
        } finally {
            if (File.Exists(partial)) File.Delete(partial);
        }
    }

    public static void RemoveDownload(string key) {
        if (Builtin(key) is { } sound && !IsBundled(sound) && File.Exists(DownloadPath(sound))) File.Delete(DownloadPath(sound));
    }

    public static IReadOnlyList<OptionItem<string>> BuildOptions(NotificationSettings settings, bool includeUseGlobal) {
        var list = new List<OptionItem<string>>();
        if (includeUseGlobal) {
            list.Add(new OptionItem<string>("use_global", LocalizationManager.Translate("UseGlobal")));
        }

        list.Add(new OptionItem<string>("adhan_default", LocalizationManager.Translate("Sound_Default")));
        list.Add(new OptionItem<string>("adhan_silent", LocalizationManager.Translate("Sound_Silent")));

        foreach (var builtin in BuiltinSounds.Where(item => IsBuiltinOnDevice(item.Key))) {
            list.Add(new OptionItem<string>(builtin.Key, LocalizationManager.Translate(builtin.LabelKey)));
        }

        if (settings.CustomSounds != null) {
            foreach (var custom in settings.CustomSounds.Where(IsValidCustomSound)) {
                list.Add(new OptionItem<string>(custom.Key, custom.Name));
            }
        }

        return list;
    }

    public static string? ResolveNotificationSound(NotificationSettings settings, string? soundKey) {
        if (OperatingSystem.IsWindows()) {
            return null;
        }
        if (string.Equals(soundKey, "adhan_silent", StringComparison.OrdinalIgnoreCase)) {
            return null;
        }
        soundKey = ResolveEffectiveSoundKey(soundKey);

        if (string.IsNullOrWhiteSpace(soundKey) ||
            string.Equals(soundKey, "adhan_default", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(soundKey, UseGlobalKey, StringComparison.OrdinalIgnoreCase)) {
            var fallback = BuiltinSounds.FirstOrDefault(item =>
                item.Key.Equals(DefaultBuiltinKey, StringComparison.OrdinalIgnoreCase));
            return fallback?.FileName;
        }

        var builtin = Builtin(soundKey);
        if (builtin != null) {
            return IsBundled(builtin) ? builtin.FileName : DownloadPath(builtin);
        }

        if (settings.CustomSounds == null) {
            return null;
        }

        var custom = settings.CustomSounds.FirstOrDefault(item =>
            item.Key.Equals(soundKey, StringComparison.OrdinalIgnoreCase) && IsValidCustomSound(item));
        if (custom == null) {
            return null;
        }

        var fullPath = Path.Combine(GetCustomSoundsDirectory(), custom.FileName);
        return File.Exists(fullPath) ? fullPath : null;
    }

    public static bool IsSilent(string? soundKey) {
        return string.Equals(soundKey, "adhan_silent", StringComparison.OrdinalIgnoreCase);
    }

    public static string ResolveEffectiveSoundKey(string? soundKey) {
        if (string.IsNullOrWhiteSpace(soundKey) ||
            string.Equals(soundKey, "adhan_default", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(soundKey, UseGlobalKey, StringComparison.OrdinalIgnoreCase)) {
            return DefaultBuiltinKey;
        }

        var key = soundKey.Trim();
        if (key.StartsWith("adhan_builtin_", StringComparison.OrdinalIgnoreCase) && !IsBuiltinOnDevice(key)) {
            return DefaultBuiltinKey;
        }

        return key;
    }

    public static string ResolvePrayerEffectiveSoundKey(NotificationSettings settings, string? prayerOverrideSoundKey) {
        if (string.IsNullOrWhiteSpace(prayerOverrideSoundKey) ||
            string.Equals(prayerOverrideSoundKey, UseGlobalKey, StringComparison.OrdinalIgnoreCase)) {
            return ResolveEffectiveSoundKey(settings.SoundKey);
        }

        return ResolveEffectiveSoundKey(prayerOverrideSoundKey);
    }

    public static AdhanPlaybackSource? ResolvePlaybackSource(NotificationSettings settings, string? soundKey) {
        var resolvedKey = ResolveEffectiveSoundKey(soundKey);
        if (IsSilent(resolvedKey)) {
            return null;
        }

        var builtin = Builtin(resolvedKey);
        if (builtin != null) {
            return IsBundled(builtin)
                ? new AdhanPlaybackSource(Path.Combine("AdhanBuiltIn", builtin.FileName), IsPackageAsset: true)
                : new AdhanPlaybackSource(DownloadPath(builtin), IsPackageAsset: false);
        }

        if (settings.CustomSounds == null) {
            return null;
        }

        var custom = settings.CustomSounds.FirstOrDefault(item =>
            item.Key.Equals(resolvedKey, StringComparison.OrdinalIgnoreCase) && IsValidCustomSound(item));
        if (custom == null) {
            return null;
        }

        var fullPath = Path.Combine(GetCustomSoundsDirectory(), custom.FileName);
        return File.Exists(fullPath) ? new AdhanPlaybackSource(fullPath, IsPackageAsset: false) : null;
    }

    public static string BuildChannelId(string? soundKey) {
        if (string.IsNullOrWhiteSpace(soundKey)) {
            return "prayer_times_default";
        }

        var normalized = Regex.Replace(soundKey.Trim().ToLowerInvariant(), "[^a-z0-9_]+", "_");
        if (string.IsNullOrWhiteSpace(normalized)) {
            normalized = "default";
        }

        if (normalized.Length > 42) {
            normalized = normalized[..42];
        }

        return $"prayer_{normalized}";
    }

    public static bool IsCustomSound(NotificationSettings settings, string? soundKey) {
        if (string.IsNullOrWhiteSpace(soundKey)) {
            return false;
        }

        if (string.Equals(soundKey, "adhan_default", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(soundKey, "adhan_silent", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(soundKey, UseGlobalKey, StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        var builtin = BuiltinSounds.Any(item => item.Key.Equals(soundKey, StringComparison.OrdinalIgnoreCase));
        if (builtin) {
            return false;
        }

        return settings.CustomSounds != null &&
               settings.CustomSounds.Any(item =>
                   item.Key.Equals(soundKey, StringComparison.OrdinalIgnoreCase) &&
                   IsValidCustomSound(item));
    }

    public static string GetCustomSoundsDirectory() {
        return Path.Combine(FileSystem.AppDataDirectory, "AdhanSounds");
    }

    /// <summary>All built-in recordings, for the shared Core sound list (see <see cref="IsBuiltinOnDevice"/>).</summary>
    public static IReadOnlyList<WithinPrayer.Core.Services.BuiltinAdhanSound> BuiltinCatalog =>
        WithinPrayer.Core.Services.PrayerAlertPlatform.SharedBuiltinCatalog;

    public static bool IsPlayableCustomSound(CustomAdhanSound item) => IsValidCustomSound(item);

    private static bool IsValidCustomSound(CustomAdhanSound item) {
        return !string.IsNullOrWhiteSpace(item.Key) &&
               !string.IsNullOrWhiteSpace(item.Name) &&
               !string.IsNullOrWhiteSpace(item.FileName);
    }

    private sealed record BuiltinSound(string Key, string FileName, string LabelKey);
}

public sealed record AdhanPlaybackSource(string Path, bool IsPackageAsset);

