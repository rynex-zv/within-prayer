using System;

namespace WithinPrayer.Core.Models;

public readonly record struct AdhanNotificationPayload(PrayerId Prayer, string SoundKey, bool IsTest = false) {
    private const string Prefix = "play";
    /// <summary>Marks a payload made by a Settings test button: it plays even while prayer alerts are switched off.</summary>
    private const string TestMarker = "test";

    public static string BuildPlay(PrayerId prayer, string soundKey, bool isTest = false) {
        var safeSoundKey = string.IsNullOrWhiteSpace(soundKey) ? "adhan_default" : soundKey.Trim();
        return $"{Prefix}|{(int)prayer}|{Uri.EscapeDataString(safeSoundKey)}" + (isTest ? "|" + TestMarker : string.Empty);
    }

    public static bool TryParse(string? value, out AdhanNotificationPayload payload) {
        payload = default;
        if (string.IsNullOrWhiteSpace(value)) {
            return false;
        }

        var parts = value.Split('|', StringSplitOptions.TrimEntries);
        if (parts.Length is not (3 or 4) || !string.Equals(parts[0], Prefix, StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        var isTest = parts.Length == 4 && string.Equals(parts[3], TestMarker, StringComparison.OrdinalIgnoreCase);
        if (parts.Length == 4 && !isTest) {
            return false;
        }

        if (!int.TryParse(parts[1], out var prayerRaw) || !Enum.IsDefined(typeof(PrayerId), prayerRaw)) {
            return false;
        }

        var soundKey = Uri.UnescapeDataString(parts[2]);
        if (string.IsNullOrWhiteSpace(soundKey)) {
            return false;
        }

        payload = new AdhanNotificationPayload((PrayerId)prayerRaw, soundKey, isTest);
        return true;
    }
}
