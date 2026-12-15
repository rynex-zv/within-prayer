using System.Globalization;
using System.Text.Json;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>A built-in adhan recording: its file on the website (<c>adhan/&lt;FileName&gt;</c>) and its size in bytes.</summary>
public sealed record BuiltinAdhanSound(string Key, string LabelKey, string FileName, long Bytes);

/// <summary>What a host can offer for prayer alerts. Everything else about these settings is shared.</summary>
/// <param name="Platform">"web", "android", "windows" or "ios".</param>
/// <param name="BuiltinSounds">Adhan recordings offered by the host: all nine everywhere. Apps ship one light recording
/// (<see cref="BundledBuiltinKey"/>) and download the others from the website when the user asks.</param>
/// <param name="IsCustomSoundAvailable">Whether an imported sound can still be played (native checks the file exists).</param>
/// <param name="IsBuiltinOnDevice">Native apps: whether a built-in recording is on the device. Null in the browser, whose
/// interface keeps its own downloads (Cache Storage).</param>
public sealed record PrayerAlertPlatform(
    string Platform,
    IReadOnlyList<BuiltinAdhanSound> BuiltinSounds,
    Func<CustomAdhanSound, bool> IsCustomSoundAvailable,
    Func<string, bool>? IsBuiltinOnDevice = null) {
    /// <summary>The one recording every app and the web app carry; Default and every fallback play it.</summary>
    public const string BundledBuiltinKey = "adhan_builtin_01";

    // Sizes are checked against the files by AdhanDownloadCatalogTests. Big recordings are AAC (.m4a), same length.
    public static IReadOnlyList<BuiltinAdhanSound> SharedBuiltinCatalog { get; } = [
        new("adhan_builtin_01", "Sound_Builtin_1", "adhan_builtin_01.m4a", 2921874),
        new("adhan_builtin_02", "Sound_Builtin_2", "adhan_builtin_02.mp3", 369560),
        new("adhan_builtin_03", "Sound_Builtin_3", "adhan_builtin_03.mp3", 489872),
        new("adhan_builtin_04", "Sound_Builtin_4", "adhan_builtin_04.m4a", 2278219),
        new("adhan_builtin_05", "Sound_Builtin_5", "adhan_builtin_05.mp3", 2117341),
        new("adhan_builtin_06", "Sound_Builtin_6", "adhan_builtin_06.mp3", 2378528),
        new("adhan_builtin_07", "Sound_Builtin_7", "adhan_builtin_07.m4a", 2653773),
        new("adhan_builtin_08", "Sound_Builtin_8", "adhan_builtin_08.mp3", 2348776),
        new("adhan_builtin_09", "Sound_Builtin_9", "adhan_builtin_09.m4a", 2104451),
    ];

    public static PrayerAlertPlatform Browser { get; } = new("web", SharedBuiltinCatalog, _ => true);
}

/// <summary>
/// Adhan (calculation, sounds, offsets, fasting), notification and alarm-reminder settings for every platform:
/// one typed model in <see cref="AppSettings"/>, one projection per section and one validated patch per section.
/// Formerly the browser stored these sections as raw UI JSON and the native host had its own implementation.
/// </summary>
public sealed class PrayerAlertSettingsService {
    public static readonly string[] Sections = ["adhan", "notifications", "alarmReminders", "calendar"];
    private static readonly PrayerId[] AlertPrayers = [PrayerId.Fajr, PrayerId.Dhuhr, PrayerId.Asr, PrayerId.Maghrib, PrayerId.Isha];
    public const string DefaultSoundKey = "adhan_default";
    public const string SilentSoundKey = "adhan_silent";

    private readonly ISettingsRepository _settings;
    private readonly PrayerAlertPlatform _platform;

    public PrayerAlertSettingsService(ISettingsRepository settings, PrayerAlertPlatform platform) {
        _settings = settings;
        _platform = platform;
    }

    public static bool Handles(string section) => Array.IndexOf(Sections, section) >= 0;

