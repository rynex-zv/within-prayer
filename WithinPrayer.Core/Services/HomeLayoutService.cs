using System.Text.Json;
using System.Text.Json.Nodes;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// The customizable Home screen for every platform. Browser (WASM) and native hosts call this over their own
/// <see cref="ISettingsRepository"/>, so grid rules, widget sizes, swapping, collision handling and the JSON
/// export/import format are identical everywhere. State lives in <see cref="AppSettings.Home"/>.
/// </summary>
public sealed class HomeLayoutService {
    public const string ExportFormat = "prayadfree.home-layout";
    public const int ExportVersion = 1;
    public const int MaxRows = 200;
    public const int MaxItems = 60;

    public static readonly string[] Methods = [
        "home.getSnapshot", "home.export", "home.import", "home.setMode", "home.addWidget", "home.moveWidget",
        "home.swapWidgets", "home.resizeWidget", "home.removeWidget", "home.copyLayout", "home.reset"
    ];

    public sealed record DeviceClass(string Id, int Columns);

    /// <summary>Device classes in display order. Columns define each device's grid.</summary>
    public static readonly IReadOnlyList<DeviceClass> DeviceClasses = [
        new("phone", 2), new("tablet", 4), new("desktop", 6), new("wide", 8)
    ];

    public static readonly string[] Modes = ["today", "custom"];

    public sealed record WidgetSize(int Width, int Height);
    public sealed record WidgetDefinition(string Id, IReadOnlyList<WidgetSize> Sizes);

    /// <summary>Every Home widget and the only sizes it may take (width × height in grid cells).</summary>
    public static readonly IReadOnlyList<WidgetDefinition> Widgets = [
        new("ruler", [new(3, 1), new(3, 2), new(4, 1), new(2, 1), new(2, 2), new(1, 2), new(1, 3), new(1, 4)]),
        new("sunPath", [new(2, 1), new(2, 2), new(3, 2)]),
        new("nextPrayer", [new(1, 1), new(2, 1)]),
        new("prayerList", [new(1, 2), new(2, 2), new(3, 1)]),
        new("hijriDate", [new(1, 1), new(2, 1)]),
        new("fasting", [new(1, 1), new(2, 1)]),
        new("tasbihCounter", [new(1, 1), new(1, 2)]),
        new("qada", [new(1, 1), new(2, 1)]),
        // The qada tracker's cards: record taps (with Undo), remaining, per prayer, today's plan, activity.
        new("qadaTap", [new(2, 1), new(2, 2), new(3, 1), new(4, 1)]),
        new("qadaRemaining", [new(1, 1), new(2, 1)]),
        new("qadaByPrayer", [new(1, 2), new(2, 2)]),
        new("qadaPlan", [new(1, 2), new(2, 1), new(2, 2)]),
        new("qadaActivity", [new(2, 1), new(3, 1), new(4, 1), new(2, 2)]),
        new("qibla", [new(1, 1), new(2, 2)]),
        new("calendarMonth", [new(2, 2), new(3, 2)]),
        new("moonPhase", [new(1, 1), new(2, 1), new(2, 2)]),
        new("occasions", [new(1, 1), new(2, 1), new(1, 2), new(2, 2)])
    ];

    private static readonly IReadOnlyDictionary<string, (string Widget, int Column, int Row, int Width, int Height)[]> Presets =
        new Dictionary<string, (string, int, int, int, int)[]>(StringComparer.Ordinal) {
            ["phone"] = [("nextPrayer", 0, 0, 2, 1), ("hijriDate", 0, 1, 1, 1), ("fasting", 1, 1, 1, 1), ("sunPath", 0, 2, 2, 2)],
            ["tablet"] = [("sunPath", 0, 0, 2, 2), ("nextPrayer", 2, 0, 2, 1), ("hijriDate", 2, 1, 1, 1), ("fasting", 3, 1, 1, 1)],
            ["desktop"] = [("sunPath", 0, 0, 3, 2), ("nextPrayer", 3, 0, 2, 1), ("hijriDate", 5, 0, 1, 1), ("fasting", 3, 1, 2, 1), ("prayerList", 0, 2, 2, 2)],
            ["wide"] = [("sunPath", 0, 0, 3, 2), ("nextPrayer", 3, 0, 2, 1), ("hijriDate", 5, 0, 2, 1), ("fasting", 3, 1, 2, 1), ("prayerList", 0, 2, 2, 2)]
        };

