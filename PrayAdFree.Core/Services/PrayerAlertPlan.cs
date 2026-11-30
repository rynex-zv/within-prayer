using PrayAdFree.Core.Models;

namespace PrayAdFree.Core.Services;

/// <summary>
/// The next prayer alerts as absolute instants, for hosts that fire alerts themselves (the browser: a Notification
/// plus the adhan while the app is open). Same rules as native scheduling: <see cref="PrayerSchedulePlanner"/> picks
/// the prayers, per-prayer sound overrides apply, and times are converted from the location's clock
/// (<see cref="LocationClock"/>), so a manual city in another time zone alerts at the right moment.
/// </summary>
public static class PrayerAlertPlan {
    public static object Upcoming(AppSettings settings, DateTime utcNow, string language, WebPrayerMonthFactory factory) {
        var notifications = settings.Notifications;
        if (!notifications.EnableAdhan) return new { enabled = false, items = Array.Empty<object>() };

        var utc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var zone = LocationClock.Zone(settings.Location.TimeZoneId) ?? TimeZoneInfo.Local;
        var today = DateOnly.FromDateTime(LocationClock.Now(settings, utc));
        var planner = new PrayerSchedulePlanner();
        var items = new List<object>();
        foreach (var date in new[] { today, today.AddDays(1) }) {
            var day = factory.TryBuildDay(settings, date); // polar days have no times: nothing to alert
            if (day is null) continue;
            foreach (var alert in planner.BuildSchedule(day, notifications)) {
                var at = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(alert.Time, DateTimeKind.Unspecified), zone);
                if (at <= utc) continue;
                var name = WebCatalog.Translate(language, alert.Prayer.ToString());
                var sound = notifications.PrayerOverrides.FirstOrDefault(item => item.Prayer == alert.Prayer)?.SoundKey ?? notifications.SoundKey;
                items.Add(new {
                    prayer = alert.Prayer.ToString(),
                    atUnixMilliseconds = new DateTimeOffset(at).ToUnixTimeMilliseconds(),
                    title = string.Format(WebCatalog.Translate(language, "Notification_PrayerTitle"), name),
                    body = string.Format(WebCatalog.Translate(language, "Notification_PrayerBody"), name),
                    soundId = string.IsNullOrWhiteSpace(sound) ? PrayerAlertSettingsService.DefaultSoundKey : sound
                });
            }
        }
        return new { enabled = true, items };
    }
}
