using System.Text.Json.Serialization;

namespace PrayAdFree.Core.Models;

/// <summary>Which calendar leads: the calendar page, the month card and the occasions card show its dates first.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MainCalendar>))]
public enum MainCalendar { Hijri, Gregorian }

/// <summary>How an occasion is announced on its day (a night: at Maghrib of the evening it begins).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OccasionAlertMode>))]
public enum OccasionAlertMode { Off, Silent, Vibrate, Sound }

/// <summary>The calendar's own settings, changed from the pencil on the Calendar page.</summary>
public sealed record CalendarSettings {
    /// <summary>Whose occasions are shown (several may be). Empty: follow the calculation method (Jafari/Tehran = Shia).</summary>
    private readonly List<OccasionTradition>? _traditions = new();
    public List<OccasionTradition> Traditions { get => _traditions ?? new(); init => _traditions = value ?? new(); }
    public MainCalendar Main { get; init; } = MainCalendar.Hijri;
    public OccasionAlertMode Alerts { get; init; } = OccasionAlertMode.Off;
}
