using AdhanCalculationMethod = Batoulapps.Adhan.CalculationMethod;
using AdhanHighLatitudeRule = Batoulapps.Adhan.HighLatitudeRule;
using AdhanMadhab = Batoulapps.Adhan.Madhab;
using Batoulapps.Adhan;
using Batoulapps.Adhan.Internal;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// The single deterministic prayer-time engine used by WebAssembly, Windows,
/// Android, and every other host. Keep platform transport out of this class.
/// </summary>
public sealed class WebPrayerMonthFactory {
    public const string EngineId = "SharedCoreAdhan";

    // Computed days, keyed by every input BuildDay reads. The calendar alone computes ~45 days per call (16-22 ms in
    // interpreted WebAssembly); navigating months, reopening Today and widgets all reuse them. PrayerDay is
    // immutable, so sharing instances is safe. null = polar day (no times).
    private static readonly Dictionary<string, PrayerDay?> DayCache = new(StringComparer.Ordinal);
    private static readonly Lock DayCacheGate = new();
    private const int DayCacheLimit = 1500;

    public PrayerMonth BuildMonth(AppSettings settings, int year, int month) {
        return new PrayerMonth {
            Year = year,
            Month = month,
            LocationKey = $"{settings.Location.Latitude:F4},{settings.Location.Longitude:F4}",
            MethodKey = $"{EngineId}-{ResolveMethod(settings)}-{settings.Madhhab}-{settings.HighLatitudeRule}",
            FetchedOnUtc = DateTime.UtcNow,
            // Polar days have no prayer times; they are left out so the remaining days are still scheduled.
            Days = Enumerable.Range(1, DateTime.DaysInMonth(year, month))
                .Select(day => TryBuildDay(settings, new DateOnly(year, month, day)))
                .OfType<PrayerDay>()
                .ToArray()
        };
    }

    /// <summary>The day, or null when the sun does not rise or set there on that date (see <see cref="PrayerTimesUnavailableException"/>).</summary>
    public PrayerDay? TryBuildDay(AppSettings settings, DateOnly date) {
        try {
            return BuildDay(settings, date);
        } catch (PrayerTimesUnavailableException) {
            return null;
        }
    }

    private static string DayKey(AppSettings settings, DateOnly date, Models.CalculationMethod method) {
        var l = settings.Location;
        var o = settings.Offsets;
        var a = settings.SunAngles.Clamped();
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{date:yyyy-MM-dd}|{l.Latitude:R}|{l.Longitude:R}|{l.TimeZoneId}|{method}|{settings.Madhhab}|{settings.HighLatitudeRule}|{a.Fajr:R},{a.Isha:R},{a.IshaMinutesAfterMaghrib}|{o.Imsak},{o.Fajr},{o.Sunrise},{o.Dhuhr},{o.Asr},{o.Maghrib},{o.Isha}");
    }

    /// <summary>A day without prayer times (only its date and Hijri date), for calendars that show polar days.</summary>
    public PrayerDay UnavailableDay(AppSettings settings, DateOnly date) => new() {
        Date = date,
        TimeZoneId = ResolveTimeZone(settings.Location.TimeZoneId),
        Hijri = BuildHijri(date).Value
    };

    public PrayerDay BuildDay(AppSettings settings, DateOnly date) {
        if (!IsValidCoordinate(settings.Location.Latitude, settings.Location.Longitude)) {
            throw new InvalidOperationException("Location is missing or invalid. Enable GPS or set a manual city.");
        }
        var key = DayKey(settings, date, ResolveMethod(settings));
        lock (DayCacheGate) {
            if (DayCache.TryGetValue(key, out var cached)) return cached ?? throw new PrayerTimesUnavailableException(date);
        }
        PrayerDay? result;
        try {
            result = ComputeDay(settings, date);
        } catch (PrayerTimesUnavailableException) {
            result = null;
        }
        lock (DayCacheGate) {
            if (DayCache.Count >= DayCacheLimit) DayCache.Clear();
            DayCache[key] = result;
        }
        return result ?? throw new PrayerTimesUnavailableException(date);
    }

