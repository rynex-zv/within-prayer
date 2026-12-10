using System.Globalization;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// Today and Calendar for every platform, computed from the shared <see cref="AppSettings"/> with the shared
/// calculation engine. Times are calculated and compared in the LOCATION's time zone, so a city in another zone
/// (e.g. Makkah viewed from Europe) gets the right next prayer, countdown and progress on every device.
/// </summary>
public sealed class PrayerScheduleService {
    public static readonly string[] Methods = [
        "today.getSnapshot", "today.refresh",
        "calendar.getSnapshot", "calendar.setMonth", "calendar.today", "calendar.nextMonth", "calendar.previousMonth"
    ];

    private static readonly string[] HijriMonthNames = [
        "Muharram", "Safar", "Rabi al-awwal", "Rabi al-thani", "Jumada al-awwal", "Jumada al-thani",
        "Rajab", "Shaban", "Ramadan", "Shawwal", "Dhu al-Qadah", "Dhu al-Hijjah"
    ];

    private readonly ISettingsRepository _settings;
    private readonly Func<string> _language;
    private readonly Func<DateTime> _utcNow;
    private readonly Func<DateTime?> _getMonth;
    private readonly Action<DateTime> _setMonth;
    private readonly WebPrayerMonthFactory _months = new();
    private readonly DailyPrayerSnapshotFactory _daily = new();
    private readonly FastingSnapshotFactory _fasting = new();
    private readonly CalendarMonthPresenter _calendar = new();
    private readonly IslamicOccasionCatalog _occasions = new();

    /// <param name="getMonth">Selected calendar month for this session (null = current month).</param>
    public PrayerScheduleService(
        ISettingsRepository settings,
        Func<string> language,
        Func<DateTime> utcNow,
        Func<DateTime?> getMonth,
        Action<DateTime> setMonth) {
        _settings = settings;
        _language = language;
        _utcNow = utcNow;
        _getMonth = getMonth;
        _setMonth = setMonth;
    }

    public static bool Handles(string method) => Array.IndexOf(Methods, method) >= 0;

    public object Execute(string method, string? month = null) => method switch {
        "today.getSnapshot" or "today.refresh" => Today(),
        "calendar.getSnapshot" => Calendar(month),
        "calendar.setMonth" => Calendar(month),
        "calendar.today" => SetMonth(LocalNow(Settings()).Date),
        "calendar.nextMonth" => SetMonth(_calendar.MoveMonth(SelectedMonth(Settings()), 1)),
        "calendar.previousMonth" => SetMonth(_calendar.MoveMonth(SelectedMonth(Settings()), -1)),
        _ => throw new ArgumentException($"Unknown schedule method '{method}'.", nameof(method))
    };

    private AppSettings Settings() => _settings.Load() with { Language = _language() };

    /// <summary>"Now" at the location. Falls back to the device clock only if the zone cannot be resolved.</summary>
    public DateTime LocalNow(AppSettings settings) {
        return LocationClock.Now(settings, _utcNow());
    }

    // ---------------------------------------------------------------- Today

