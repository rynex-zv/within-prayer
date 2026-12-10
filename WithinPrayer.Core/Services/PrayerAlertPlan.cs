using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// The next prayer alerts as absolute instants, for hosts that fire alerts themselves (the browser: a Notification
/// plus the adhan while the app is open). Same rules as native scheduling: <see cref="PrayerSchedulePlanner"/> picks
/// the prayers, per-prayer sound overrides apply, and times are converted from the location's clock
/// (<see cref="LocationClock"/>), so a manual city in another time zone alerts at the right moment.
/// </summary>
public static class PrayerAlertPlan {
    public static object Upcoming(AppSettings settings, DateTime utcNow, string language, WebPrayerMonthFactory factory) {
        var notifications = settings.Notifications;
        var qadaOn = settings.Qada?.Reminders?.Enabled == true;
        if (!notifications.EnableAdhan && !qadaOn) return new { enabled = false, items = Array.Empty<object>() };

        var utc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var today = DateOnly.FromDateTime(LocationClock.Now(settings, utc));
        var planner = new PrayerSchedulePlanner();
        var items = new List<(long At, object Item)>();
        foreach (var date in new[] { today, today.AddDays(1) }) {
            var day = factory.TryBuildDay(settings, date); // polar days have no times: nothing to alert
            if (day is null) continue;
            // Qada reminders use a soft knock (never the adhan) and work even with the adhan switched off.
            foreach (var reminder in QadaService.ReminderAlerts(settings.Qada, day, today, language)) {
                var at = LocationClock.ToUtc(reminder.Time, settings.Location.TimeZoneId);
                if (at <= utc) continue;
                var ms = new DateTimeOffset(at).ToUnixTimeMilliseconds();
                items.Add((ms, new { prayer = $"qada{reminder.Index}", atUnixMilliseconds = ms, title = reminder.Title, body = reminder.Body, soundId = QadaService.ReminderSoundId, qadaPrayer = reminder.Prayer }));
            }
            if (!notifications.EnableAdhan) continue;
            foreach (var alert in planner.BuildSchedule(day, notifications)) {
                var at = LocationClock.ToUtc(alert.Time, settings.Location.TimeZoneId);
                if (at <= utc) continue;
                var name = WebCatalog.Translate(language, alert.Prayer.ToString());
                var sound = notifications.PrayerOverrides.FirstOrDefault(item => item.Prayer == alert.Prayer).AlertSoundKey() ?? notifications.SoundKey;
                var ms = new DateTimeOffset(at).ToUnixTimeMilliseconds();
                items.Add((ms, new {
                    prayer = alert.Prayer.ToString(),
                    atUnixMilliseconds = ms,
                    title = string.Format(WebCatalog.Translate(language, "Notification_PrayerTitle"), name),
                    body = string.Format(WebCatalog.Translate(language, "Notification_PrayerBody"), name),
                    soundId = string.IsNullOrWhiteSpace(sound) ? PrayerAlertSettingsService.DefaultSoundKey : sound
                }));
            }
        }
        return new { enabled = true, items = items.OrderBy(entry => entry.At).Select(entry => entry.Item).ToList() };
    }
}
