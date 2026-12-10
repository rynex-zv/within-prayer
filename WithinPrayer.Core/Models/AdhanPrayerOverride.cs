namespace WithinPrayer.Core.Models;

public sealed class AdhanPrayerOverride {
    public PrayerId Prayer { get; init; }
    public string? SoundKey { get; init; }
    public bool? EnableVibration { get; init; }
    /// <summary>The bell next to the prayer on Today: the adhan, a vibration only, or nothing at all.</summary>
    public PrayerAlertMode Mode { get; init; } = PrayerAlertMode.Adhan;
}

/// <summary>What one prayer does when its time comes. Adhan is the default, so older settings files keep ringing.</summary>
public enum PrayerAlertMode {
    Adhan = 0,
    /// <summary>A silent notification that vibrates: the "silent" sound with vibration on. The chosen sound is kept.</summary>
    Vibrate = 1,
    /// <summary>No alert for this prayer (its separate reminders are not affected).</summary>
    Off = 2
}

/// <summary>
/// The one place that turns a prayer's override into the sound and vibration to use, so every scheduler (browser,
/// Android, Windows) treats the bell the same way.
/// </summary>
public static class AdhanPrayerOverrideRules {
    public const string SilentSoundKey = "adhan_silent";

    /// <summary>The sound to schedule: the "silent" sound when the prayer only vibrates, else its own (null = the app's).</summary>
    public static string? AlertSoundKey(this AdhanPrayerOverride? item) =>
        item?.Mode == PrayerAlertMode.Vibrate ? SilentSoundKey : item?.SoundKey;

    /// <summary>Vibration for the prayer: always on when it only vibrates, else its own choice (null = the app's).</summary>
    public static bool? AlertVibration(this AdhanPrayerOverride? item) =>
        item?.Mode == PrayerAlertMode.Vibrate ? true : item?.EnableVibration;

    public static bool IsOff(this AdhanPrayerOverride? item) => item?.Mode == PrayerAlertMode.Off;

    /// <summary>True when the override still says something (otherwise it can be dropped).</summary>
    public static bool HasEffect(this AdhanPrayerOverride item) =>
        item.SoundKey is not null || item.EnableVibration is not null || item.Mode != PrayerAlertMode.Adhan;
}
