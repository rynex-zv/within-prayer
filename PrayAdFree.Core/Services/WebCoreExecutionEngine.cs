using System.Text.Json;
using PrayAdFree.Core.Contracts;
using PrayAdFree.Core.Models;

namespace PrayAdFree.Core.Services;

/// <param name="Settings">
/// The shared <see cref="AppSettings"/> model (same as native). Domains move here from <see cref="WebState"/>
/// one at a time; a missing value means the envelope predates the move and is migrated on restore.
/// </param>
public sealed record WebExecutionState(WebState State, AppRevision Revision, AppSettings? Settings = null);
public sealed record WebExecutionResult(object? Data, IReadOnlyList<AppEvent> Events, string State);

/// <summary>Deterministic browser Core boundary: persisted state plus an operation produces data, events, and replacement state.</summary>
public static class WebCoreExecutionEngine {
    public static WebExecutionResult Execute(string? stateJson, string method, JsonElement payload) {
        var persisted = Restore(stateJson);
        var dispatcher = new WebCoreRpcDispatcher(persisted.State, persisted.Revision, persisted.Settings);
        var data = dispatcher.Dispatch(method, payload);
        var events = dispatcher.DrainEvents();
        var replacement = new WebExecutionState(dispatcher.CaptureState(), dispatcher.CaptureRevision(), dispatcher.CaptureSettings());
        return new WebExecutionResult(data, events, JsonSerializer.Serialize(replacement, CoreJsonContext.Default.WebExecutionState));
    }

    private static WebExecutionState Restore(string? stateJson) {
        if (string.IsNullOrWhiteSpace(stateJson)) return Default();
        try {
            var envelope = JsonSerializer.Deserialize(stateJson, CoreJsonContext.Default.WebExecutionState);
            if (envelope?.State is not null && envelope.Revision is not null) {
                envelope.State.EnsureDefaults();
                envelope.State.ValidatePersisted();
                return envelope with { Settings = envelope.Settings ?? WebStateMigration.ToAppSettings(envelope.State) };
            }

            var legacy = JsonSerializer.Deserialize(stateJson, CoreJsonContext.Default.WebState);
            if (legacy is not null) {
                legacy.EnsureDefaults();
                legacy.ValidatePersisted();
                return new WebExecutionState(legacy, new AppRevision(0, new Dictionary<string, long>(), 0), WebStateMigration.ToAppSettings(legacy));
            }
            throw new InvalidDataException("Persisted WebAssembly state envelope is incomplete.");
        } catch (JsonException exception) {
            throw new InvalidDataException(
                "Persisted WebAssembly state is corrupt. It was not replaced with Amsterdam defaults.", exception);
        }
    }

    private static WebExecutionState Default() =>
        new(WebState.Default(), new AppRevision(0, new Dictionary<string, long>(), 0), new AppSettings());
}

/// <summary>One-time conversion of browser-only <see cref="WebState"/> data into the shared <see cref="AppSettings"/>.</summary>
public static class WebStateMigration {
    public static AppSettings ToAppSettings(WebState state) => new() {
        Tasbih = TasbihService.Normalize(new TasbihSettings {
            Presets = state.TasbihPresets.Select(preset => new TasbihPresetSettings {
                Id = preset.Id,
                Name = preset.Name,
                RepeatMode = TasbihService.FromWire(preset.RepeatMode),
                Items = preset.Items.Select(item => new TasbihItemSettings { Text = item.Text, TargetCount = item.TargetCount }).ToList()
            }).ToList(),
            SelectedPresetIndex = Math.Max(0, state.TasbihPresets.FindIndex(preset => preset.Id == state.SelectedTasbihPresetId)),
            Count = Math.Max(0, state.TasbihCount)
        })
    };
}
