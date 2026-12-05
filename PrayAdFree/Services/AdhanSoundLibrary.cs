using System.Text.RegularExpressions;
using Microsoft.Maui.Storage;
using Pray_Ad_Free.Models;
using PrayAdFree.Core.Models;

namespace Pray_Ad_Free.Services;

public static class AdhanSoundLibrary {
    public const string DefaultBuiltinKey = "adhan_builtin_03";
    public const string UseGlobalKey = "use_global";

    // The app ships one light recording (0.5 MB); the other eight are on the website only. A saved choice of one of
    // those plays this one instead of falling silent.
    private static readonly BuiltinSound[] BuiltinSounds = {
        new("adhan_builtin_03", "adhan_builtin_03.mp3", "Sound_Builtin_3")
    };

    public static IReadOnlyList<OptionItem<string>> BuildOptions(NotificationSettings settings, bool includeUseGlobal) {
        var list = new List<OptionItem<string>>();
        if (includeUseGlobal) {
            list.Add(new OptionItem<string>("use_global", LocalizationManager.Translate("UseGlobal")));
        }

        list.Add(new OptionItem<string>("adhan_default", LocalizationManager.Translate("Sound_Default")));
        list.Add(new OptionItem<string>("adhan_silent", LocalizationManager.Translate("Sound_Silent")));

        foreach (var builtin in BuiltinSounds) {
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

        var builtin = BuiltinSounds.FirstOrDefault(item => item.Key.Equals(soundKey, StringComparison.OrdinalIgnoreCase));
        if (builtin != null) {
            return builtin.FileName;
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
        if (key.StartsWith("adhan_builtin_", StringComparison.OrdinalIgnoreCase) &&
            !BuiltinSounds.Any(item => item.Key.Equals(key, StringComparison.OrdinalIgnoreCase))) {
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

        var builtin = BuiltinSounds.FirstOrDefault(item => item.Key.Equals(resolvedKey, StringComparison.OrdinalIgnoreCase));
        if (builtin != null) {
            return new AdhanPlaybackSource(Path.Combine("AdhanBuiltIn", builtin.FileName), IsPackageAsset: true);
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

    /// <summary>The recordings bundled with the native app, for the shared Core sound list.</summary>
    public static IReadOnlyList<PrayAdFree.Core.Services.BuiltinAdhanSound> BuiltinCatalog { get; } =
        BuiltinSounds.Select(sound => new PrayAdFree.Core.Services.BuiltinAdhanSound(sound.Key, sound.LabelKey)).ToArray();

    public static bool IsPlayableCustomSound(CustomAdhanSound item) => IsValidCustomSound(item);

    private static bool IsValidCustomSound(CustomAdhanSound item) {
        return !string.IsNullOrWhiteSpace(item.Key) &&
               !string.IsNullOrWhiteSpace(item.Name) &&
               !string.IsNullOrWhiteSpace(item.FileName);
    }

    private sealed record BuiltinSound(string Key, string FileName, string LabelKey);
}

public sealed record AdhanPlaybackSource(string Path, bool IsPackageAsset);