    public object Today() {
        var settings = Settings();
        var language = settings.Language;
        string T(string key) => WebCatalog.Translate(language, key);
        var now = LocalNow(settings);
        try {
            var day = _months.BuildDay(settings, DateOnly.FromDateTime(now));
            // Tomorrow may be a polar day (last sunrise before polar night): today's times still show.
            var tomorrow = _months.TryBuildDay(settings, DateOnly.FromDateTime(now.AddDays(1)));
            var snapshot = _daily.Build(day, tomorrow, settings, now);
            var fasting = _fasting.Build(day, tomorrow, settings, now);
            var next = snapshot.NextPrayerTime;
            return new {
                locationTitle = LocationTitle(settings),
                hijriDate = LocalizedHijri(day.Hijri, language),
                gregorianDate = GregorianDate(now, language),
                currentTime = Clock(now, settings, seconds: true),
                // The live clock on Today ticks in the LOCATION's zone, never the device's.
                timeZoneId = !LocationClock.IsKnown(settings.Location.TimeZoneId) ? null : settings.Location.TimeZoneId,
                nextPrayerId = snapshot.NextPrayerId.ToString(),
                nextPrayerClock = Clock(next, settings),
                nextPrayerBaseClock = Clock(snapshot.NextPrayerBaseTime ?? next, settings),
                showNextPrayerBaseClock = snapshot.NextPrayerBaseTime.HasValue,
                nextPrayerDayId = snapshot.IsNextPrayerTomorrow ? "tomorrow" : "today",
                countdown = Duration(next - now),
                nextPrayerAt = UnixMilliseconds(next, settings.Location.TimeZoneId),
                statusMessage = "",
                calculation = Calculation(settings, language),
                imsakTime = Clock(fasting.ImsakTime, settings),
                iftarTime = Clock(fasting.IftarTime, settings),
                isImsakNext = fasting.IsImsakNext,
                isIftarNext = fasting.IsIftarNext,
                nextFastingCountdown = Duration(fasting.Remaining),
                isRtl = WebCatalog.IsRtl(language),
                todayTimings = snapshot.Entries.Select(entry => new {
                    id = entry.Prayer.ToString().ToLowerInvariant(),
                    time = Clock(entry.AdjustedTime, settings),
                    timestamp = UnixMilliseconds(entry.AdjustedTime, settings.Location.TimeZoneId),
                    baseTime = Clock(entry.BaseTime, settings),
                    baseTimestamp = UnixMilliseconds(entry.BaseTime, settings.Location.TimeZoneId),
                    showBaseTime = entry.ShowBaseTime,
                    isNext = entry.IsNext
                }).ToArray()
            };
        } catch (Exception exception) when (exception is ArgumentException or InvalidOperationException) {
            // No usable location/zone yet: a visible, localized state instead of a stuck skeleton.
            return new {
                locationTitle = LocationTitle(settings),
                hijriDate = string.Empty,
                gregorianDate = GregorianDate(now, language),
                currentTime = Clock(now, settings, seconds: true),
                // The live clock on Today ticks in the LOCATION's zone, never the device's.
                timeZoneId = !LocationClock.IsKnown(settings.Location.TimeZoneId) ? null : settings.Location.TimeZoneId,
                nextPrayerId = "Fajr",
                nextPrayerClock = string.Empty,
                nextPrayerBaseClock = string.Empty,
                showNextPrayerBaseClock = false,
                nextPrayerDayId = "today",
                countdown = string.Empty,
                nextPrayerAt = (long?)null,
                statusMessage = exception switch {
                    PrayerTimesUnavailableException => WebCatalog.Translate(language, PrayerTimesUnavailableException.MessageKey),
                    CountryPrayerMethodRequiredException => WebCatalog.Translate(language, CountryPrayerMethodRequiredException.MessageKey),
                    _ => exception.Message
                },
                calculation = Calculation(settings, language),
                imsakTime = string.Empty,
                iftarTime = string.Empty,
                isImsakNext = false,
                isIftarNext = false,
                nextFastingCountdown = string.Empty,
                isRtl = WebCatalog.IsRtl(language),
                error = T("UnableToLoadPrayerTimes"),
                todayTimings = Array.Empty<object>()
            };
        }
    }

    private static object Calculation(AppSettings settings, string language) {
        string T(string key) => WebCatalog.Translate(language, key);
        CalculationMethod effective;
        try {
            effective = settings.Method == CalculationMethod.Auto
                ? MethodResolver.ResolveRequired(settings.Location.CountryCode, settings.Location.TimeZoneId)
                : settings.Method;
        } catch (Exception exception) when (exception is ArgumentException or InvalidOperationException) {
            effective = settings.Method;
        }
        return new {
            selectedMethod = settings.Method.ToString(),
            selectedMethodLabel = T($"method_{settings.Method}"),
            effectiveMethod = effective.ToString(),
            effectiveMethodLabel = T($"method_{effective}"),
            madhhab = settings.Madhhab.ToString(),
            madhhabLabel = T($"madhhab_{settings.Madhhab}"),
            highLatitudeRule = settings.HighLatitudeRule.ToString(),
            highLatitudeRuleLabel = T($"highLatitude_{settings.HighLatitudeRule}")
        };
    }

    // ---------------------------------------------------------------- Calendar

    private DateTime SelectedMonth(AppSettings settings) =>
        _calendar.NormalizeMonth(_getMonth() ?? LocalNow(settings));

    private object SetMonth(DateTime month) {
        _setMonth(month.Date);
        return Calendar(null);
    }