    // Fields that a single-field update may set; anything else is rejected instead of being reported as saved.
    private static readonly IReadOnlyDictionary<string, string[]> Fields = new Dictionary<string, string[]>(StringComparer.Ordinal) {
        ["adhan"] = ["sounds", "volume", "perPrayerOverrides", "calculationMethod", "madhhab", "highLatitudeRule", "fajrAngle", "ishaAngle", "ishaMinutes",
            "offsets", "fasting", "imsakReminders", "iftarReminders", "clockFormat"],
        ["notifications"] = ["enableAdhan", "mobilePrimaryAdhanType", "vibration", "hideOnCloseWindows", "runBackgroundServiceWindows",
            "minutesBefore", "vibrationStrength", "vibrationPattern", "reminderScope", "reminderPrayer", "reminders"],
        ["alarmReminders"] = ["builtIn", "userReminders"],
        ["calendar"] = ["traditions", "main", "alerts"]
    };

    public object Snapshot(string section, string language) {
        var settings = _settings.Load();
        return section switch {
            "adhan" => Adhan(settings, language),
            "notifications" => Notifications(settings, language),
            "alarmReminders" => AlarmReminders(settings, language),
            "calendar" => CalendarSection(settings),
            _ => throw new ArgumentException($"Unknown settings section '{section}'.", nameof(section))
        };
    }

    /// <summary>`settings.update` for these sections: the whole section (field "value") or a single field.</summary>
    public object Update(string section, string field, JsonElement value, string language) {
        if (!string.Equals(field, "value", StringComparison.Ordinal) &&
            (!Fields.TryGetValue(section, out var allowed) || Array.IndexOf(allowed, field) < 0)) {
            throw new ArgumentException($"Unsupported settings patch '{section}.{field}' or invalid value shape.", nameof(field));
        }
        var patch = string.Equals(field, "value", StringComparison.Ordinal)
            ? value
            : JsonSerializer.SerializeToElement(new Dictionary<string, JsonElement> { [field] = value });
        if (patch.ValueKind != JsonValueKind.Object) throw new ArgumentException($"Settings section '{section}' requires an object value.", "value");
        var settings = _settings.Load();
        var next = Apply(section, settings, patch);
        _settings.Save(next);
        return new { ok = true, section, field, value = value.Clone(), calculated = (object?)null, projection = Snapshot(section, language) };
    }

    public static AppSettings Apply(string section, AppSettings settings, JsonElement patch) => section switch {
        "adhan" => ApplyAdhan(settings, patch),
        "notifications" => settings with { Notifications = ApplyNotifications(settings.Notifications, patch) },
        "alarmReminders" => settings with { AlarmReminders = ApplyAlarmReminders(settings.AlarmReminders, patch) },
        "calendar" => settings with { Calendar = ApplyCalendar(settings.Calendar, patch) },
        _ => throw new ArgumentException($"Unknown settings section '{section}'.", nameof(section))
    };

    // ---------------------------------------------------------------- calendar

    /// <summary>The Calendar page's settings: traditions (chosen = set by the user, may be none = common occasions only;
    /// not chosen = from the calculation method), main calendar, alerts.</summary>
    private static object CalendarSection(AppSettings settings) {
        var calendar = settings.Calendar ?? new CalendarSettings();
        return new {
            chosen = calendar.HasChosenTraditions,
            traditions = calendar.Traditions.Where(System.Enum.IsDefined).Distinct().Select(Lower).ToArray(),
            methodTradition = Lower(IslamicOccasionCatalog.TraditionOf(settings)),
            effectiveTraditions = IslamicOccasionCatalog.TraditionsOf(settings).Select(Lower).ToArray(),
            main = Lower(calendar.Main),
            alerts = Lower(calendar.Alerts)
        };
    }

    private static string Lower<T>(T value) where T : struct, System.Enum => value.ToString().ToLowerInvariant();

    private static CalendarSettings ApplyCalendar(CalendarSettings? current, JsonElement patch) {
        var next = current ?? new CalendarSettings();
        if (patch.TryGetProperty("traditions", out var traditions) && traditions.ValueKind == JsonValueKind.Null) {
            // null: back to following the calculation method.
            next = next with { Traditions = new(), TraditionsChosen = false };
        } else if (patch.TryGetProperty("traditions", out traditions)) {
            if (traditions.ValueKind != JsonValueKind.Array) throw new ArgumentException("calendar.traditions must be a list.", "value");
            var list = new List<OccasionTradition>();
            foreach (var item in traditions.EnumerateArray()) {
                if (item.ValueKind != JsonValueKind.String || !System.Enum.TryParse<OccasionTradition>(item.GetString(), true, out var tradition) || !System.Enum.IsDefined(tradition)) {
                    throw new ArgumentException($"Unknown occasion tradition '{item}'.", "value");
                }
                if (!list.Contains(tradition)) list.Add(tradition);
            }
            next = next with { Traditions = list, TraditionsChosen = true };
        }
        if (patch.TryGetProperty("main", out var main)) next = next with { Main = ParseEnum<MainCalendar>(main, "calendar.main") };
        if (patch.TryGetProperty("alerts", out var alerts)) next = next with { Alerts = ParseEnum<OccasionAlertMode>(alerts, "calendar.alerts") };
        return next;
    }

