using System.Globalization;
using System.Reflection;
using System.Text.Json;
using PrayAdFree.Core.Models;

namespace PrayAdFree.Core.Services;

/// <summary>
/// Loads Islamic occasions from embedded JSON resources: base.c.event.json holds what every Muslim marks,
/// sunni.c.event.json and shia.c.event.json each tradition's own days. An entry of the tradition replaces a base entry
/// with the same id. Hijri dates use the Umm al-Qura calendar, as the rest of the app does.
/// </summary>
public sealed class IslamicOccasionCatalog {
    private static readonly Assembly Asm = typeof(IslamicOccasionCatalog).Assembly;
    private static readonly Dictionary<OccasionTradition, IReadOnlyList<IslamicOccasion>> Cache = new();
    private static readonly object Gate = new();
    private static readonly UmAlQuraCalendar Hijri = new();

    public IReadOnlyList<IslamicOccasion> For(OccasionTradition tradition) {
        lock (Gate) {
            if (Cache.TryGetValue(tradition, out var cached)) return cached;
            var byId = new Dictionary<string, IslamicOccasion>(StringComparer.Ordinal);
            foreach (var item in Load("base")) byId[item.Id] = item;
            foreach (var item in Load(tradition.ToString().ToLowerInvariant())) byId[item.Id] = item;
            var merged = byId.Values.OrderBy(o => o.HijriMonth).ThenBy(o => o.HijriDay).ThenBy(o => o.Importance == "major" ? 0 : 1).ToList();
            Cache[tradition] = merged;
            return merged;
        }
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
    public IReadOnlyList<IslamicOccasion> On(OccasionTradition tradition, DateOnly date) {
        var (_, month, day) = HijriOf(date);
        var (_, nextMonth, nextDay) = HijriOf(date.AddDays(1));
        return For(tradition)
            .Where(o => o.Eve ? o.HijriMonth == nextMonth && o.HijriDay == nextDay : o.HijriMonth == month && o.HijriDay == day)
            .OrderBy(o => o.Importance == "major" ? 0 : 1)
            .ToList();
    }

    public static (int Year, int Month, int Day) HijriOf(DateOnly date) {
        var value = date.ToDateTime(TimeOnly.MinValue);
        return (Hijri.GetYear(value), Hijri.GetMonth(value), Hijri.GetDayOfMonth(value));
    }

    private static IReadOnlyList<IslamicOccasion> Load(string source) {
        var resourceName = $"PrayAdFree.Core.Resources.CalendarEvents.{source}.c.event.json";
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
    }
}
