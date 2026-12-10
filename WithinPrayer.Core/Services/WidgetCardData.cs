using System.Globalization;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// The data of the Home cards that have no prayer-time projection of their own (qada tracker cards, this month's
/// calendar, the moon), added to a <see cref="WidgetProjection"/> for home-screen and board widgets. The texts match
/// the in-app cards (HomeWidgets.tsx, QadaWidgets.tsx).
/// </summary>
public static class WidgetCardData {
    private static readonly IslamicOccasionCatalog Catalog = new();
    private static readonly string[] WeekdayKeys = ["wdSun", "wdMon", "wdTue", "wdWed", "wdThu", "wdFri", "wdSat"];

    /// <param name="locationNow">The location's wall clock (<see cref="LocationClock"/>).</param>
    public static WidgetProjection Apply(WidgetProjection projection, AppSettings settings, DateTime locationNow, string language) => projection with {
        // Each card on its own: one that cannot be built leaves the others (and the prayer cards) working.
        Qada = Try(() => QadaService.WidgetCards(settings.Qada, locationNow, language)),
        Calendar = Try(() => Calendar(settings, locationNow, language)),
        HijriCalendar = Try(() => HijriCalendar(settings, locationNow, language)),
        MainCalendarIsHijri = settings.Calendar.Main == MainCalendar.Hijri,
        Occasions = Try(() => Occasions(settings, locationNow, language)),
        Moon = Try(() => Moon(DateTime.UtcNow, settings.Location.Latitude < 0, language)),
        Sky = QiblaProjection.HasLocation(settings.Location.Latitude, settings.Location.Longitude)
            ? Try(() => SkyModel.Guides(DateTime.UtcNow, settings.Location.Latitude, settings.Location.Longitude))
            : null
    };

