namespace PrayAdFree.Core.Models;

public enum QiblaReadingMode {
    Smooth,
    Balanced,
    Fast,
    Raw
}

public enum QiblaFilterMode {
    Off,
    Normal,
    Strict
}

public enum QiblaDirectionMode {
    CompassOnly,
    LocationOnly,
    Both
}

public enum QiblaHeadingMode {
    Sensor,
    Manual
}

public sealed class QiblaPreferences {
    public QiblaReadingMode ReadingMode { get; init; } = QiblaReadingMode.Balanced;
    public QiblaFilterMode FilterMode { get; init; } = QiblaFilterMode.Normal;
    public QiblaDirectionMode DirectionMode { get; init; } = QiblaDirectionMode.Both;
    public QiblaHeadingMode HeadingMode { get; init; } = QiblaHeadingMode.Sensor;
    public double ManualHeading { get; init; }
    /// <summary>"compass" or "map". Persisted on every platform (was in-memory only on native).</summary>
    public string DisplayMode { get; init; } = "compass";
    /// <summary>"none", "night" or "contrast". Persisted on every platform (was in-memory only on native).</summary>
    public string VisualFilter { get; init; } = "none";

    /// <summary>Copy with changes. Every copy site goes through this so no field is silently dropped.</summary>
    public QiblaPreferences With(
        QiblaReadingMode? readingMode = null,
        QiblaFilterMode? filterMode = null,
        QiblaHeadingMode? headingMode = null,
        double? manualHeading = null,
        string? displayMode = null,
        string? visualFilter = null) => new() {
        ReadingMode = readingMode ?? ReadingMode,
        FilterMode = filterMode ?? FilterMode,
        DirectionMode = DirectionMode,
        HeadingMode = headingMode ?? HeadingMode,
        ManualHeading = manualHeading ?? ManualHeading,
        DisplayMode = displayMode ?? DisplayMode,
        VisualFilter = visualFilter ?? VisualFilter
    };
}
