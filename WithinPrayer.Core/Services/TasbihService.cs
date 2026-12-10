using System.Text.Json;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// The Tasbih domain for every platform. Browser (WASM) and native hosts both call this over their own
/// <see cref="ISettingsRepository"/>, so presets, IDs, counting, sequence progress and validation are identical.
/// State lives in <see cref="AppSettings.Tasbih"/> (presets with stable IDs, selected preset, persisted count).
/// </summary>
public sealed class TasbihService {
    public const string DefaultItemText = "Tasbih_SubhanAllah";
    public const int DefaultTargetCount = 33;

    private static readonly IReadOnlyDictionary<string, string> DefaultPresetIds = new Dictionary<string, string>(StringComparer.Ordinal) {
        ["TasbihPreset_AfterPrayer"] = "after-prayer",
        ["TasbihPreset_Hundred"] = "hundred",
        ["TasbihPreset_Salawat"] = "salawat"
    };

    public static readonly string[] Methods = [
        "tasbih.getSnapshot", "tasbih.increment", "tasbih.reset", "tasbih.selectPreset",
        "tasbih.addPreset", "tasbih.updatePreset", "tasbih.removePreset",
        "tasbih.addItem", "tasbih.updateItem", "tasbih.moveItem", "tasbih.removeItem"
    ];

    private readonly ISettingsRepository _settings;
    private readonly TasbihProgressCalculator _calculator = new();

    public TasbihService(ISettingsRepository settings) {
        _settings = settings;
    }

    public static bool Handles(string method) => Array.IndexOf(Methods, method) >= 0;

    public object Execute(string method, JsonElement payload, string language) {
        var settings = Load();
        var tasbih = settings.Tasbih;
        var next = method switch {
            "tasbih.getSnapshot" => tasbih,
            "tasbih.increment" => tasbih with { Count = _calculator.GetNextCount(Selected(tasbih), tasbih.Count) },
            "tasbih.reset" => tasbih with { Count = 0 },
            "tasbih.selectPreset" => SelectPreset(tasbih, CorePayload.String(payload, "id")),
            "tasbih.addPreset" => AddPreset(tasbih, CorePayload.String(payload, "name"), language),
            "tasbih.updatePreset" => UpdatePreset(tasbih, payload),
            "tasbih.removePreset" => RemovePreset(tasbih, CorePayload.String(payload, "id")),
            "tasbih.addItem" => AddItem(tasbih, payload),
            "tasbih.updateItem" => UpdateItem(tasbih, payload),
            "tasbih.moveItem" => MoveItem(tasbih, payload),
            "tasbih.removeItem" => RemoveItem(tasbih, payload),
            _ => throw new ArgumentException($"Unknown Tasbih method '{method}'.", nameof(method))
        };
        if (!ReferenceEquals(next, tasbih)) _settings.Save(settings with { Tasbih = next });
        return Snapshot(next, language);
    }

    public object Snapshot(string language) => Snapshot(Load().Tasbih, language);

    /// <summary>Widget input for the selected preset: same current phrase and progress as the Tasbih screen.</summary>
    public static (string PresetName, string ItemText, int Count, int Target) WidgetInput(TasbihSettings tasbih) {
        var normalized = Normalize(tasbih);
        var preset = Selected(normalized);
        var progress = new TasbihProgressCalculator().BuildSnapshot(preset, normalized.Count);
        var text = string.IsNullOrWhiteSpace(progress.CurrentText) ? preset.Items[0].Text : progress.CurrentText;
        return (preset.Name, text, progress.LocalCount, progress.LocalTarget > 0 ? progress.LocalTarget : preset.Items[0].TargetCount);
    }

    private object Snapshot(TasbihSettings tasbih, string language) {
        var labels = WebCatalog.Labels(language);
        string Text(string value) =>
            !string.IsNullOrWhiteSpace(value) && labels.TryGetValue(value.Trim(), out var translated) ? translated : value;

        var preset = Selected(tasbih);
        var total = _calculator.GetTotalTarget(preset);
        object View(int count) {
            var progress = _calculator.BuildSnapshot(preset, count);
            return new {
                count,
                currentPhrase = Text(string.IsNullOrWhiteSpace(progress.CurrentText) ? preset.Items[0].Text : progress.CurrentText),
                progressText = $"{Math.Min(count, total)} / {total}",
                isPresetSelectionEnabled = count == 0
            };
        }
        var progress = _calculator.BuildSnapshot(preset, tasbih.Count);
        return new {
            count = tasbih.Count,
            currentPhrase = Text(string.IsNullOrWhiteSpace(progress.CurrentText) ? preset.Items[0].Text : progress.CurrentText),
            progressText = $"{Math.Min(tasbih.Count, total)} / {total}",
            isPresetSelectionEnabled = tasbih.Count == 0,
            // The screen after one more tap, computed by the same rule. The UI shows it the moment the user taps
            // (no bridge wait) and the increment command confirms it; the rule stays in Core on every platform.
            next = View(_calculator.GetNextCount(preset, tasbih.Count)),
            selectedPresetId = preset.Id,
            presets = tasbih.Presets.Select(item => new {
                id = item.Id,
                name = Text(item.Name),
                repeatMode = ToWire(item.RepeatMode),
                items = item.Items.Select(entry => new { text = Text(entry.Text), targetCount = entry.TargetCount }).ToArray()
            }).ToArray()
        };
    }

