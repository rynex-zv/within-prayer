using System.Collections.Generic;

namespace WithinPrayer.Core.Models;

public sealed record TasbihSettings {
    public List<TasbihPresetSettings> Presets { get; init; } = new();
    public int SelectedPresetIndex { get; init; }
    /// <summary>Current count for the selected preset. Persisted on every platform (was memory-only on native).</summary>
    public int Count { get; init; }
}
