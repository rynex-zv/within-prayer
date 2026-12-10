using System.Globalization;
using System.Reflection;
using System.Text.Json;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>One occasion on one civil day; <see cref="N"/> is its day (1..) when it lasts several days, else 0.</summary>
public sealed record DayOccasion(IslamicOccasion Occasion, int N) {
    public string Label(string language) => WebCatalog.Translate(language, Occasion.LabelKey).Replace("{n}", N.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
}

/// <summary>An occasion notification for one day (Core decides; the host schedules it like the qada reminders).</summary>
public sealed record OccasionAlert(int Index, DateTime Time, string Title, string Body, OccasionAlertMode Mode);

/// <summary>
/// Loads Islamic occasions from embedded JSON resources: base.c.event.json holds what every Muslim marks,
/// sunni.c.event.json and shia.c.event.json each tradition's own days. With several traditions chosen, an occasion
/// both mark (same label and date) is shown once. Hijri dates use the Umm al-Qura calendar, as the rest of the app does.
/// </summary>
public sealed class IslamicOccasionCatalog {
    private static readonly Assembly Asm = typeof(IslamicOccasionCatalog).Assembly;
    private static readonly Dictionary<string, IReadOnlyList<IslamicOccasion>> Cache = new();
    private static readonly object Gate = new();
    private static readonly UmAlQuraCalendar Hijri = new();

    public IReadOnlyList<IslamicOccasion> For(OccasionTradition tradition) => For([tradition]);

    public IReadOnlyList<IslamicOccasion> For(IReadOnlyCollection<OccasionTradition> traditions) {
        var chosen = traditions.Distinct().OrderBy(item => item).ToArray();
        var key = string.Join(',', chosen);
        lock (Gate) {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var merged = Load("base").Concat(chosen.SelectMany(tradition => Load(tradition.ToString().ToLowerInvariant())))
                .Where(o => seen.Add($"{o.LabelKey}|{o.HijriMonth}|{o.HijriDay}"))
                .OrderBy(o => o.HijriMonth).ThenBy(o => o.HijriDay).ThenBy(o => o.Importance == "major" ? 0 : 1)
                .ToList();
            Cache[key] = merged;
            return merged;
        }
    }

    /// <summary>The traditions chosen in the calendar settings (may be none: the common occasions only);
    /// never chosen: the calculation method's.</summary>
    public static IReadOnlyList<OccasionTradition> TraditionsOf(AppSettings settings) {
        var calendar = settings.Calendar;
        if (!calendar.HasChosenTraditions) return [TraditionOf(settings)];
        return calendar.Traditions.Where(Enum.IsDefined).Distinct().ToArray();
    }

    /// <summary>Jafari and Tehran (the Shia methods) show the Shia occasions; every other method the Sunni ones.</summary>
    public static OccasionTradition TraditionOf(AppSettings settings) {
        var method = settings.Method;
        if (method == CalculationMethod.Auto) {
            try {
                method = MethodResolver.ResolveRequired(settings.Location.CountryCode, settings.Location.TimeZoneId);
            } catch (Exception exception) when (exception is ArgumentException or InvalidOperationException) {
                return OccasionTradition.Sunni;
            }
        }
        return method is CalculationMethod.Jafari or CalculationMethod.Tehran ? OccasionTradition.Shia : OccasionTradition.Sunni;
    }

    /// <summary>
    /// The occasions of one civil day: those dated on its Hijri date, and the nights of the next Hijri date, which
    /// begin at this day's Maghrib. Major ones first.
    /// </summary>
    public IReadOnlyList<IslamicOccasion> On(OccasionTradition tradition, DateOnly date) => Days([tradition], date).Select(item => item.Occasion).ToList();

    public IReadOnlyList<DayOccasion> Days(IReadOnlyCollection<OccasionTradition> traditions, DateOnly date) {
        var (_, month, day) = HijriOf(date);
        var (_, nextMonth, nextDay) = HijriOf(date.AddDays(1));
        var result = new List<DayOccasion>();
        foreach (var o in For(traditions)) {
            var (m, d) = o.Eve ? (nextMonth, nextDay) : (month, day);
            if (o.HijriMonth != m || d < o.HijriDay || d >= o.HijriDay + Math.Max(1, o.Days)) continue;
            result.Add(new DayOccasion(o, o.Days > 1 ? d - o.HijriDay + 1 : 0));
        }
        return result.OrderBy(item => item.Occasion.Importance == "major" ? 0 : 1).ToList();
    }

    /// <summary>
    /// The occasion notifications of one prayer day (its times already on the device clock): a day at 09:00, a night at
    /// that day's Maghrib; an occasion of several days on its first day only. None when alerts are off.
    /// </summary>
    public IReadOnlyList<OccasionAlert> Alerts(AppSettings settings, PrayerDay day, string language) {
        var mode = settings.Calendar?.Alerts ?? OccasionAlertMode.Off;
        if (mode == OccasionAlertMode.Off) return [];
        var (year, month, hijriDay) = HijriOf(day.Date);
        var hijriText = $"{hijriDay} {WebCatalog.Translate(language, $"hijriMonth_{month}")} {year}";
        return Days(TraditionsOf(settings), day.Date)
            .Where(item => item.N <= 1)
            .Select((item, index) => new OccasionAlert(
                index,
                item.Occasion.Eve ? day.Timings.Maghrib : day.Date.ToDateTime(new TimeOnly(9, 0)),
                item.Label(language),
                item.Occasion.Eve ? WebCatalog.Translate(language, "occasionAlertTonight") : hijriText,
                mode))
            .ToList();
    }

    public static (int Year, int Month, int Day) HijriOf(DateOnly date) {
        var value = date.ToDateTime(TimeOnly.MinValue);
        return (Hijri.GetYear(value), Hijri.GetMonth(value), Hijri.GetDayOfMonth(value));
    }

    private static IReadOnlyList<IslamicOccasion> Load(string source) {
        var resourceName = $"WithinPrayer.Core.Resources.CalendarEvents.{source}.c.event.json";
        using var stream = Asm.GetManifestResourceStream(resourceName);
        if (stream is null) return Array.Empty<IslamicOccasion>();
        using var reader = new StreamReader(stream);
        var json = reader.ReadToEnd();
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<IslamicOccasion>();
        var typeInfo = CoreJsonContext.Default.GetTypeInfo(typeof(List<Entry>))
            ?? throw new InvalidOperationException("Islamic occasion JSON metadata is unavailable.");
        var items = (List<Entry>?)JsonSerializer.Deserialize(json, typeInfo) ?? new();
        return items.Select(e => new IslamicOccasion {
            Id = e.Id ?? "",
            HijriMonth = e.HijriMonth,
            HijriDay = e.HijriDay,
            LabelKey = e.LabelKey ?? "",
            Importance = e.Importance ?? "minor",
            Kind = e.Kind ?? "holy",
            Eve = e.Eve,
            Days = Math.Max(1, e.Days ?? 1),
            Source = source
        }).ToList();
    }

    internal sealed class Entry {
        public string? Id { get; set; }
        public int HijriMonth { get; set; }
        public int HijriDay { get; set; }
        public string? LabelKey { get; set; }
        public string? Importance { get; set; }
        public string? Kind { get; set; }
        public bool Eve { get; set; }
        public int? Days { get; set; }
    }
}