    private static T ParseEnum<T>(JsonElement value, string name) where T : struct, System.Enum =>
        value.ValueKind == JsonValueKind.String && System.Enum.TryParse<T>(value.GetString(), true, out var parsed) && System.Enum.IsDefined(parsed)
            ? parsed
            : throw new ArgumentException($"Invalid {name} '{value}'.", "value");

    // ---------------------------------------------------------------- projections

    private object Adhan(AppSettings settings, string language) {
        string T(string key) => WebCatalog.Translate(language, key);
        var notifications = settings.Notifications;
        var effectiveAngles = CalculationMethodPresetCatalog.EffectiveSunAngles(settings);
        var options = SoundOptions(notifications, language);
        var selected = options.Any(option => Same(option.Id, notifications.SoundKey)) ? notifications.SoundKey : DefaultSoundKey;
        return new {
            sounds = options.Select(option => new {
                id = option.Id,
                label = option.Label,
                selected = Same(option.Id, selected),
                isCustom = option.IsCustom,
                canPreview = !Same(option.Id, SilentSoundKey) && option.DownloadBytes == 0,
                needsDownload = option.DownloadBytes > 0,
                downloadBytes = option.DownloadBytes,
                isDownloaded = option.IsDownloaded
            }).ToArray(),
            volume = (int)Math.Round(notifications.AdhanVolume * 100),
            calculationEngine = WebPrayerMonthFactory.EngineId,
            calculationEngines = new[] { new { id = WebPrayerMonthFactory.EngineId, label = T("calculationEngine_SharedCoreAdhan") } },
            calculationMethod = settings.Method.ToString(),
            calculationMethods = CalculationMethodPresetCatalog.SupportedMethods.Select(method => new { id = method.ToString(), label = T($"method_{method}") }).ToArray(),
            madhhab = settings.Madhhab.ToString(),
            madhhabs = new[] { Madhhab.Shafi, Madhhab.Maliki, Madhhab.Hanbali, Madhhab.Hanafi }
                .Select(value => new { id = value.ToString(), label = T($"madhhab_{value}") }).ToArray(),
            highLatitudeRule = settings.HighLatitudeRule.ToString(),
            highLatitudeRules = new[] { HighLatitudeRule.MiddleOfTheNight, HighLatitudeRule.SeventhOfTheNight, HighLatitudeRule.TwilightAngle }
                .Select(value => new { id = value.ToString(), label = T($"highLatitude_{value}") }).ToArray(),
            fajrAngle = effectiveAngles.Fajr,
            ishaAngle = effectiveAngles.Isha,
            // Isha as minutes after Maghrib; 0 = by the Isha angle.
            ishaMinutes = effectiveAngles.IshaMinutesAfterMaghrib,
            angleLimits = new {
                fajrMin = SunAngleSettings.MinFajrAngle, fajrMax = SunAngleSettings.MaxFajrAngle,
                ishaMin = SunAngleSettings.MinIshaAngle, ishaMax = SunAngleSettings.MaxIshaAngle,
                ishaMinutesMin = SunAngleSettings.MinIshaMinutesAfterMaghrib, ishaMinutesMax = SunAngleSettings.MaxIshaMinutesAfterMaghrib
            },
            isCustomMethod = settings.Method == CalculationMethod.Custom,
            offsets = new {
                fajr = settings.Offsets.Fajr,
                sunrise = settings.Offsets.Sunrise,
                dhuhr = settings.Offsets.Dhuhr,
                asr = settings.Offsets.Asr,
                maghrib = settings.Offsets.Maghrib,
                isha = settings.Offsets.Isha,
                imsak = settings.Offsets.Imsak
            },
            clockFormat = ClockFormatName(settings.ClockFormat),
            clockFormats = new[] {
                new { id = "auto", label = T("Clock_Auto") },
                new { id = "12h", label = T("Clock_12h") },
                new { id = "24h", label = T("Clock_24h") }
            },
            fasting = new { iftarDelay = settings.FastingOffsets.IftarDelayMinutes, imsakAdvance = settings.FastingOffsets.ImsakAdvanceMinutes },
            imsakReminders = MinuteReminders(settings.FastingReminders.ImsakRemindersMinutes, language),
            iftarReminders = MinuteReminders(settings.FastingReminders.IftarRemindersMinutes, language),
            reminderUnits = ReminderUnits(language),
            reminderDirections = ReminderDirections(language),
            perPrayerOverrides = AlertPrayers.Select(prayer => {
                var configured = notifications.PrayerOverrides.FirstOrDefault(item => item.Prayer == prayer);
                return new {
                    prayer = prayer.ToString(),
                    label = T($"prayer_{prayer}"),
                    soundId = configured?.SoundKey ?? "default",
                    vibration = configured?.EnableVibration switch { false => "none", true => "enabled", _ => "default" },
                    mode = ModeName(configured?.Mode ?? PrayerAlertMode.Adhan)
                };
            }).ToArray(),
            vibrationOverrideOptions = new[] {
                new { id = "default", label = T("useGlobal") },
                new { id = "enabled", label = T("PermissionStatus_Enabled") },
                new { id = "none", label = T("PermissionStatus_Disabled") }
            }
        };
    }

