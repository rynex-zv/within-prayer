namespace PrayAdFree.Core.Models;

/// <summary>Whose calendar of occasions is shown. Follows the calculation method: Jafari and Tehran are Shia.</summary>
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
    public string Source { get; init; } = "base"; // base | sunni | shia
}
