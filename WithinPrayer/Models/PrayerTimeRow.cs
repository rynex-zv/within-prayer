using WithinPrayer.Core.Models;

namespace WithinPrayer.Models;

public sealed class PrayerTimeRow {
    public PrayerId Id { get; init; }
    public string Name { get; init; } = "";
    public string Time { get; init; } = "";
    public DateTime Timestamp { get; init; }
    public string BaseTime { get; init; } = "";
    public DateTime BaseTimestamp { get; init; }
    public bool ShowBaseTime { get; init; }
    public bool IsNext { get; init; }
}