    private object Notifications(AppSettings settings, string language) {
        string T(string key) => WebCatalog.Translate(language, key);
        var notifications = settings.Notifications;
        var culture = CultureInfo.GetCultureInfo(language);
        var reminderItems = (notifications.ReminderItems.Count > 0
                ? notifications.ReminderItems
                : notifications.ReminderOffsetsMinutes.Select(minutes => new AdhanReminderItem { OffsetMinutes = minutes }))
            .ToList();
        return new {
            showWindowsControls = _platform.Platform == "windows",
            enableAdhan = notifications.EnableAdhan,
            mobilePrimaryAdhanType = notifications.MobilePrimaryAdhanType.ToString(),
            hideOnCloseWindows = notifications.HideOnCloseOnWindows,
            showLockScreenStatus = _platform.Platform == "android",
            lockScreenStatus = notifications.NextPrayerOnLockScreen,
            runBackgroundServiceWindows = notifications.RunBackgroundServiceOnWindows,
            vibration = notifications.EnableVibration,
            vibrationStrength = notifications.VibrationStrength switch { VibrationStrength.Low => "Light", VibrationStrength.High => "Strong", _ => "Medium" },
            vibrationPattern = notifications.VibrationPattern switch { VibrationPattern.Short => "Default", VibrationPattern.Long => "Heartbeat", _ => "Pulse" },
            minutesBefore = notifications.MinutesBefore,
            reminderScope = notifications.ReminderScope.ToString(),
            reminderPrayer = notifications.ReminderPrayer.ToString(),
            reminderScopes = new[] {
                new { id = AdhanReminderScope.All.ToString(), label = T("reminder_All") },
                new { id = AdhanReminderScope.SpecificPrayer.ToString(), label = T("Reminder_Specific") }
            },
            reminderPrayers = AlertPrayers.Select(prayer => new { id = prayer.ToString(), label = T($"prayer_{prayer}") }).ToArray(),
            reminderAlertTypes = new[] { AdhanReminderAlertType.Adhan, AdhanReminderAlertType.Notification, AdhanReminderAlertType.Silent, AdhanReminderAlertType.Alarm }
                .Select(type => new { id = type.ToString(), label = T($"reminderType_{type}") }).ToArray(),
            reminderUnits = ReminderUnits(language),
            reminderDirections = ReminderDirections(language),
            reminders = reminderItems.Select((item, index) => new {
                id = index.ToString(CultureInfo.InvariantCulture),
                offsetMinutes = item.OffsetMinutes,
                value = ReminderDisplayValue(item.OffsetMinutes),
                unit = ReminderDisplayUnit(item.OffsetMinutes),
                direction = item.OffsetMinutes < 0 ? "after" : "before",
                alertType = item.AlertType.ToString(),
                label = ReminderLabel(item.OffsetMinutes, item.AlertType, language)
            }).ToArray(),
            pendingDeferredReminder = notifications.PendingDeferredReminder is { } pending
                ? new {
                    prayer = T($"prayer_{pending.Prayer}"),
                    notifyTime = pending.NotifyTime.ToString("g", culture),
                    openAlarmScreen = pending.OpenAlarmScreen,
                    label = string.Format(culture, T("PendingDeferredReminderFormat"), T($"prayer_{pending.Prayer}"), pending.NotifyTime.ToString("g", culture))
                }
                : null
        };
    }