    /// <summary>Loads settings with valid Tasbih state (defaults, stable IDs, clamped selection), persisting any repair.</summary>
    private AppSettings Load() {
        var settings = _settings.Load();
        var normalized = Normalize(settings.Tasbih);
        if (ReferenceEquals(normalized, settings.Tasbih)) return settings;
        settings = settings with { Tasbih = normalized };
        _settings.Save(settings);
        return settings;
    }

    public static TasbihSettings Normalize(TasbihSettings tasbih) {
        var source = tasbih.Presets.Count == 0 ? TasbihDefaults.BuildDefaults() with { Count = 0 } : tasbih;
        var changed = !ReferenceEquals(source, tasbih);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var presets = new List<TasbihPresetSettings>(source.Presets.Count);
        foreach (var preset in source.Presets) {
            var next = preset;
            if (next.Items.Count == 0) {
                next = next with { Items = [new TasbihItemSettings { Text = DefaultItemText, TargetCount = DefaultTargetCount }] };
                changed = true;
            }
            if (string.IsNullOrWhiteSpace(next.Id) || used.Contains(next.Id)) {
                var baseId = DefaultPresetIds.TryGetValue(next.Name, out var known) ? known : Slug(next.Name);
                next = next with { Id = UniqueId(baseId, used) };
                changed = true;
            }
            used.Add(next.Id);
            presets.Add(next);
        }

        var selected = Math.Clamp(source.SelectedPresetIndex, 0, presets.Count - 1);
        var count = Math.Max(0, source.Count);
        if (!changed && selected == source.SelectedPresetIndex && count == source.Count) return tasbih;
        return source with { Presets = presets, SelectedPresetIndex = selected, Count = count };
    }

    private static TasbihPresetSettings Selected(TasbihSettings tasbih) => tasbih.Presets[tasbih.SelectedPresetIndex];

    private static int IndexOf(TasbihSettings tasbih, string? id) {
        var index = tasbih.Presets.FindIndex(item => item.Id == id);
        return index >= 0 ? index : throw new ArgumentException($"Unknown Tasbih preset ID '{id ?? "<missing>"}'.", nameof(id));
    }

    private static TasbihSettings SelectPreset(TasbihSettings tasbih, string? id) {
        var index = IndexOf(tasbih, id);
        if (index == tasbih.SelectedPresetIndex) return tasbih;
        if (tasbih.Count != 0) throw new InvalidOperationException("Reset Tasbih before changing presets.");
        return tasbih with { SelectedPresetIndex = index };
    }

    private static TasbihSettings AddPreset(TasbihSettings tasbih, string? name, string language) {
        var normalizedName = string.IsNullOrWhiteSpace(name) ? WebCatalog.Translate(language, "newPresetName") : name.Trim();
        var used = tasbih.Presets.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var preset = new TasbihPresetSettings {
            Id = UniqueId(Slug(normalizedName), used),
            Name = normalizedName,
            RepeatMode = TasbihRepeatMode.None,
            Items = [new TasbihItemSettings { Text = DefaultItemText, TargetCount = DefaultTargetCount }]
        };
        return tasbih with { Presets = [.. tasbih.Presets, preset], SelectedPresetIndex = tasbih.Presets.Count, Count = 0 };
    }

    private static TasbihSettings UpdatePreset(TasbihSettings tasbih, JsonElement payload) {
        var index = IndexOf(tasbih, CorePayload.String(payload, "id"));
        var preset = tasbih.Presets[index];
        var name = CorePayload.String(payload, "name");
        var repeatMode = FromWire(CorePayload.String(payload, "repeatMode") ?? ToWire(preset.RepeatMode));
        return Replace(tasbih, index, preset with {
            Name = string.IsNullOrWhiteSpace(name) ? preset.Name : name.Trim(),
            RepeatMode = repeatMode
        }, resetCount: false);
    }

    private static TasbihSettings RemovePreset(TasbihSettings tasbih, string? id) {
        var index = IndexOf(tasbih, id);
        if (tasbih.Presets.Count <= 1) throw new InvalidOperationException("The last Tasbih preset cannot be removed.");
        var presets = tasbih.Presets.Where((_, position) => position != index).ToList();
        var selected = tasbih.SelectedPresetIndex == index ? 0
            : tasbih.SelectedPresetIndex > index ? tasbih.SelectedPresetIndex - 1
            : tasbih.SelectedPresetIndex;
        return tasbih with { Presets = presets, SelectedPresetIndex = selected, Count = 0 };
    }

