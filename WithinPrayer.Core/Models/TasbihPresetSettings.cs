using System.Collections.Generic;

namespace WithinPrayer.Core.Models;

public sealed record TasbihPresetSettings {
    /// <summary>Stable identifier used by every UI (positions shift when presets are removed).</summary>
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public TasbihRepeatMode RepeatMode { get; init; } = TasbihRepeatMode.None;
    public List<TasbihItemSettings> Items { get; init; } = new();
}
