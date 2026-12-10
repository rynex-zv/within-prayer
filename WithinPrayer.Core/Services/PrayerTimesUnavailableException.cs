namespace WithinPrayer.Core.Services;

/// <summary>
/// The sun does not rise or set at this location on this date (polar day/night), so the configured method cannot
/// produce prayer times. Raised instead of returning placeholder times: those used to come out as identical,
/// runtime-dependent clock values (the engine's "no value" date converted through historical time-zone rules) and
/// were scheduled as alarms. Resolving polar days (e.g. nearest-latitude rules) is a separate, explicit choice.
/// </summary>
public sealed class PrayerTimesUnavailableException(DateOnly date)
    : InvalidOperationException($"Prayer times cannot be calculated for {date:yyyy-MM-dd} at this latitude: the sun does not rise or set.") {
    public const string MessageKey = "PrayerTimesPolarUnavailable";
    public DateOnly Date { get; } = date;
}