    private PrayerDay ComputeDay(AppSettings settings, DateOnly date) {
        var coordinates = new Coordinates(settings.Location.Latitude, settings.Location.Longitude);
        var parameters = BuildParameters(settings);
        var calculated = new Batoulapps.Adhan.PrayerTimes(
            coordinates,
            new DateComponents(date.Year, date.Month, date.Day),
            parameters);
        // The engine returns DateTime.MinValue when the sun never reaches the required angle (polar day/night).
        if (calculated.Fajr == default || calculated.Sunrise == default || calculated.Dhuhr == default ||
            calculated.Asr == default || calculated.Maghrib == default || calculated.Isha == default) {
            throw new PrayerTimesUnavailableException(date);
        }
        var timeZone = ResolveTimeZone(settings.Location.TimeZoneId);
        // Convert every astronomical instant independently. A single noon
        // offset is wrong on daylight-saving transition days: Fajr can occur
        // before the clock change while Dhuhr occurs after it.
        DateTime Local(DateTime utc) => LocationClock.FromUtc(utc, timeZone);
        var baseFajr = Local(calculated.Fajr);
        var resolvedMethod = ResolveMethod(settings);
        var baseMaghribUtc = resolvedMethod switch {
            Models.CalculationMethod.Jafari => CalculateAngleTimeUtc(coordinates, date, 4.0),
            Models.CalculationMethod.Tehran => CalculateAngleTimeUtc(coordinates, date, 4.5),
            _ => calculated.Maghrib
        };
        var hijri = BuildHijri(date);
        var ramadanIshaAdjustment = resolvedMethod == Models.CalculationMethod.UmmAlQura && hijri.MonthNumber == 9
            ? 30
            : 0;
        return new PrayerDay {
            Date = date,
            TimeZoneId = timeZone,
            Hijri = hijri.Value,
            Timings = new WithinPrayer.Core.Models.PrayerTimings {
                // PrayerDay stores the base Imsak clock. The user-configured
                // fasting advance is applied by FastingSnapshotFactory exactly once.
                Imsak = baseFajr.AddMinutes(settings.Offsets.Imsak),
                Fajr = baseFajr.AddMinutes(settings.Offsets.Fajr),
                Sunrise = Local(calculated.Sunrise).AddMinutes(settings.Offsets.Sunrise),
                Dhuhr = Local(calculated.Dhuhr).AddMinutes(settings.Offsets.Dhuhr),
                Asr = Local(calculated.Asr).AddMinutes(settings.Offsets.Asr),
                Maghrib = Local(baseMaghribUtc).AddMinutes(settings.Offsets.Maghrib),
                Isha = Local(calculated.Isha).AddMinutes(settings.Offsets.Isha + ramadanIshaAdjustment)
            }
        };
    }

    private static CalculationParameters BuildParameters(AppSettings settings) {
        var method = AppInputContract.RequiredEnum(ResolveMethod(settings), "calculationMethod");
        var parameters = method switch {
            Models.CalculationMethod.Karachi => AdhanCalculationMethod.KARACHI.GetParameters(),
            Models.CalculationMethod.Isna => AdhanCalculationMethod.NORTH_AMERICA.GetParameters(),
            Models.CalculationMethod.MuslimWorldLeague => AdhanCalculationMethod.MUSLIM_WORLD_LEAGUE.GetParameters(),
            Models.CalculationMethod.UmmAlQura => AdhanCalculationMethod.UMM_AL_QURA.GetParameters(),
            Models.CalculationMethod.Egypt => AdhanCalculationMethod.EGYPTIAN.GetParameters(),
            Models.CalculationMethod.Kuwait => AdhanCalculationMethod.KUWAIT.GetParameters(),
            Models.CalculationMethod.Qatar => AdhanCalculationMethod.QATAR.GetParameters(),
            Models.CalculationMethod.Singapore => AdhanCalculationMethod.SINGAPORE.GetParameters(),
            Models.CalculationMethod.Moonsighting => AdhanCalculationMethod.MOON_SIGHTING_COMMITTEE.GetParameters(),
            Models.CalculationMethod.Dubai => AdhanCalculationMethod.DUBAI.GetParameters(),
            Models.CalculationMethod.Jafari => Angles(16, 14),
            Models.CalculationMethod.Tehran => Angles(17.7, 14),
            Models.CalculationMethod.Custom => CustomUserParameters(settings.SunAngles.Clamped()),
            _ => CustomParameters(method)
        };
        parameters.Madhab = settings.Madhhab == Madhhab.Hanafi ? AdhanMadhab.HANAFI : AdhanMadhab.SHAFI;
        parameters.HighLatitudeRule = AppInputContract.RequiredEnum(settings.HighLatitudeRule, "highLatitudeRule") switch {
            Models.HighLatitudeRule.SeventhOfTheNight => AdhanHighLatitudeRule.SEVENTH_OF_THE_NIGHT,
            Models.HighLatitudeRule.TwilightAngle => AdhanHighLatitudeRule.TWILIGHT_ANGLE,
            Models.HighLatitudeRule.MiddleOfTheNight => AdhanHighLatitudeRule.MIDDLE_OF_THE_NIGHT,
            _ => throw new InvalidOperationException("Unreachable high-latitude rule.")
        };
        return parameters;
    }