    private static object AlarmReminders(AppSettings settings, string language) {
        var reminders = settings.AlarmReminders;
        return new {
            builtIn = WebCatalog.BuiltInAlarmReminderIds(language)
                .Select(id => new { id, text = WebCatalog.AlarmReminderText(language, id), enabled = !reminders.DisabledBuiltInIds.Contains(id) })
                .ToArray(),
            userRemindersEnabled = reminders.UserItems.Any(item => item.IsEnabled),
            userReminders = reminders.UserItems.Select(item => new { id = item.Id, text = item.Text, enabled = item.IsEnabled }).ToArray()
        };
    }

    private sealed record SoundOption(string Id, string Label, bool IsCustom, long DownloadBytes = 0, bool IsDownloaded = false);

    private IReadOnlyList<SoundOption> SoundOptions(NotificationSettings notifications, string language) {
        var options = new List<SoundOption> {
            new(DefaultSoundKey, WebCatalog.Translate(language, "Sound_Default"), false),
            new(SilentSoundKey, WebCatalog.Translate(language, "Sound_Silent"), false)
        };
        options.AddRange(_platform.BuiltinSounds.Select(sound => new SoundOption(sound.Key, WebCatalog.Translate(language, sound.LabelKey), false,
            _platform.IsBuiltinOnDevice is { } onDevice && !onDevice(sound.Key) ? sound.Bytes : 0,
            _platform.IsBuiltinOnDevice is { } present && present(sound.Key) && sound.Key != PrayerAlertPlatform.BundledBuiltinKey)));
        options.AddRange(notifications.CustomSounds
            .Where(sound => !string.IsNullOrWhiteSpace(sound.Key) && _platform.IsCustomSoundAvailable(sound))
            .Select(sound => new SoundOption(sound.Key, sound.Name, true)));
        return options;
    }

    // ---------------------------------------------------------------- patches (validated)

    private static AppSettings ApplyAdhan(AppSettings settings, JsonElement payload) {
        var notifications = settings.Notifications;
        if (TryArray(payload, "sounds", out var sounds)) {
            // The sound list sent back by the UI is authoritative for imported sounds: new custom entries are
            // registered (browser import), missing ones are dropped (removal). Built-in sounds are not stored.
            var custom = new List<CustomAdhanSound>();
            foreach (var sound in sounds.EnumerateArray()) {
                if (!Bool(sound, "isCustom", false)) continue;
                var id = String(sound, "id");
                if (string.IsNullOrWhiteSpace(id)) continue;
                var existing = notifications.CustomSounds.FirstOrDefault(item => Same(item.Key, id));
                custom.Add(existing ?? new CustomAdhanSound { Key = id, Name = String(sound, "label") ?? id, FileName = "" });
            }
            notifications = notifications with { CustomSounds = custom, SoundKey = SelectedSound(sounds) ?? notifications.SoundKey };
        }

        notifications = notifications with {
            AdhanVolume = Math.Clamp(Int(payload, "volume", (int)Math.Round(notifications.AdhanVolume * 100)) / 100.0, 0, 1),
            PrayerOverrides = PrayerOverrides(notifications.PrayerOverrides, payload)
        };

        return settings with {
            Method = Enum(String(payload, "calculationMethod"), settings.Method),
            Madhhab = Enum(String(payload, "madhhab"), settings.Madhhab),
            HighLatitudeRule = Enum(String(payload, "highLatitudeRule"), settings.HighLatitudeRule),
            SunAngles = new SunAngleSettings {
                Fajr = Double(payload, "fajrAngle", settings.SunAngles.Fajr),
                Isha = Double(payload, "ishaAngle", settings.SunAngles.Isha),
                IshaMinutesAfterMaghrib = Int(payload, "ishaMinutes", settings.SunAngles.IshaMinutesAfterMaghrib)
            }.Clamped(), // out-of-range values are brought to the nearest limit, never stored as typed
            Offsets = TryObject(payload, "offsets", out var offsets) ? new PrayerOffsets {
                Fajr = Int(offsets, "fajr", settings.Offsets.Fajr),
                Sunrise = Int(offsets, "sunrise", settings.Offsets.Sunrise),
                Dhuhr = Int(offsets, "dhuhr", settings.Offsets.Dhuhr),
                Asr = Int(offsets, "asr", settings.Offsets.Asr),
                Maghrib = Int(offsets, "maghrib", settings.Offsets.Maghrib),
                Isha = Int(offsets, "isha", settings.Offsets.Isha),
                Imsak = Int(offsets, "imsak", settings.Offsets.Imsak)
            } : settings.Offsets,
            FastingOffsets = TryObject(payload, "fasting", out var fasting) ? new FastingOffsets {
                IftarDelayMinutes = Int(fasting, "iftarDelay", settings.FastingOffsets.IftarDelayMinutes),
                ImsakAdvanceMinutes = Int(fasting, "imsakAdvance", settings.FastingOffsets.ImsakAdvanceMinutes)
            } : settings.FastingOffsets,
            FastingReminders = new FastingReminderSettings {
                ImsakRemindersMinutes = ReminderMinutes(payload, "imsakReminders", settings.FastingReminders.ImsakRemindersMinutes),
                IftarRemindersMinutes = ReminderMinutes(payload, "iftarReminders", settings.FastingReminders.IftarRemindersMinutes)
            },
            Notifications = notifications,
            ClockFormat = ParseClockFormat(String(payload, "clockFormat"), settings.ClockFormat)
        };
    }