    private readonly ISettingsRepository _settings;

    public HomeLayoutService(ISettingsRepository settings) {
        _settings = settings;
    }

    public static bool Handles(string method) => Array.IndexOf(Methods, method) >= 0;

    public object Execute(string method, JsonElement payload, string language) {
        var settings = _settings.Load();
        var home = Normalize(settings.Home);
        if (method == "home.export") return new { json = Export(home), fileName = "pray-ad-free-home-layout.json" };

        var next = method switch {
            "home.getSnapshot" => home,
            "home.import" => Import(home, Required(payload, "json"), language),
            "home.setMode" => Update(home, DeviceId(payload), layout => layout with {
                Mode = AppInputContract.RequiredChoice(CorePayload.String(payload, "mode"), "home.mode", Modes)
            }),
            "home.addWidget" => Update(home, DeviceId(payload), layout => AddWidget(DeviceId(payload), layout, payload)),
            "home.moveWidget" => Update(home, DeviceId(payload), layout => Move(DeviceId(payload), layout, payload)),
            "home.swapWidgets" => Update(home, DeviceId(payload), layout => Swap(DeviceId(payload), layout, payload)),
            "home.resizeWidget" => Update(home, DeviceId(payload), layout => Resize(DeviceId(payload), layout, payload)),
            "home.removeWidget" => Update(home, DeviceId(payload), layout => {
                var id = Required(payload, "id");
                Find(layout, id);
                return layout with { Items = layout.Items.Where(item => item.Id != id).ToList(), Customized = true };
            }),
            "home.copyLayout" => CopyLayout(home, DeviceId(payload, "from"), DeviceId(payload, "to")),
            "home.reset" => Update(home, DeviceId(payload), layout => Default(DeviceId(payload)) with { Mode = layout.Mode }),
            _ => throw new ArgumentException($"Unknown Home method '{method}'.", nameof(method))
        };
        if (!ReferenceEquals(next, settings.Home)) _settings.Save(settings with { Home = next });
        return Snapshot(next, language);
    }

    public object Snapshot(string language) => Snapshot(Normalize(_settings.Load().Home), language);

    private static object Snapshot(HomeLayoutSettings home, string language) {
        string T(string key) => WebCatalog.Translate(language, key);
        return new {
            deviceOrder = DeviceClasses.Select(device => device.Id).ToArray(),
            modes = Modes,
            devices = DeviceClasses.ToDictionary(device => device.Id, device => {
                var layout = home.Devices[device.Id];
                return (object)new {
                    device = device.Id,
                    label = T($"homeDevice_{device.Id}"),
                    columns = device.Columns,
                    mode = layout.Mode,
                    rows = layout.Items.Count == 0 ? 0 : layout.Items.Max(item => item.Row + item.Height),
                    items = layout.Items.Select(item => new {
                        id = item.Id,
                        widget = item.Widget,
                        label = T($"homeWidget_{item.Widget}"),
                        column = item.Column,
                        row = item.Row,
                        width = item.Width,
                        height = item.Height,
                        sizes = SizesFor(item.Widget, device.Columns).Select(size => new { width = size.Width, height = size.Height }).ToArray()
                    }).ToArray()
                };
            }),
            catalog = Widgets.Select(widget => new {
                id = widget.Id,
                label = T($"homeWidget_{widget.Id}"),
                description = T($"homeWidgetDescription_{widget.Id}"),
                sizes = widget.Sizes.Select(size => new { width = size.Width, height = size.Height }).ToArray(),
                sizesByDevice = DeviceClasses.ToDictionary(device => device.Id,
                    device => SizesFor(widget.Id, device.Columns).Select(size => new { width = size.Width, height = size.Height }).ToArray())
            }).ToArray()
        };
    }

    // ---------- Normalization ----------

