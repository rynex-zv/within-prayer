using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// Holds <see cref="AppSettings"/> as an object (no JSON round trip per read). Used by the browser backend,
/// which persists the whole envelope itself after each call. Settings records are never mutated in place.
/// </summary>
public sealed class InMemorySettingsRepository : ISettingsRepository {
    private AppSettings _value;

    public InMemorySettingsRepository(AppSettings initial) {
        _value = CoordinateTimeZone.Normalize(initial);
    }

    public event EventHandler? Committed;

    public AppSettings Load() => _value;

    public void Save(AppSettings settings) {
        _value = CoordinateTimeZone.Normalize(settings ?? throw new ArgumentNullException(nameof(settings)));
        Committed?.Invoke(this, EventArgs.Empty);
    }
}