    private static NotificationSettings ApplyNotifications(NotificationSettings current, JsonElement payload) {
        var reminderItems = ReminderItems(payload, current.ReminderItems);
        return current with {
            EnableAdhan = Bool(payload, "enableAdhan", current.EnableAdhan),
            MobilePrimaryAdhanType = String(payload, "mobilePrimaryAdhanType")?.ToLowerInvariant() switch {
                "full" or "alarm" => MobilePrimaryAdhanType.Alarm,
                "notification" or "adhannotification" => MobilePrimaryAdhanType.AdhanNotification,
                null or "" => current.MobilePrimaryAdhanType,
                var other => throw new ArgumentException($"Invalid primary Adhan type: '{other}'.", "mobilePrimaryAdhanType")
            },
            EnableVibration = Bool(payload, "vibration", current.EnableVibration),
            HideOnCloseOnWindows = Bool(payload, "hideOnCloseWindows", current.HideOnCloseOnWindows),
            NextPrayerOnLockScreen = Bool(payload, "lockScreenStatus", current.NextPrayerOnLockScreen),
            RunBackgroundServiceOnWindows = Bool(payload, "runBackgroundServiceWindows", current.RunBackgroundServiceOnWindows),
            MinutesBefore = Int(payload, "minutesBefore", current.MinutesBefore),
            VibrationStrength = String(payload, "vibrationStrength") switch {
                "Light" => VibrationStrength.Low,
                "Strong" => VibrationStrength.High,
                var other => Enum(other, current.VibrationStrength)
            },
            VibrationPattern = String(payload, "vibrationPattern") switch {
                "Default" => VibrationPattern.Short,
                "Heartbeat" => VibrationPattern.Long,
                var other => Enum(other, current.VibrationPattern)
            },
            ReminderScope = Enum(String(payload, "reminderScope"), current.ReminderScope),
            ReminderPrayer = Enum(String(payload, "reminderPrayer"), current.ReminderPrayer),
            ReminderItems = reminderItems,
            ReminderOffsetsMinutes = reminderItems.Select(item => item.OffsetMinutes).ToList()
        };
    }