    /// <summary>Every device present, every item valid (known widget, allowed size, inside the grid, no overlap, unique id).</summary>
    public static HomeLayoutSettings Normalize(HomeLayoutSettings? home) {
        home ??= new HomeLayoutSettings();
        var changed = false;
        var devices = new Dictionary<string, HomeDeviceLayout>(StringComparer.Ordinal);
        foreach (var device in DeviceClasses) {
            if (!home.Devices.TryGetValue(device.Id, out var layout) || layout is null) {
                devices[device.Id] = Default(device.Id);
                changed = true;
                continue;
            }
            var mode = Array.IndexOf(Modes, layout.Mode) >= 0 ? layout.Mode : "today";
            var source = layout.Customized ? layout.Items : Default(device.Id).Items;
            var items = Clean(device, source);
            var next = new HomeDeviceLayout { Mode = mode, Customized = layout.Customized, Items = items };
            if (mode != layout.Mode || !SameItems(items, layout.Items)) changed = true;
            devices[device.Id] = next;
        }
        if (home.Devices.Keys.Any(key => DeviceClasses.All(device => device.Id != key))) changed = true;
        return changed ? new HomeLayoutSettings { Devices = devices } : home;
    }

    private static List<HomeWidgetPlacement> Clean(DeviceClass device, IReadOnlyList<HomeWidgetPlacement> source) {
        var result = new List<HomeWidgetPlacement>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in source.OrderBy(item => item.Row).ThenBy(item => item.Column)) {
            if (result.Count >= MaxItems || item is null) continue;
            if (!IsAllowed(item.Widget, item.Width, item.Height, device.Columns)) continue;
            if (item.Column < 0 || item.Row < 0 || item.Column + item.Width > device.Columns || item.Row + item.Height > MaxRows) continue;
            if (result.Any(other => Overlaps(other, item))) continue;
            var id = string.IsNullOrWhiteSpace(item.Id) || ids.Contains(item.Id) ? NewId(item.Widget, ids) : item.Id;
            ids.Add(id);
            result.Add(item with { Id = id });
        }
        return result;
    }

    private static bool SameItems(IReadOnlyList<HomeWidgetPlacement> a, IReadOnlyList<HomeWidgetPlacement> b) =>
        a.Count == b.Count && a.Zip(b).All(pair => pair.First == pair.Second);

    public static HomeDeviceLayout Default(string deviceId) {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var items = Presets[deviceId].Select(preset => {
            var id = NewId(preset.Widget, ids);
            ids.Add(id);
            return new HomeWidgetPlacement { Id = id, Widget = preset.Widget, Column = preset.Column, Row = preset.Row, Width = preset.Width, Height = preset.Height };
        }).ToList();
        return new HomeDeviceLayout { Mode = "today", Customized = false, Items = items };
    }

    // ---------- Operations ----------

    private static HomeLayoutSettings Update(HomeLayoutSettings home, string deviceId, Func<HomeDeviceLayout, HomeDeviceLayout> change) {
        var current = home.Devices[deviceId];
        var next = change(current);
        if (ReferenceEquals(next, current) || (next.Mode == current.Mode && next.Customized == current.Customized && SameItems(next.Items, current.Items))) {
            return home;
        }
        var devices = new Dictionary<string, HomeDeviceLayout>(home.Devices, StringComparer.Ordinal) { [deviceId] = next };
        return new HomeLayoutSettings { Devices = devices };
    }

    private static HomeDeviceLayout AddWidget(string deviceId, HomeDeviceLayout layout, JsonElement payload) {
        var columns = Columns(deviceId);
        var widget = Required(payload, "widget");
        var definition = Widgets.FirstOrDefault(item => item.Id == widget)
            ?? throw new ArgumentException($"Unknown widget '{widget}'.", "widget");
        if (layout.Items.Count >= MaxItems) throw new ArgumentException($"A Home screen holds at most {MaxItems} widgets.");
        var allowed = SizesFor(widget, columns);
        if (allowed.Count == 0) throw new ArgumentException($"Widget '{widget}' does not fit a {columns}-column grid.", "widget");
        var width = CorePayload.Int(payload, "width");
        var height = CorePayload.Int(payload, "height");
        var size = width is null && height is null ? allowed[0] : allowed.FirstOrDefault(item => item.Width == width && item.Height == height)
            ?? throw new ArgumentException($"Size {width}x{height} is not allowed for '{widget}' on this device.", "width");
        var column = CorePayload.Int(payload, "column");
        var row = CorePayload.Int(payload, "row");
        var ids = layout.Items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var placed = new HomeWidgetPlacement { Id = NewId(definition.Id, ids), Widget = definition.Id, Width = size.Width, Height = size.Height };
        var items = layout.Items.ToList();
        if (column is not null && row is not null) {
            placed = placed with { Column = Math.Clamp(column.Value, 0, columns - size.Width), Row = Math.Clamp(row.Value, 0, MaxRows - size.Height) };
            items.Add(placed);
            items = ResolveCollisions(items, columns, placed.Id);
        } else {
            var (freeColumn, freeRow) = FirstFree(items, columns, size.Width, size.Height, 0);
            items.Add(placed with { Column = freeColumn, Row = freeRow });
        }
        return layout with { Items = Ordered(items), Customized = true };
    }

    private static HomeDeviceLayout Move(string deviceId, HomeDeviceLayout layout, JsonElement payload) {
        var columns = Columns(deviceId);
        var item = Find(layout, Required(payload, "id"));
        var column = CorePayload.Int(payload, "column") ?? throw new ArgumentException("'column' is required.", "column");
        var row = CorePayload.Int(payload, "row") ?? throw new ArgumentException("'row' is required.", "row");
        var moved = item with { Column = Math.Clamp(column, 0, columns - item.Width), Row = Math.Clamp(row, 0, MaxRows - item.Height) };
        if (moved == item) return layout;
        var items = layout.Items.Select(other => other.Id == item.Id ? moved : other).ToList();
        return layout with { Items = Ordered(ResolveCollisions(items, columns, moved.Id)), Customized = true };
    }

    /// <summary>Dropping one widget on another swaps their places; sizes stay, and anything they now cover moves down.</summary>
    private static HomeDeviceLayout Swap(string deviceId, HomeDeviceLayout layout, JsonElement payload) {
        var columns = Columns(deviceId);
        var first = Find(layout, Required(payload, "first"));
        var second = Find(layout, Required(payload, "second"));
        if (first.Id == second.Id) return layout;
        var movedFirst = first with { Column = Math.Min(second.Column, columns - first.Width), Row = second.Row };
        var movedSecond = second with { Column = Math.Min(first.Column, columns - second.Width), Row = first.Row };
        var items = layout.Items.Select(item => item.Id == first.Id ? movedFirst : item.Id == second.Id ? movedSecond : item).ToList();
        return layout with { Items = Ordered(ResolveCollisions(items, columns, movedFirst.Id, movedSecond.Id)), Customized = true };
    }

    private static HomeDeviceLayout Resize(string deviceId, HomeDeviceLayout layout, JsonElement payload) {
        var columns = Columns(deviceId);
        var item = Find(layout, Required(payload, "id"));
        var width = CorePayload.Int(payload, "width") ?? throw new ArgumentException("'width' is required.", "width");
        var height = CorePayload.Int(payload, "height") ?? throw new ArgumentException("'height' is required.", "height");
        if (!IsAllowed(item.Widget, width, height, columns)) {
            throw new ArgumentException($"Size {width}x{height} is not allowed for '{item.Widget}' on this device.", "width");
        }
        var resized = item with { Width = width, Height = height, Column = Math.Min(item.Column, columns - width) };
        if (resized == item) return layout;
        var items = layout.Items.Select(other => other.Id == item.Id ? resized : other).ToList();
        return layout with { Items = Ordered(ResolveCollisions(items, columns, resized.Id)), Customized = true };
    }

    private static HomeLayoutSettings CopyLayout(HomeLayoutSettings home, string from, string to) {
        if (from == to) return home;
        var columns = Columns(to);
        var source = home.Devices[from];
        var items = new List<HomeWidgetPlacement>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in source.Items.OrderBy(item => item.Row).ThenBy(item => item.Column)) {
            var allowed = SizesFor(item.Widget, columns);
            var size = allowed.FirstOrDefault(size => size.Width == item.Width && size.Height == item.Height)
                ?? allowed.OrderByDescending(size => size.Width * size.Height).FirstOrDefault();
            if (size is null || items.Count >= MaxItems) continue;
            var (column, row) = FirstFree(items, columns, size.Width, size.Height, 0);
            var id = NewId(item.Widget, ids);
            ids.Add(id);
            items.Add(new HomeWidgetPlacement { Id = id, Widget = item.Widget, Column = column, Row = row, Width = size.Width, Height = size.Height });
        }
        var devices = new Dictionary<string, HomeDeviceLayout>(home.Devices, StringComparer.Ordinal) {
            [to] = new HomeDeviceLayout { Mode = source.Mode, Customized = true, Items = Ordered(items) }
        };
        return new HomeLayoutSettings { Devices = devices };
    }

    /// <summary>Keeps the fixed widgets where they are and moves every widget they cover to the nearest free place below.</summary>
    private static List<HomeWidgetPlacement> ResolveCollisions(List<HomeWidgetPlacement> items, int columns, params string[] fixedIds) {
        var placed = items.Where(item => fixedIds.Contains(item.Id)).ToList();
        if (placed.Count == 2 && Overlaps(placed[0], placed[1])) {
            // Two fixed widgets of different sizes can still overlap after a swap: the second one yields.
            var yielding = placed[1];
            placed.RemoveAt(1);
            var (column, row) = FirstFree(placed, columns, yielding.Width, yielding.Height, yielding.Row);
            placed.Add(yielding with { Column = column, Row = row });
        }
        foreach (var item in items.Where(item => !fixedIds.Contains(item.Id)).OrderBy(item => item.Row).ThenBy(item => item.Column)) {
            if (!placed.Any(other => Overlaps(other, item))) {
                placed.Add(item);
                continue;
            }
            var (column, row) = FirstFree(placed, columns, item.Width, item.Height, item.Row);
            placed.Add(item with { Column = column, Row = row });
        }
        if (placed.Any(item => item.Row + item.Height > MaxRows)) throw new ArgumentException($"A Home screen holds at most {MaxRows} rows.");
        return placed;
    }

    private static (int Column, int Row) FirstFree(IReadOnlyList<HomeWidgetPlacement> items, int columns, int width, int height, int startRow) {
        for (var row = Math.Max(0, startRow); row + height <= MaxRows; row++) {
            for (var column = 0; column + width <= columns; column++) {
                var candidate = new HomeWidgetPlacement { Column = column, Row = row, Width = width, Height = height };
                if (!items.Any(item => Overlaps(item, candidate))) return (column, row);
            }
        }
        throw new ArgumentException($"A Home screen holds at most {MaxRows} rows.");
    }

    // ---------- Export / import ----------

    public static string Export(HomeLayoutSettings home) {
        var devices = new JsonObject();
        foreach (var device in DeviceClasses) {
            var layout = home.Devices[device.Id];
            var items = new JsonArray();
            foreach (var item in layout.Items) {
                items.Add(new JsonObject {
                    ["widget"] = item.Widget,
                    ["column"] = item.Column,
                    ["row"] = item.Row,
                    ["width"] = item.Width,
                    ["height"] = item.Height
                });
            }
            devices[device.Id] = new JsonObject { ["mode"] = layout.Mode, ["items"] = items };
        }
        var document = new JsonObject {
            ["format"] = ExportFormat,
            ["version"] = ExportVersion,
            ["devices"] = devices
        };
        return document.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// Strict import: the whole document is checked before anything changes. Devices missing from the document keep
    /// their current layout. Any unknown widget, disallowed size, out-of-grid position or overlap rejects the file.
    /// </summary>
    public static HomeLayoutSettings Import(HomeLayoutSettings home, string json, string language) {
        [System.Diagnostics.CodeAnalysis.DoesNotReturn]
        void Fail(string detail) => throw new ArgumentException($"{WebCatalog.Translate(language, "homeImportInvalid")}: {detail}");
        JsonDocument document;
        try {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        } catch (JsonException) {
            Fail("not valid JSON");
            throw;
        }
        using (document) {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) Fail("expected a JSON object");
            if (!root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String || format.GetString() != ExportFormat) {
                Fail($"'format' must be \"{ExportFormat}\"");
            }
            if (!root.TryGetProperty("version", out var version) || !version.TryGetInt32(out var versionNumber) || versionNumber != ExportVersion) {
                Fail($"'version' must be {ExportVersion}");
            }
            if (!root.TryGetProperty("devices", out var devicesNode) || devicesNode.ValueKind != JsonValueKind.Object) Fail("'devices' must be an object");

            var devices = new Dictionary<string, HomeDeviceLayout>(home.Devices, StringComparer.Ordinal);
            var imported = 0;
            foreach (var property in devicesNode.EnumerateObject()) {
                var device = DeviceClasses.FirstOrDefault(item => item.Id == property.Name);
                if (device is null) Fail($"unknown device '{property.Name}'");
                var node = property.Value;
                if (node.ValueKind != JsonValueKind.Object) Fail($"devices.{device!.Id} must be an object");
                var mode = node.TryGetProperty("mode", out var modeNode) && modeNode.ValueKind == JsonValueKind.String ? modeNode.GetString() : null;
                if (mode is null || Array.IndexOf(Modes, mode) < 0) Fail($"devices.{device!.Id}.mode must be \"today\" or \"custom\"");
                if (!node.TryGetProperty("items", out var itemsNode) || itemsNode.ValueKind != JsonValueKind.Array) Fail($"devices.{device!.Id}.items must be an array");
                if (itemsNode.GetArrayLength() > MaxItems) Fail($"devices.{device!.Id} has more than {MaxItems} widgets");

                var items = new List<HomeWidgetPlacement>();
                var ids = new HashSet<string>(StringComparer.Ordinal);
                var index = 0;
                foreach (var itemNode in itemsNode.EnumerateArray()) {
                    var path = $"devices.{device!.Id}.items[{index++}]";
                    if (itemNode.ValueKind != JsonValueKind.Object) Fail($"{path} must be an object");
                    var widget = itemNode.TryGetProperty("widget", out var widgetNode) && widgetNode.ValueKind == JsonValueKind.String ? widgetNode.GetString()! : "";
                    if (Widgets.All(item => item.Id != widget)) Fail($"{path}: unknown widget '{widget}'");
                    int Number(string name) => itemNode.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : int.MinValue;
                    var placement = new HomeWidgetPlacement {
                        Widget = widget, Column = Number("column"), Row = Number("row"), Width = Number("width"), Height = Number("height")
                    };
                    if (!IsAllowed(widget, placement.Width, placement.Height, device.Columns)) {
                        Fail($"{path}: size {placement.Width}x{placement.Height} is not allowed for '{widget}' on {device.Id}");
                    }
                    if (placement.Column < 0 || placement.Row < 0 || placement.Column + placement.Width > device.Columns || placement.Row + placement.Height > MaxRows) {
                        Fail($"{path}: position is outside the {device.Columns}-column grid");
                    }
                    if (items.Any(other => Overlaps(other, placement))) Fail($"{path}: overlaps another widget");
                    var id = NewId(widget, ids);
                    ids.Add(id);
                    items.Add(placement with { Id = id });
                }
                devices[device!.Id] = new HomeDeviceLayout { Mode = mode!, Customized = true, Items = Ordered(items) };
                imported++;
            }
            if (imported == 0) Fail("no devices to import");
            return new HomeLayoutSettings { Devices = devices };
        }
    }

    // ---------- Helpers ----------

    private static IReadOnlyList<WidgetSize> SizesFor(string widget, int columns) =>
        Widgets.FirstOrDefault(item => item.Id == widget)?.Sizes.Where(size => size.Width <= columns).ToArray() ?? [];

    private static bool IsAllowed(string widget, int width, int height, int columns) =>
        SizesFor(widget, columns).Any(size => size.Width == width && size.Height == height);

    private static bool Overlaps(HomeWidgetPlacement a, HomeWidgetPlacement b) =>
        a.Column < b.Column + b.Width && b.Column < a.Column + a.Width && a.Row < b.Row + b.Height && b.Row < a.Row + a.Height;

    private static List<HomeWidgetPlacement> Ordered(IEnumerable<HomeWidgetPlacement> items) =>
        items.OrderBy(item => item.Row).ThenBy(item => item.Column).ToList();

    private static string NewId(string widget, ISet<string> used) {
        for (var suffix = 1; ; suffix++) {
            var id = $"{widget}-{suffix}";
            if (!used.Contains(id)) return id;
        }
    }

    private static int Columns(string deviceId) => DeviceClasses.First(device => device.Id == deviceId).Columns;

    private static string DeviceId(JsonElement payload, string name = "device") =>
        AppInputContract.RequiredChoice(CorePayload.String(payload, name), $"home.{name}", DeviceClasses.Select(device => device.Id).ToArray());

    private static HomeWidgetPlacement Find(HomeDeviceLayout layout, string id) =>
        layout.Items.FirstOrDefault(item => item.Id == id) ?? throw new ArgumentException($"No widget with id '{id}'.", "id");

    private static string Required(JsonElement payload, string name) {
        var value = CorePayload.String(payload, name);
        return string.IsNullOrWhiteSpace(value) ? throw new ArgumentException($"'{name}' is required.", name) : value;
    }
}