    private static T? Try<T>(Func<T> build) where T : class {
        try {
            return build();
        } catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or FormatException) {
            return null;
        }
    }

    /// <summary>This Gregorian month, with the Hijri months it spans as the other title.</summary>
    public static WidgetCalendarData Calendar(AppSettings settings, DateTime locationNow, string language) {
        var culture = PrayerScheduleService.DisplayCulture(language);
        var first = DateOnly.FromDateTime(new DateTime(locationNow.Year, locationNow.Month, 1));
        var count = DateTime.DaysInMonth(first.Year, first.Month);
        var hijri = Enumerable.Range(0, count).Select(offset => IslamicOccasionCatalog.HijriOf(first.AddDays(offset))).ToArray();
        string MonthName(int month) => WebCatalog.Translate(language, $"hijriMonth_{month}");
        var (startYear, startMonth, _) = hijri[0];
        var (endYear, endMonth, _) = hijri[^1];
        var hijriTitle = startMonth == endMonth ? $"{MonthName(startMonth)} {startYear}"
            : startYear == endYear ? $"{MonthName(startMonth)} – {MonthName(endMonth)} {endYear}"
            : $"{MonthName(startMonth)} {startYear} – {MonthName(endMonth)} {endYear}";
        return Grid(settings, language, first, count, first.ToDateTime(TimeOnly.MinValue).ToString("MMMM yyyy", culture), hijriTitle,
            DateOnly.FromDateTime(locationNow), date => date.Day);
    }

    /// <summary>This Hijri month (Umm al-Qura), with the Gregorian months it spans as the other title.</summary>
    public static WidgetCalendarData HijriCalendar(AppSettings settings, DateTime locationNow, string language) {
        var culture = PrayerScheduleService.DisplayCulture(language);
        var today = DateOnly.FromDateTime(locationNow);
        var (year, month, day) = IslamicOccasionCatalog.HijriOf(today);
        var first = today.AddDays(1 - day);
        var count = new UmAlQuraCalendar().GetDaysInMonth(year, month);
        var start = first.ToDateTime(TimeOnly.MinValue);
        var end = first.AddDays(count - 1).ToDateTime(TimeOnly.MinValue);
        var otherTitle = start.Month == end.Month ? start.ToString("MMMM yyyy", culture)
            : start.Year == end.Year ? $"{start.ToString("MMMM", culture)} – {end.ToString("MMMM yyyy", culture)}"
            : $"{start.ToString("MMMM yyyy", culture)} – {end.ToString("MMMM yyyy", culture)}";
        return Grid(settings, language, first, count, $"{WebCatalog.Translate(language, $"hijriMonth_{month}")} {year}", otherTitle,
            today, date => IslamicOccasionCatalog.HijriOf(date).Day);
    }

    private static WidgetCalendarData Grid(AppSettings settings, string language, DateOnly first, int count, string title, string otherTitle, DateOnly today, Func<DateOnly, int> number) {
        var traditions = IslamicOccasionCatalog.TraditionsOf(settings);
        return new WidgetCalendarData {
            MonthTitle = title,
            HijriTitle = otherTitle,
            Weekdays = WeekdayKeys.Select(key => Short(WebCatalog.Translate(language, key))).ToArray(),
            WeekdaysLong = PrayerScheduleService.DisplayCulture(language).DateTimeFormat.DayNames,
            Leading = (int)first.DayOfWeek,
            Days = Enumerable.Range(0, count).Select(offset => {
                var date = first.AddDays(offset);
                var occasion = Catalog.Days(traditions, date).FirstOrDefault()?.Occasion;
                return new WidgetCalendarDay {
                    Day = number(date),
                    IsToday = date == today,
                    IsOccasion = occasion is not null,
                    Kind = occasion?.Kind ?? ""
                };
            }).ToArray()
        };
    }

    /// <summary>
    /// The next occasions from today (one that lasts several days: its first day, or today's day while it runs), with
    /// their dates in the main calendar first and how far away they are.
    /// </summary>
    public static WidgetOccasionsData Occasions(AppSettings settings, DateTime locationNow, string language, int count = 8) {
        var culture = PrayerScheduleService.DisplayCulture(language);
        var traditions = IslamicOccasionCatalog.TraditionsOf(settings);
        var hijriMain = settings.Calendar.Main == MainCalendar.Hijri;
        var today = DateOnly.FromDateTime(locationNow);
        string HijriText(DateOnly date) {
            var (year, month, day) = IslamicOccasionCatalog.HijriOf(date);
            return $"{day} {WebCatalog.Translate(language, $"hijriMonth_{month}")} {year}";
        }
        string GregorianText(DateOnly date) => date.ToDateTime(TimeOnly.MinValue).ToString("d MMMM yyyy", culture);
        var items = new List<WidgetOccasion>();
        for (var offset = 0; offset < 400 && items.Count < count; offset++) {
            var date = today.AddDays(offset);
            foreach (var item in Catalog.Days(traditions, date)) {
                if (item.N > 1 && offset > 0) continue;
                items.Add(new WidgetOccasion {
                    Label = item.Label(language),
                    Kind = item.Occasion.Kind,
                    Eve = item.Occasion.Eve,
                    Date = hijriMain ? HijriText(date) : GregorianText(date),
                    OtherDate = hijriMain ? GregorianText(date) : HijriText(date),
                    Weekday = culture.DateTimeFormat.GetDayName(date.DayOfWeek),
                    DaysAway = offset,
                    When = InDays(offset, language)
                });
                if (items.Count >= count) break;
            }
        }
        return new WidgetOccasionsData { Title = WebCatalog.Translate(language, "homeWidget_occasions"), Items = items };
    }

    /// <summary>"Today", "Tomorrow", "In 5 days" (Arabic: two, few and many have their own forms).</summary>
    public static string InDays(int days, string language) {
        string T(string key) => WebCatalog.Translate(language, key);
        var key = days switch {
            0 => "today",
            1 => "calTomorrow",
            2 => "calInDays_two",
            <= 10 => "calInDays_few",
            _ => "calInDays_other"
        };
        return T(key).Replace("{n}", days.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>The first two letters, as the in-app card shows weekday names.</summary>
    private static string Short(string value) => new StringInfo(value).LengthInTextElements <= 2 ? value : new StringInfo(value).SubstringByTextElements(0, 2);

    public static WidgetMoonData Moon(DateTime utcNow, bool southern, string language) {
        var (phase, illumination) = MoonModel.Phase(utcNow);
        var culture = PrayerScheduleService.DisplayCulture(language);
        string T(string key) => WebCatalog.Translate(language, key);
        var percent = (illumination * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
        return new WidgetMoonData {
            Phase = phase,
            Illumination = illumination,
            Southern = southern,
            Name = T($"moonPhase_{MoonModel.Name(phase)}"),
            Illuminated = T("moonIlluminated").Replace("{pct}", percent),
            Upcoming = MoonModel.Upcoming(utcNow).Select(item => new WidgetMoonEvent(item.Key, T($"moonPhase_{item.Key}"),
                item.At.ToLocalTime().ToString("d MMM", culture))).ToArray()
        };
    }
}

/// <summary>
/// Sun and moon positions for the Qibla dial: a port of Pray.web/src/domains/qibla/sky.ts (Meeus' low-precision
/// formulas, the sun to about 0.1° and the moon to about 0.3°), with the same rules for when a guide is shown.
/// </summary>
public static class SkyModel {
    private const double Rad = Math.PI / 180;
    private const double Obliquity = Rad * 23.4397;
    private const double SunUpAltitude = -0.833;
    private const double OverheadAltitude = 80;
    private const double MoonMinIllumination = 0.05;

    private static double Days(DateTime utc) => (utc - DateTime.UnixEpoch).TotalMilliseconds / 86_400_000d - 0.5 + 2440588 - 2451545;
    private static double Normalize(double degrees) => ((degrees % 360) + 360) % 360;
    private static double RightAscension(double l, double b) => Math.Atan2(Math.Sin(l) * Math.Cos(Obliquity) - Math.Tan(b) * Math.Sin(Obliquity), Math.Cos(l));
    private static double Declination(double l, double b) => Math.Asin(Math.Sin(b) * Math.Cos(Obliquity) + Math.Cos(b) * Math.Sin(Obliquity) * Math.Sin(l));
    private static double Azimuth(double h, double phi, double dec) => Normalize(Math.Atan2(Math.Sin(h), Math.Cos(h) * Math.Sin(phi) - Math.Tan(dec) * Math.Cos(phi)) / Rad + 180);
    private static double Altitude(double h, double phi, double dec) => Math.Asin(Math.Sin(phi) * Math.Sin(dec) + Math.Cos(phi) * Math.Cos(dec) * Math.Cos(h));
    private static double SiderealTime(double d, double lw) => Rad * (280.16 + 360.9856235 * d) - lw;

    private static (double Dec, double Ra) Sun(double d) {
        var m = Rad * (357.5291 + 0.98560028 * d);
        var c = Rad * (1.9148 * Math.Sin(m) + 0.02 * Math.Sin(2 * m) + 0.0003 * Math.Sin(3 * m));
        var l = m + c + Rad * 102.9372 + Math.PI;
        return (Declination(l, 0), RightAscension(l, 0));
    }

    /// <summary>Azimuth (from true north, clockwise) and altitude of the sun, in degrees.</summary>
    public static (double Azimuth, double Altitude) SunPosition(DateTime utc, double latitude, double longitude) {
        var d = Days(utc);
        var (dec, ra) = Sun(d);
        var h = SiderealTime(d, Rad * -longitude) - ra;
        return (Azimuth(h, Rad * latitude, dec), Altitude(h, Rad * latitude, dec) / Rad);
    }

    /// <summary>Azimuth and altitude of the moon (with parallax and refraction), its lit fraction and whether it waxes.</summary>
    public static (double Azimuth, double Altitude, double Illumination, bool Waxing) MoonPosition(DateTime utc, double latitude, double longitude) {
        var d = Days(utc);
        var l0 = Rad * (218.316 + 13.176396 * d);
        var m = Rad * (134.963 + 13.064993 * d);
        var f = Rad * (93.272 + 13.22935 * d);
        var l = l0 + Rad * 6.289 * Math.Sin(m);
        var b = Rad * 5.128 * Math.Sin(f);
        var dist = 385001 - 20905 * Math.Cos(m);
        var ra = RightAscension(l, b);
        var dec = Declination(l, b);
        var phi = Rad * latitude;
        var h = SiderealTime(d, Rad * -longitude) - ra;
        var alt = Altitude(h, phi, dec);
        alt -= Math.Asin(6378.14 / dist) * Math.Cos(alt);
        var clamped = Math.Max(0, alt);
        alt += 0.0002967 / Math.Tan(clamped + 0.00312536 / (clamped + 0.08901179));
        var (phase, illumination) = MoonModel.Phase(utc);
        return (Azimuth(h, phi, dec), alt / Rad, illumination, phase < 0.5);
    }

    /// <summary>The guides the Qibla page would show now (sky.ts sunGuide, moonGuide, shadowGuide).</summary>
    public static WidgetSkyData Guides(DateTime utc, double latitude, double longitude) {
        var sun = SunPosition(utc, latitude, longitude);
        var moon = MoonPosition(utc, latitude, longitude);
        var sunVisible = sun.Altitude >= SunUpAltitude && sun.Altitude <= OverheadAltitude;
        var moonVisible = moon.Altitude >= 0 && moon.Altitude <= OverheadAltitude && moon.Illumination >= MoonMinIllumination;
        return new WidgetSkyData {
            SunAzimuth = sunVisible ? sun.Azimuth : null,
            MoonAzimuth = moonVisible ? moon.Azimuth : null,
            MoonIllumination = moon.Illumination,
            MoonWaxing = moon.Waxing,
            Southern = latitude < 0,
            ShadowAzimuth = sunVisible && sun.Altitude >= 2 ? Normalize(sun.Azimuth + 180) : null,
            ShadowLength = Math.Min(4, 1 / Math.Tan(Math.Max(1, sun.Altitude) * Rad))
        };
    }
}

/// <summary>Moon phase (Meeus' low-precision formulas, as Pray.web/src/domains/qibla/sky.ts).</summary>
public static class MoonModel {
    private const double Rad = Math.PI / 180;
    private const double Obliquity = Rad * 23.4397;

    private static double Days(DateTime utc) => (utc - DateTime.UnixEpoch).TotalMilliseconds / 86_400_000d - 0.5 + 2440588 - 2451545;
    private static double RightAscension(double l, double b) => Math.Atan2(Math.Sin(l) * Math.Cos(Obliquity) - Math.Tan(b) * Math.Sin(Obliquity), Math.Cos(l));
    private static double Declination(double l, double b) => Math.Asin(Math.Sin(b) * Math.Cos(Obliquity) + Math.Cos(b) * Math.Sin(Obliquity) * Math.Sin(l));

    /// <summary>Phase as a fraction of the cycle (0 new, 0.25 first quarter, 0.5 full, 0.75 last quarter) and the lit fraction.</summary>
    public static (double Phase, double Illumination) Phase(DateTime utc) {
        var d = Days(utc);
        var m = Rad * (357.5291 + 0.98560028 * d);
        var c = Rad * (1.9148 * Math.Sin(m) + 0.02 * Math.Sin(2 * m) + 0.0003 * Math.Sin(3 * m));
        var sunL = m + c + Rad * 102.9372 + Math.PI;
        var sDec = Declination(sunL, 0);
        var sRa = RightAscension(sunL, 0);
        var moonL = Rad * (218.316 + 13.176396 * d);
        var moonM = Rad * (134.963 + 13.064993 * d);
        var f = Rad * (93.272 + 13.22935 * d);
        var l = moonL + Rad * 6.289 * Math.Sin(moonM);
        var b = Rad * 5.128 * Math.Sin(f);
        var dist = 385001 - 20905 * Math.Cos(moonM);
        var mRa = RightAscension(l, b);
        var mDec = Declination(l, b);
        const double sunDist = 149598000;
        var elongation = Math.Acos(Math.Sin(sDec) * Math.Sin(mDec) + Math.Cos(sDec) * Math.Cos(mDec) * Math.Cos(sRa - mRa));
        var inc = Math.Atan2(sunDist * Math.Sin(elongation), dist - sunDist * Math.Cos(elongation));
        var angle = Math.Atan2(Math.Cos(sDec) * Math.Sin(sRa - mRa), Math.Sin(sDec) * Math.Cos(mDec) - Math.Cos(sDec) * Math.Sin(mDec) * Math.Cos(sRa - mRa));
        return (0.5 + 0.5 * inc * (angle < 0 ? -1 : 1) / Math.PI, (1 + Math.Cos(inc)) / 2);
    }

    /// <summary>The four main phases are named only within about a day of the exact moment.</summary>
    public static string Name(double phase) {
        const double day = 1 / 29.530588;
        bool Near(double target) => Math.Abs((phase - target + 1.5) % 1 - 0.5) < day;
        if (Near(0)) return "new";
        if (Near(0.25)) return "firstQuarter";
        if (Near(0.5)) return "full";
        if (Near(0.75)) return "lastQuarter";
        return phase < 0.25 ? "waxingCrescent" : phase < 0.5 ? "waxingGibbous" : phase < 0.75 ? "waningGibbous" : "waningCrescent";
    }

    /// <summary>The next four main phases after <paramref name="fromUtc"/>, in time order (hourly search, refined to the minute).</summary>
    public static IReadOnlyList<(string Key, DateTime At)> Upcoming(DateTime fromUtc) {
        (string Key, double Target)[] targets = [("new", 0), ("firstQuarter", 0.25), ("full", 0.5), ("lastQuarter", 0.75)];
        double Past(DateTime at, double target) => (Phase(at).Phase - target + 1.5) % 1 - 0.5;
        var events = new List<(string, DateTime)>();
        foreach (var (key, target) in targets) {
            var a = fromUtc;
            for (var step = 0; step < 32 * 24; step++) {
                var b = a.AddHours(1);
                var pa = Past(a, target);
                var pb = Past(b, target);
                if (pa < 0 && pb >= 0 && pb - pa < 0.25) {
                    DateTime lo = a, hi = b;
                    while ((hi - lo).TotalMinutes > 1) {
                        var mid = lo + (hi - lo) / 2;
                        if (Past(mid, target) < 0) lo = mid; else hi = mid;
                    }
                    events.Add((key, hi));
                    break;
                }
                a = b;
            }
        }
        return events.OrderBy(item => item.Item2).Take(4).ToArray();
    }
}