    public object Calendar(string? monthValue) {
        var settings = Settings();
        var language = settings.Language;
        if (!string.IsNullOrWhiteSpace(monthValue)) {
            if (!DateTime.TryParseExact(monthValue, new[] { "yyyy-MM", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) {
                throw new ArgumentException($"Invalid calendar month '{monthValue}'. Expected yyyy-MM or yyyy-MM-dd.", "month");
            }
            _setMonth(parsed.Date);
        }

        var anchor = (_getMonth() ?? LocalNow(settings)).Date;
        var selected = _calendar.NormalizeMonth(anchor);
        var gregorian = CalendarPeriodPresenter.Build(anchor, false);
        var hijriPeriod = CalendarPeriodPresenter.Build(anchor, true);
        var gregorianStart = DateTime.ParseExact(gregorian.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var hijriStart = DateTime.ParseExact(hijriPeriod.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var gregorianEnd = DateTime.ParseExact(gregorian.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var hijriEnd = DateTime.ParseExact(hijriPeriod.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var rangeStart = (gregorianStart < hijriStart ? gregorianStart : hijriStart).AddDays(-7);
        var rangeEnd = (gregorianEnd > hijriEnd ? gregorianEnd : hijriEnd).AddDays(7);
        var today = DateOnly.FromDateTime(LocalNow(settings));
        var culture = DisplayCulture(language);
        // Every calendar day is shown; a polar day (no sunrise/sunset) keeps its dates and shows no times.
        var unavailable = new HashSet<DateOnly>();
        var month = new PrayerMonth {
            Year = selected.Year,
            Month = selected.Month,
            Days = Enumerable.Range(0, (rangeEnd - rangeStart).Days + 1)
                .Select(offset => {
                    var date = DateOnly.FromDateTime(rangeStart.AddDays(offset));
                    if (_months.TryBuildDay(settings, date) is { } day) return day;
                    unavailable.Add(date);
                    return _months.UnavailableDay(settings, date);
                })
                .ToArray()
        };
        var rows = _calendar.BuildRows(month, settings, CultureInfo.InvariantCulture);
        string Time(CalendarDayRow row, string value) => unavailable.Contains(row.SourceDate) ? "—" : value;
        var traditions = IslamicOccasionCatalog.TraditionsOf(settings);

        var contextDays = rows.Select((row, index) => {
            var hijri = month.Days[index].Hijri;
            var hijriDay = int.TryParse(hijri.Day, out var parsedDay) ? parsedDay : 0;
            var hijriMonth = HijriMonthNumber(hijri.Month);
            var hijriYear = int.TryParse(hijri.Year, out var parsedYear) ? parsedYear : 0;
            var dayOccasions = _occasions.Days(traditions, row.SourceDate);
            var occasion = dayOccasions.FirstOrDefault()?.Occasion;
            return new {
                sourceDate = row.SourceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                weekday = (int)row.SourceDate.DayOfWeek,
                dayNumber = row.SourceDate.Day,
                date = row.SourceDate.ToDateTime(TimeOnly.MinValue).ToString("dd MMM yyyy", culture),
                hijri = LocalizedHijri(hijri, language),
                hijriDay,
                hijriMonth,
                hijriMonthName = HijriMonthLabel(hijriMonth, hijri.Month, language),
                hijriYear,
                fajr = Time(row, row.Fajr),
                sunrise = Time(row, row.Sunrise),
                dhuhr = Time(row, row.Dhuhr),
                asr = Time(row, row.Asr),
                maghrib = Time(row, row.Maghrib),
                isha = Time(row, row.Isha),
                isToday = row.SourceDate == today,
                // occasionKey/occasionImportance: the first occasion, for interfaces built before `occasions`.
                occasionKey = occasion?.LabelKey,
                occasionLabel = dayOccasions.FirstOrDefault()?.Label(language),
                occasionImportance = occasion?.Importance,
                occasionKind = occasion?.Kind,
                occasions = dayOccasions.Select(item => new {
                    id = item.Occasion.Id, key = item.Occasion.LabelKey, label = item.Label(language), kind = item.Occasion.Kind,
                    importance = item.Occasion.Importance, eve = item.Occasion.Eve, n = item.N
                }).ToArray()
            };
        }).ToArray();

        var days = contextDays.Where(day => day.sourceDate.StartsWith(selected.ToString("yyyy-MM", CultureInfo.InvariantCulture), StringComparison.Ordinal)).ToArray();
        var hijriDays = contextDays.Where(day => day.hijriMonth == hijriPeriod.Month && day.hijriYear == hijriPeriod.Year).ToArray();
        var first = days.FirstOrDefault();
        var last = days.LastOrDefault();
        var hijriMonthLabel = first is null ? ""
            : first.hijriMonth == last!.hijriMonth ? $"{first.hijriMonthName} {first.hijriYear}"
            : $"{first.hijriMonthName} – {last.hijriMonthName} {last.hijriYear}";

        return new {
            selectedMonth = selected.ToString("MMMM yyyy", culture),
            selectedMonthValue = selected.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            monthName = selected.ToString("MMMM", culture),
            yearNumber = selected.Year,
            monthNumber = selected.Month,
            hijriMonthLabel,
            statusMessage = unavailable.Count > 0 ? WebCatalog.Translate(language, PrayerTimesUnavailableException.MessageKey) : "",
            days,
            hijriDays,
            contextDays,
            anchorDate = anchor.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            todayDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            gregorian,
            hijriPeriod,
            madhhab = settings.Madhhab.ToString(),
            traditions = traditions.Select(item => item.ToString().ToLowerInvariant()).ToArray(),
            // The calendar settings (pencil on the page): main calendar, chosen traditions (empty = from the method), alerts.
            mainCalendar = settings.Calendar.Main == MainCalendar.Gregorian ? "gregorian" : "hijri",
            // This month on its own, for the Home card: the page above follows the month being browsed.
            homeMonth = HomeMonth(settings, language),
            isRtl = WebCatalog.IsRtl(language)
        };
    }

    private object? HomeMonth(AppSettings settings, string language) {
        DateTime now;
        try { now = LocalNow(settings); } catch (Exception exception) when (exception is ArgumentException or InvalidOperationException) { return null; }
        static object Grid(WidgetCalendarData data) => new {
            title = data.MonthTitle,
            otherTitle = data.HijriTitle,
            weekdays = data.Weekdays,
            weekdaysLong = data.WeekdaysLong,
            leading = data.Leading,
            days = data.Days.Select(day => new { day = day.Day, isToday = day.IsToday, isOccasion = day.IsOccasion, kind = day.Kind }).ToArray()
        };
        return new {
            gregorian = Grid(WidgetCardData.Calendar(settings, now, language)),
            hijri = Grid(WidgetCardData.HijriCalendar(settings, now, language)),
            mainIsHijri = settings.Calendar.Main == MainCalendar.Hijri,
            // The next occasions, for the occasions card.
            upcoming = WidgetCardData.Occasions(settings, now, language).Items.Select(item => new {
                label = item.Label, kind = item.Kind, eve = item.Eve, date = item.Date, otherDate = item.OtherDate,
                weekday = item.Weekday, daysAway = item.DaysAway, when = item.When
            }).ToArray()
        };
    }

    // ---------------------------------------------------------------- shared formatting

    public static string LocationTitle(AppSettings settings) =>
        QiblaProjection.LocationTitle(GeoDisplayNames.City(settings.Location, settings.Language), GeoDisplayNames.Country(settings.Location.CountryCode, settings.Location.Country, settings.Language), settings.Location.Latitude, settings.Location.Longitude);

    /// <summary>Display culture for the UI language, always with the Gregorian calendar (ar-SA defaults to Um al-Qura).</summary>
    public static CultureInfo DisplayCulture(string language) {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo(language switch {
            "ar" => "ar-SA",
            "fr" => "fr-FR",
            "es" => "es-ES",
            "tr" => "tr-TR",
            "id" => "id-ID",
            _ => "en-US"
        }).Clone();
        culture.DateTimeFormat.Calendar = new GregorianCalendar();
        return culture;
    }

    public static string GregorianDate(DateTime value, string language) =>
        value.ToString("dddd, dd MMMM yyyy", DisplayCulture(language));

    private static string Clock(DateTime value, AppSettings settings, bool seconds = false) => settings.ClockFormat switch {
        ClockFormat.TwelveHour => ClockText.TwelveHour(value, settings.Language, seconds),
        _ => value.ToString(seconds ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture)
    };

    private static string Duration(TimeSpan value) {
        if (value < TimeSpan.Zero) value = TimeSpan.Zero;
        return $"{(int)value.TotalHours:00}:{value.Minutes:00}:{value.Seconds:00}";
    }

    private static long UnixMilliseconds(DateTime locationTime, string timeZoneId) {
        return new DateTimeOffset(LocationClock.ToUtc(locationTime, timeZoneId)).ToUnixTimeMilliseconds();
    }

    internal static int HijriMonthNumber(string name) {
        for (var index = 0; index < HijriMonthNames.Length; index++) {
            if (string.Equals(HijriMonthNames[index], name, StringComparison.OrdinalIgnoreCase)) return index + 1;
        }
        return 0;
    }

    internal static string HijriMonthLabel(int number, string fallback, string language) =>
        number is >= 1 and <= 12 ? WebCatalog.Translate(language, $"hijriMonth_{number}") : fallback;

    public static string LocalizedHijri(HijriDate hijri, string language) =>
        $"{hijri.Day} {HijriMonthLabel(HijriMonthNumber(hijri.Month), hijri.Month, language)} {hijri.Year}";
}
