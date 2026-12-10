using System.Text.Json;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// Identifies which part of <see cref="AppSettings"/> a consumer depends on, so a save that only touches
/// unrelated state (Tasbih count, Qibla display, theme) does not trigger prayer recalculation, notification
/// rescheduling or widget redraws.
/// </summary>
public static class AppSettingsFingerprint {
    /// <summary>Everything that changes prayer times, their labels, or the notification/alarm schedule.
    /// Qada is excluded except for its reminder key, which moves only when reminders would change.</summary>
    public static string PrayerSchedule(AppSettings settings) =>
        QadaService.ReminderScheduleKey(settings, DateTime.UtcNow) + "|" + JsonSerializer.Serialize(settings with {
            Tasbih = new TasbihSettings(),
            Qada = new QadaSettings(),
            Home = new HomeLayoutSettings(),
            Qibla = new QiblaPreferences(),
            ThemeMode = ThemeMode.Auto,
            AccentIndex = 0,
            TextScale = 0,
            OnboardingCompleted = false,
            LanguageSelected = false
        }, CoreJsonContext.Default.AppSettings);
}
