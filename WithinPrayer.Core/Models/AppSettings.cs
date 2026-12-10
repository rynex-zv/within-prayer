namespace WithinPrayer.Core.Models;

/// <summary>
/// The single persisted application model on every platform (native file store, browser IndexedDB).
/// A record so updates use `settings with { ... }` and never silently drop fields.
/// </summary>
public sealed record AppSettings {
    public LocationSettings Location { get; init; } = new LocationSettings();
    public CalculationMethod Method { get; init; } = CalculationMethod.Auto;
    public Madhhab Madhhab { get; init; } = Madhhab.Shafi;
    public HighLatitudeRule HighLatitudeRule { get; init; } = HighLatitudeRule.MiddleOfTheNight;
    public SunAngleSettings SunAngles { get; init; } = new SunAngleSettings();
    public PrayerOffsets Offsets { get; init; } = PrayerOffsets.Default;
    public FastingOffsets FastingOffsets { get; init; } = FastingOffsets.Default;
    public FastingReminderSettings FastingReminders { get; init; } = FastingReminderSettings.Default;
    public NotificationSettings Notifications { get; init; } = new NotificationSettings();
    public AlarmRemindersSettings AlarmReminders { get; init; } = new AlarmRemindersSettings();
    public QiblaPreferences Qibla { get; init; } = new QiblaPreferences();
    public ClockFormat ClockFormat { get; init; } = ClockFormat.Auto;
    public int TextScale { get; init; }
    public TasbihSettings Tasbih { get; init; } = new TasbihSettings();
    /// <summary>Qada (missed prayers) tracker: ledger, registered periods and preferences.</summary>
    public QadaSettings Qada { get; init; } = new QadaSettings();
    /// <summary>Customizable Home screen: one independent widget layout per device class.</summary>
    public HomeLayoutSettings Home { get; init; } = new HomeLayoutSettings();
    private readonly CalendarSettings? _calendar = new CalendarSettings();
    /// <summary>Occasion traditions, main calendar and occasion alerts. Never null: settings saved before it existed,
    /// or rebuilt field by field elsewhere, read as the defaults (a null here crashed the Calendar on Android).</summary>
    public CalendarSettings Calendar { get => _calendar ?? new CalendarSettings(); init => _calendar = value ?? new CalendarSettings(); }
    public string Language { get; init; } = "auto";
    public bool LanguageSelected { get; init; }
    public ThemeMode ThemeMode { get; init; } = ThemeMode.Auto;
    /// <summary>Default 6 = teal on every platform. Saved settings always contain the value, so existing installs keep theirs.</summary>
    public int AccentIndex { get; init; } = 6;
    public bool OnboardingCompleted { get; init; }
}
