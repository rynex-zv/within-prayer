namespace WithinPrayer.Core.Models;

public sealed record TasbihItemSettings {
    public string Text { get; init; } = "";
    public int TargetCount { get; init; }
}
