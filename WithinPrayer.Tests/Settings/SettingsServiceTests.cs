using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests;

public class SettingsServiceTests {
    [Fact]
    public void Corrupt_settings_are_reported_and_never_replaced_with_defaults() {
        var store = new InMemorySettingsStore();
        store.Set("app_settings", "{not-json");
        var service = new SettingsService(store);

        var error = Assert.Throws<InvalidDataException>(() => service.Load());

        Assert.Contains("were not replaced", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("{not-json", store.Get("app_settings", ""));
    }

    [Fact]
    public void SaveAndLoad_RoundTrips() {
        var store = new InMemorySettingsStore();
        var service = new SettingsService(store);
        var settings = new AppSettings {
            Method = CalculationMethod.Egypt,
            Madhhab = Madhhab.Hanafi,
            Location = new LocationSettings { City = "Cairo", Country = "Egypt" },
            OnboardingCompleted = true,
            Notifications = new NotificationSettings {
                MobilePrimaryAdhanType = MobilePrimaryAdhanType.Alarm,
                AdhanVolume = 0.35,
                PendingDeferredReminder = new DeferredAdhanReminder {
                    NotifyTime = new DateTime(2026, 3, 11, 12, 15, 0, DateTimeKind.Local),
                    BasePrayerTime = new DateTime(2026, 3, 11, 12, 0, 0, DateTimeKind.Local),
                    Prayer = PrayerId.Asr,
                    SoundKey = "adhan_default",
                    OpenAlarmScreen = true
                }
            },
            AlarmReminders = new AlarmRemindersSettings {
                DisabledBuiltInIds = new List<string> { "khushu" },
                UserItems = new List<AlarmUserReminderItem> {
                    new() {
                        Id = "user_1",
                        Text = "Test dua",
                        IsEnabled = true
                    }
                }
            },
            Qibla = new QiblaPreferences {
                HeadingMode = QiblaHeadingMode.Manual,
                ManualHeading = 127.5,
                ReadingMode = QiblaReadingMode.Fast,
                FilterMode = QiblaFilterMode.Strict
            }
        };

        service.Save(settings);
        var loaded = service.Load();

        Assert.Equal(CalculationMethod.Egypt, loaded.Method);
        Assert.Equal(Madhhab.Hanafi, loaded.Madhhab);
        Assert.Equal("Cairo", loaded.Location.City);
        Assert.Equal(0.35, loaded.Notifications.AdhanVolume, 3);
        Assert.Equal(MobilePrimaryAdhanType.Alarm, loaded.Notifications.MobilePrimaryAdhanType);
        Assert.NotNull(loaded.Notifications.PendingDeferredReminder);
        Assert.Equal(PrayerId.Asr, loaded.Notifications.PendingDeferredReminder!.Prayer);
        Assert.Equal(new DateTime(2026, 3, 11, 12, 0, 0, DateTimeKind.Local), loaded.Notifications.PendingDeferredReminder!.BasePrayerTime);
        Assert.True(loaded.Notifications.PendingDeferredReminder!.OpenAlarmScreen);
        Assert.Contains("khushu", loaded.AlarmReminders.DisabledBuiltInIds);
        Assert.Contains(loaded.AlarmReminders.UserItems, item => item.Id == "user_1" && item.Text == "Test dua" && item.IsEnabled);
        Assert.Equal(QiblaHeadingMode.Manual, loaded.Qibla.HeadingMode);
        Assert.Equal(127.5, loaded.Qibla.ManualHeading, 3);
        Assert.Equal(QiblaReadingMode.Fast, loaded.Qibla.ReadingMode);
        Assert.Equal(QiblaFilterMode.Strict, loaded.Qibla.FilterMode);
        Assert.True(loaded.OnboardingCompleted);
    }
}