    private static AlarmRemindersSettings ApplyAlarmReminders(AlarmRemindersSettings current, JsonElement payload) {
        var disabled = new List<string>();
        if (TryArray(payload, "builtIn", out var builtIn)) {
            foreach (var item in builtIn.EnumerateArray()) {
                var id = String(item, "id");
                if (!string.IsNullOrWhiteSpace(id) && !Bool(item, "enabled", true)) disabled.Add(id);
            }
        } else {
            disabled.AddRange(current.DisabledBuiltInIds);
        }

        var users = new List<AlarmUserReminderItem>();
        if (TryArray(payload, "userReminders", out var userReminders)) {
            foreach (var item in userReminders.EnumerateArray()) {
                var text = String(item, "text");
                if (string.IsNullOrWhiteSpace(text)) continue;
                users.Add(new AlarmUserReminderItem {
                    Id = String(item, "id") ?? Guid.NewGuid().ToString("N"),
                    Text = text,
                    IsEnabled = Bool(item, "enabled", true)
                });
            }
        } else {
            users.AddRange(current.UserItems);
        }

        return current with { DisabledBuiltInIds = disabled, UserItems = users };
    }

    private static string ModeName(PrayerAlertMode mode) => mode switch {
        PrayerAlertMode.Vibrate => "vibrate",
        PrayerAlertMode.Off => "off",
        _ => "adhan"
    };

    private static IReadOnlyList<AdhanPrayerOverride> PrayerOverrides(IReadOnlyList<AdhanPrayerOverride> current, JsonElement payload) {
        if (!TryArray(payload, "perPrayerOverrides", out var overrides)) return current;
        var result = new List<AdhanPrayerOverride>();
        foreach (var item in overrides.EnumerateArray()) {
            var prayerName = String(item, "prayer") ?? String(item, "id") ?? "";
            if (!System.Enum.TryParse<PrayerId>(prayerName, ignoreCase: true, out var prayer) || !System.Enum.IsDefined(prayer)) {
                throw new ArgumentException($"Invalid prayer override target: '{prayerName}'.", "perPrayerOverrides");
            }
            var vibration = String(item, "vibration");
            if (vibration is not null && vibration is not ("none" or "default" or "custom" or "enabled")) {
                throw new ArgumentException($"Invalid prayer override vibration: '{vibration}'.", "perPrayerOverrides");
            }
            var sound = String(item, "soundId");
            var mode = String(item, "mode") switch {
                null or "adhan" => PrayerAlertMode.Adhan,
                "vibrate" => PrayerAlertMode.Vibrate,
                "off" => PrayerAlertMode.Off,
                var other => throw new ArgumentException($"Invalid prayer alert mode: '{other}'.", "perPrayerOverrides")
            };
            result.Add(new AdhanPrayerOverride {
                Prayer = prayer,
                SoundKey = string.Equals(sound, "default", StringComparison.OrdinalIgnoreCase) ? null : sound,
                EnableVibration = vibration switch { "none" => false, "default" or null => null, _ => true },
                Mode = mode
            });
        }
        return result;
    }

    private static List<AdhanReminderItem> ReminderItems(JsonElement payload, IReadOnlyList<AdhanReminderItem> fallback) {
        if (!TryArray(payload, "reminders", out var reminders)) return fallback.ToList();
        var result = new List<AdhanReminderItem>();
        foreach (var reminder in reminders.EnumerateArray()) {
            var minutes = ReminderOffset(reminder, Int(reminder, "value", Int(reminder, "offsetMinutes", 0)), "reminders");
            if (minutes == 0) continue;
            result.Add(new AdhanReminderItem { OffsetMinutes = minutes, AlertType = Enum(String(reminder, "alertType"), AdhanReminderAlertType.Adhan) });
        }
        return result;
    }

    private static List<int> ReminderMinutes(JsonElement payload, string property, IReadOnlyList<int> fallback) {
        if (!TryArray(payload, property, out var reminders)) return fallback.ToList();
        return reminders.EnumerateArray()
            .Select(reminder => ReminderOffset(reminder, Int(reminder, "value", 0), property))
            .Where(minutes => minutes != 0)
            .ToList();
    }

    /// <summary>value + unit (minute/hour) + direction (before/after) → signed minutes (after = negative).</summary>
    private static int ReminderOffset(JsonElement reminder, int rawValue, string property) {
        var value = Math.Max(0, rawValue);
        if (value == 0) return 0;
        var unit = String(reminder, "unit");
        if (unit is not null && !Same(unit, "minute") && !Same(unit, "hour")) throw new ArgumentException($"Invalid reminder unit: '{unit}'.", property);
        var direction = String(reminder, "direction");
        if (direction is not null && !Same(direction, "before") && !Same(direction, "after")) throw new ArgumentException($"Invalid reminder direction: '{direction}'.", property);
        var minutes = Same(unit, "hour") ? value * 60 : value;
        return Same(direction, "after") ? -minutes : minutes;
    }

