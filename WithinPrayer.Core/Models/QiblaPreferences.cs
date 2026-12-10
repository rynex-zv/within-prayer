namespace WithinPrayer.Core.Models;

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
    private readonly string _displayMode = "compass";
    private const string DefaultVisualFilter = "night";
    private readonly string _visualFilter = DefaultVisualFilter;
    private readonly string _skyGuides = "sun,moon";

    /// <summary>"compass" or "map". Persisted on every platform (was in-memory only on native).</summary>
    /// <remarks>Settings files written before this field existed deserialize it as null; null means the default.</remarks>
    public string DisplayMode { get => _displayMode; init => _displayMode = string.IsNullOrWhiteSpace(value) ? "compass" : value; }
    /// <summary>"none", "night" or "contrast". Persisted on every platform (was in-memory only on native).</summary>
    public string VisualFilter { get => _visualFilter; init => _visualFilter = string.IsNullOrWhiteSpace(value) ? DefaultVisualFilter : value; }
    /// <summary>Sky guides drawn on the compass and map: comma list of "sun", "moon", "shadow", or "none".</summary>
    /// <remarks>Files written before this field existed deserialize it as null, which means the default (sun and moon).</remarks>
    public string SkyGuides { get => _skyGuides; init => _skyGuides = string.IsNullOrWhiteSpace(value) ? "sun,moon" : value; }

    /// <summary>Copy with changes. Every copy site goes through this so no field is silently dropped.</summary>
    public QiblaPreferences With(
        QiblaReadingMode? readingMode = null,
        QiblaFilterMode? filterMode = null,
        QiblaHeadingMode? headingMode = null,
        double? manualHeading = null,
        string? displayMode = null,
        string? visualFilter = null,
        string? skyGuides = null) => new() {
        ReadingMode = readingMode ?? ReadingMode,
        FilterMode = filterMode ?? FilterMode,
        DirectionMode = DirectionMode,
        HeadingMode = headingMode ?? HeadingMode,
        ManualHeading = manualHeading ?? ManualHeading,
        DisplayMode = displayMode ?? DisplayMode,
        VisualFilter = visualFilter ?? VisualFilter,
        SkyGuides = skyGuides ?? SkyGuides
    };
}
