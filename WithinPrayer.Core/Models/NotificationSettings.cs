using System.Collections.Generic;

namespace WithinPrayer.Core.Models;

public sealed record NotificationSettings {
    public bool EnableAdhan { get; init; } = true;
    public MobilePrimaryAdhanType MobilePrimaryAdhanType { get; init; } = MobilePrimaryAdhanType.Alarm;
    public bool EnableVibration { get; init; } = true;
    public bool HideOnCloseOnWindows { get; init; }
    /// <summary>Android: a silent, always-on notification with the next prayer and a countdown, shown on the lock screen of every phone.</summary>
    public bool NextPrayerOnLockScreen { get; init; }
    public bool RunBackgroundServiceOnWindows { get; init; }
    public int MinutesBefore { get; init; }
    public double AdhanVolume { get; init; } = 1.0;
    public string SoundKey { get; init; } = "adhan_default";
    public IReadOnlyList<CustomAdhanSound> CustomSounds { get; init; } = new List<CustomAdhanSound>();
    public IReadOnlyList<AdhanPrayerOverride> PrayerOverrides { get; init; } = new List<AdhanPrayerOverride>();
    public VibrationStrength VibrationStrength { get; init; } = VibrationStrength.Medium;
    public VibrationPattern VibrationPattern { get; init; } = VibrationPattern.Short;
    public AdhanReminderScope ReminderScope { get; init; } = AdhanReminderScope.All;
    public PrayerId ReminderPrayer { get; init; } = PrayerId.Fajr;
    public List<AdhanReminderItem> ReminderItems { get; init; } = new();
    public List<int> ReminderOffsetsMinutes { get; init; } = new();
    public DeferredAdhanReminder? PendingDeferredReminder { get; init; }
}