    private static string? SelectedSound(JsonElement sounds) {
        foreach (var sound in sounds.EnumerateArray()) {
            if (Bool(sound, "selected", false)) return String(sound, "id");
        }
        return null;
    }

    // ---------------------------------------------------------------- shared formatting

    private static object[] MinuteReminders(IReadOnlyList<int> minutes, string language) =>
        minutes.Select((minute, index) => (object)new {
            id = index.ToString(CultureInfo.InvariantCulture),
            offsetMinutes = minute,
            value = ReminderDisplayValue(minute),
            unit = ReminderDisplayUnit(minute),
            direction = minute < 0 ? "after" : "before",
            label = ReminderLabel(minute, null, language)
        }).ToArray();

    private static object[] ReminderUnits(string language) => [
        new { id = "minute", label = WebCatalog.Translate(language, "minutes") },
        new { id = "hour", label = WebCatalog.Translate(language, "hours") }
    ];

    private static object[] ReminderDirections(string language) => [
        new { id = "before", label = WebCatalog.Translate(language, "before") },
        new { id = "after", label = WebCatalog.Translate(language, "after") }
    ];

    private static int ReminderDisplayValue(int minutes) {
        var abs = Math.Abs(minutes);
        return abs >= 60 && abs % 60 == 0 ? abs / 60 : abs;
    }

    private static string ReminderDisplayUnit(int minutes) {
        var abs = Math.Abs(minutes);
        return abs >= 60 && abs % 60 == 0 ? "hour" : "minute";
    }

    private static string ReminderLabel(int minutes, AdhanReminderAlertType? alertType, string language) {
        string T(string key) => WebCatalog.Translate(language, key);
        var text = $"{ReminderDisplayValue(minutes)} {(ReminderDisplayUnit(minutes) == "hour" ? T("hours") : T("minutes"))} {(minutes < 0 ? T("after") : T("before"))}";
        return alertType is { } type ? $"{text} - {T($"reminderType_{type}")}" : text;
    }

    public static string ClockFormatName(ClockFormat format) => format switch {
        ClockFormat.TwentyFourHour => "24h",
        ClockFormat.TwelveHour => "12h",
        _ => "auto"
    };

    public static ClockFormat ParseClockFormat(string? value, ClockFormat fallback) => value?.ToLowerInvariant() switch {
        "12h" => ClockFormat.TwelveHour,
        "24h" => ClockFormat.TwentyFourHour,
        "auto" => ClockFormat.Auto,
        null or "" => fallback,
        _ => throw new ArgumentException($"Invalid clock format: '{value}'.", "clockFormat")
    };

    // ---------------------------------------------------------------- strict JSON readers

    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static string? String(JsonElement payload, string name) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new ArgumentException($"Invalid '{name}': expected a string.", name);
    }

    private static int Int(JsonElement payload, string name, int fallback) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value)) return fallback;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)) return number;
        throw new ArgumentException($"Invalid '{name}': expected an integer.", name);
    }

    private static double Double(JsonElement payload, string name, double fallback) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value)) return fallback;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number)
            ? number
            : throw new ArgumentException($"Invalid '{name}': expected a finite number.", name);
    }

    private static bool Bool(JsonElement payload, string name, bool fallback) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value)) return fallback;
        return value.ValueKind switch {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
            _ => throw new ArgumentException($"Invalid '{name}': expected a boolean.", name)
        };
    }

    private static bool TryObject(JsonElement payload, string name, out JsonElement value) {
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out value)) {
            return value.ValueKind == JsonValueKind.Object ? true : throw new ArgumentException($"Invalid '{name}': expected an object.", name);
        }
        value = default;
        return false;
    }

    private static bool TryArray(JsonElement payload, string name, out JsonElement value) {
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out value)) {
            return value.ValueKind == JsonValueKind.Array ? true : throw new ArgumentException($"Invalid '{name}': expected an array.", name);
        }
        value = default;
        return false;
    }

    private static TEnum Enum<TEnum>(string? value, TEnum fallback) where TEnum : struct, System.Enum {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        return System.Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed) && System.Enum.IsDefined(parsed)
            ? parsed
            : throw new ArgumentException($"Invalid {typeof(TEnum).Name}: '{value}'.", typeof(TEnum).Name);
    }
}