    private static TasbihSettings AddItem(TasbihSettings tasbih, JsonElement payload) {
        var index = PresetIndexFor(tasbih, payload);
        var text = CorePayload.String(payload, "text");
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Tasbih item text is required.", "text");
        var target = CorePayload.Int(payload, "targetCount") ?? DefaultTargetCount;
        if (target <= 0) throw new ArgumentOutOfRangeException("targetCount", target, "Tasbih target must be positive.");
        var preset = tasbih.Presets[index];
        return Replace(tasbih, index, preset with { Items = [.. preset.Items, new TasbihItemSettings { Text = text.Trim(), TargetCount = target }] }, resetCount: true);
    }

    private static TasbihSettings UpdateItem(TasbihSettings tasbih, JsonElement payload) {
        var index = PresetIndexFor(tasbih, payload);
        var preset = tasbih.Presets[index];
        var itemIndex = ItemIndex(preset, payload);
        var item = preset.Items[itemIndex];
        var text = CorePayload.String(payload, "text") ?? item.Text;
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Tasbih item text cannot be empty.", "text");
        var target = CorePayload.Int(payload, "targetCount") ?? item.TargetCount;
        if (target <= 0) throw new ArgumentOutOfRangeException("targetCount", target, "Tasbih target must be positive.");
        var items = preset.Items.ToList();
        items[itemIndex] = item with { Text = text.Trim(), TargetCount = target };
        return Replace(tasbih, index, preset with { Items = items }, resetCount: true);
    }

    private static TasbihSettings MoveItem(TasbihSettings tasbih, JsonElement payload) {
        var index = PresetIndexFor(tasbih, payload);
        var preset = tasbih.Presets[index];
        var itemIndex = ItemIndex(preset, payload);
        var direction = CorePayload.String(payload, "direction");
        if (direction is not ("up" or "down")) throw new ArgumentException($"Unknown Tasbih move direction '{direction}'.");
        var target = direction == "up" ? itemIndex - 1 : itemIndex + 1;
        if (target < 0 || target >= preset.Items.Count) throw new InvalidOperationException("Tasbih item cannot move beyond the collection boundary.");
        var items = preset.Items.ToList();
        (items[itemIndex], items[target]) = (items[target], items[itemIndex]);
        return Replace(tasbih, index, preset with { Items = items }, resetCount: true);
    }

    private static TasbihSettings RemoveItem(TasbihSettings tasbih, JsonElement payload) {
        var index = PresetIndexFor(tasbih, payload);
        var preset = tasbih.Presets[index];
        if (preset.Items.Count <= 1) throw new InvalidOperationException("The last Tasbih item cannot be removed.");
        var itemIndex = ItemIndex(preset, payload);
        return Replace(tasbih, index, preset with { Items = preset.Items.Where((_, position) => position != itemIndex).ToList() }, resetCount: true);
    }

    private static int PresetIndexFor(TasbihSettings tasbih, JsonElement payload) {
        var id = CorePayload.String(payload, "presetId");
        return id is null ? tasbih.SelectedPresetIndex : IndexOf(tasbih, id);
    }

    private static int ItemIndex(TasbihPresetSettings preset, JsonElement payload) {
        var index = CorePayload.Int(payload, "index") ?? -1;
        return index >= 0 && index < preset.Items.Count
            ? index
            : throw new ArgumentOutOfRangeException("index", index, "Unknown Tasbih item index.");
    }

    private static TasbihSettings Replace(TasbihSettings tasbih, int index, TasbihPresetSettings preset, bool resetCount) {
        var presets = tasbih.Presets.ToList();
        presets[index] = preset;
        return tasbih with { Presets = presets, Count = resetCount ? 0 : tasbih.Count };
    }

    public static string ToWire(TasbihRepeatMode mode) => mode switch {
        TasbihRepeatMode.RepeatContinue => "Continue",
        TasbihRepeatMode.RepeatReset => "Reset",
        _ => "None"
    };

    public static TasbihRepeatMode FromWire(string? mode) => mode switch {
        "Continue" or "Loop" => TasbihRepeatMode.RepeatContinue,
        "Reset" or "Sequence" => TasbihRepeatMode.RepeatReset,
        "None" => TasbihRepeatMode.None,
        _ => throw new ArgumentException($"Unknown Tasbih repeat mode '{mode ?? "<missing>"}'.")
    };

    public static string Slug(string value) {
        var chars = (value ?? "").ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray();
        var slug = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return string.IsNullOrWhiteSpace(slug) ? "preset" : slug;
    }

    private static string UniqueId(string baseId, ISet<string> used) {
        var id = baseId;
        for (var suffix = 2; used.Contains(id); suffix++) id = $"{baseId}-{suffix}";
        return id;
    }
}

/// <summary>Strict JSON payload readers shared by Core domain services.</summary>
public static class CorePayload {
    public static string? String(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value)
            ? value.ValueKind switch {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.GetRawText(),
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                _ => throw new ArgumentException($"'{name}' must be a string.", name)
            }
            : null;

    public static int? Int(JsonElement payload, string name) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch {
            JsonValueKind.Number when value.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(value.GetString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed) => parsed,
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => throw new ArgumentException($"'{name}' must be an integer.", name)
        };
    }
}
