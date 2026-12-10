namespace WithinPrayer.Core.Models;

/// <summary>Whose occasions are shown (<see cref="CalendarSettings.Traditions"/>; never chosen: from the calculation method; chosen none: common occasions only).</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<OccasionTradition>))]
public enum OccasionTradition { Sunni, Shia }

public sealed class IslamicOccasion {
    public string Id { get; init; } = "";
    public int HijriMonth { get; init; }
    public int HijriDay { get; init; }
    public string LabelKey { get; init; } = "";
    public string Importance { get; init; } = "minor"; // major | minor
    /// <summary>What kind of day it is, the hook for colors and later themes:
    /// eid | night | fast | holy | birth | remembrance | event | season.</summary>
    public string Kind { get; init; } = "holy";
    /// <summary>A night: it begins at Maghrib of the evening before its Hijri date, so it is shown on that evening's day.</summary>
    public bool Eve { get; init; }
    /// <summary>How many days it lasts from <see cref="HijriDay"/> (the days of Ashura: 9). Its label may hold {n}, the day.</summary>
    public int Days { get; init; } = 1;
    public string Source { get; init; } = "base"; // base | sunni | shia
}