    private static CalculationParameters CustomParameters(Models.CalculationMethod method) {
        return method switch {
            Models.CalculationMethod.Gulf => Interval(19.5, 90),
            Models.CalculationMethod.France => Angles(12, 12),
            Models.CalculationMethod.Turkey => Angles(18, 17),
            Models.CalculationMethod.Russia => Angles(16, 15),
            // Malaysia's national 2019 decision changed Subuh from 20° to 18°.
            Models.CalculationMethod.Jakim => Angles(18, 18),
            Models.CalculationMethod.FcnaCanada => Angles(13, 13),
            Models.CalculationMethod.Tunisia => Angles(18, 18),
            Models.CalculationMethod.Algeria => Angles(18, 17),
            Models.CalculationMethod.Kemenag => Angles(20, 18),
            Models.CalculationMethod.Morocco => Angles(19, 17),
            Models.CalculationMethod.Portugal => WithMaghribAdjustment(Interval(18, 77), 3),
            Models.CalculationMethod.Jordan => WithMaghribAdjustment(Angles(18, 18), 5),
            _ => throw new ArgumentOutOfRangeException(nameof(method), method,
                "The selected calculation method is not supported by the shared calculation engine.")
        };
    }

    private static CalculationParameters Angles(double fajr, double isha) =>
        new(fajr, isha, AdhanCalculationMethod.OTHER);

    private static CalculationParameters CustomUserParameters(SunAngleSettings angles) =>
        angles.IshaMinutesAfterMaghrib > 0
            ? Interval(angles.Fajr, angles.IshaMinutesAfterMaghrib)
            : new CalculationParameters(angles.Fajr, angles.Isha, AdhanCalculationMethod.OTHER);

    private static CalculationParameters Interval(double fajr, int ishaMinutes) =>
        new(fajr, ishaMinutes, AdhanCalculationMethod.OTHER);

    private static CalculationParameters WithMaghribAdjustment(CalculationParameters parameters, int minutes) {
        parameters.Adjustments.Maghrib = minutes;
        return parameters;
    }

    private static DateTime CalculateAngleTimeUtc(Coordinates coordinates, DateOnly date, double angleBelowHorizon) {
        // Adhan .NET 0.9 predates the Maghrib-angle parameter supported by the
        // other Batoulapps Adhan implementations. SolarTime is the same
        // astronomical engine used by PrayerTimes, so calculate only the
        // missing evening hour angle here rather than substituting sunset.
        var utcDate = DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
        var decimalHours = new SolarTime(utcDate, coordinates).HourAngle(-angleBelowHorizon, afterTransit: true);
        if (!double.IsFinite(decimalHours)) {
            throw new PrayerTimesUnavailableException(date);
        }

        return utcDate.AddHours(decimalHours).Round(TimeSpan.FromMinutes(1));
    }

    private static Models.CalculationMethod ResolveMethod(AppSettings settings) =>
        settings.Method == Models.CalculationMethod.Auto
            ? MethodResolver.ResolveRequired(settings.Location.CountryCode, settings.Location.TimeZoneId)
            : settings.Method;

    private static string ResolveTimeZone(string id) {
        if (string.IsNullOrWhiteSpace(id)) {
            throw new ArgumentException("Location time-zone ID is required; the device time zone will not be substituted.", nameof(id));
        }

        try {
            return LocationClock.IsKnown(id) ? id : throw new TimeZoneNotFoundException(id);
        } catch (TimeZoneNotFoundException exception) {
            throw new ArgumentException($"Unknown location time-zone ID '{id}'.", nameof(id), exception);
        } catch (InvalidTimeZoneException exception) {
            throw new ArgumentException($"Invalid location time-zone data for '{id}'.", nameof(id), exception);
        }
    }

    private static (HijriDate Value, int MonthNumber) BuildHijri(DateOnly date) {
        var calendar = new System.Globalization.UmAlQuraCalendar();
        var value = date.ToDateTime(TimeOnly.MinValue);
        var month = calendar.GetMonth(value);
        string[] names = ["Muharram", "Safar", "Rabi al-awwal", "Rabi al-thani", "Jumada al-awwal", "Jumada al-thani", "Rajab", "Shaban", "Ramadan", "Shawwal", "Dhu al-Qadah", "Dhu al-Hijjah"];
        return (new HijriDate {
            Day = calendar.GetDayOfMonth(value).ToString("00"),
            Month = names[Math.Clamp(month - 1, 0, names.Length - 1)],
            Year = calendar.GetYear(value).ToString()
        }, month);
    }

    private static bool IsValidCoordinate(double latitude, double longitude) =>
        latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180 &&
        !(Math.Abs(latitude) < 0.000001 && Math.Abs(longitude) < 0.000001);
}
