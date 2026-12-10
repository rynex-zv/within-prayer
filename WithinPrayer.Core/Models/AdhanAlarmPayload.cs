namespace WithinPrayer.Core.Models;

public readonly record struct AdhanAlarmPayload(
    PrayerId Prayer,
    string SoundKey,
    DateTime BasePrayerTime,
    DateTime NotifyTime,
    bool IsTest = false) {

    private const string Prefix = "alarm";
    /// <summary>Marks a payload made by a Settings test button: it rings even while prayer alerts are switched off.</summary>
    private const string TestMarker = "test";

    public static string Build(
        PrayerId prayer,
        string soundKey,
        DateTime basePrayerTime,
        DateTime notifyTime,
        bool isTest = false) {
        var safeSoundKey = string.IsNullOrWhiteSpace(soundKey) ? "adhan_default" : soundKey.Trim();
        return string.Join('|',
            Prefix,
            (int)prayer,
            Uri.EscapeDataString(safeSoundKey),
            basePrayerTime.ToBinary(),
            notifyTime.ToBinary()) + (isTest ? "|" + TestMarker : string.Empty);
    }

    public static string Build(AdhanAlarmPayload payload) =>
        Build(payload.Prayer, payload.SoundKey, payload.BasePrayerTime, payload.NotifyTime, payload.IsTest);

    public static bool TryParse(string? value, out AdhanAlarmPayload payload) {
        payload = default;
        if (string.IsNullOrWhiteSpace(value)) {
            return false;
        }

        var parts = value.Split('|', StringSplitOptions.TrimEntries);
        if (parts.Length is not (5 or 6) || !string.Equals(parts[0], Prefix, StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        var isTest = parts.Length == 6 && string.Equals(parts[5], TestMarker, StringComparison.OrdinalIgnoreCase);
        if (parts.Length == 6 && !isTest) {
            return false;
        }

        if (!int.TryParse(parts[1], out var prayerRaw) || !Enum.IsDefined(typeof(PrayerId), prayerRaw)) {
            return false;
        }

        var soundKey = Uri.UnescapeDataString(parts[2]);
        if (string.IsNullOrWhiteSpace(soundKey)) {
            return false;
        }

        if (!long.TryParse(parts[3], out var baseBinary) || !long.TryParse(parts[4], out var notifyBinary)) {
            return false;
        }

        DateTime basePrayerTime;
        DateTime notifyTime;
        try {
            basePrayerTime = DateTime.FromBinary(baseBinary);
            notifyTime = DateTime.FromBinary(notifyBinary);
        } catch {
            return false;
        }

        payload = new AdhanAlarmPayload((PrayerId)prayerRaw, soundKey, basePrayerTime, notifyTime, isTest);
        return true;
    }
}
