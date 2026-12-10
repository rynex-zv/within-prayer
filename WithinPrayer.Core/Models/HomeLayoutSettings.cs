using System.Collections.Generic;

namespace WithinPrayer.Core.Models;

/// <summary>
/// The customizable Home screen. Each device class (phone, tablet, desktop, wide) has its own independent layout;
/// a device either shows the default Today page ("today") or its own widget grid ("custom").
/// </summary>
public sealed record HomeLayoutSettings {
    /// <summary>Keyed by device id ("phone", "tablet", "desktop", "wide"). Missing devices use their defaults.</summary>
    public Dictionary<string, HomeDeviceLayout> Devices { get; init; } = new();
}

public sealed record HomeDeviceLayout {
    /// <summary>"today" (default Today page) or "custom" (widget grid).</summary>
    public string Mode { get; init; } = "today";
    /// <summary>True once the user (or an import) owns the item list; false means "use the device preset".</summary>
    public bool Customized { get; init; }
    public List<HomeWidgetPlacement> Items { get; init; } = new();
}

/// <summary>A widget on the grid. Column/row are 0-based logical cells from the reading-start side; size is in cells.</summary>
public sealed record HomeWidgetPlacement {
    public string Id { get; init; } = "";
    public string Widget { get; init; } = "";
    public int Column { get; init; }
    public int Row { get; init; }
    public int Width { get; init; } = 1;
    public int Height { get; init; } = 1;
}
