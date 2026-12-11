using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace WithinPrayer.Services;

public sealed class GeoService : IGeoLookupService {
    private const int CacheSchemaVersion = 1;
    private const double DefaultRadiusKm = 20;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromDays(30);
    private static readonly TimeSpan MinRequestInterval = TimeSpan.FromSeconds(1);

    private readonly IReadOnlyList<IGeoProvider> _providers;
    private readonly string _cachePath;
    private readonly List<GeoCacheEntry> _cacheEntries = new();
    private readonly SemaphoreSlim _requestLock = new(1, 1);
    private readonly SemaphoreSlim _cacheLock = new(1, 1);
    /// <summary>Each provider gets this long; a dead server must not use up the caller's whole wait.</summary>
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(5);
    /// <summary>A provider that failed is skipped this long, so a server that is gone costs one timeout, not one per lookup.</summary>
    private static readonly TimeSpan FailedProviderPause = TimeSpan.FromMinutes(10);
    private readonly Dictionary<IGeoProvider, DateTime> _pausedUntilUtc = new();
    private DateTime _lastRequestUtc = DateTime.MinValue;
    /// <summary>Whether this app may use the network now. A lookup that fails while it may not says nothing about the
    /// server, so the server is not paused for it (Android blocks background apps under battery saver).</summary>
    private readonly Func<bool> _networkUsable;

    public GeoService(IEnumerable<IGeoProvider> providers, string cachePath, Func<bool>? networkUsable = null) {
        _providers = providers.ToList();
        _cachePath = cachePath;
        _networkUsable = networkUsable ?? (() => true);
        LoadCache();
    }

    public async Task<GeoLocationResult?> ReverseAsync(double latitude, double longitude, CancellationToken cancellationToken) {
        var cached = TryGetCached(latitude, longitude);
        if (cached != null) {
            return cached;
        }

        var result = await TryProvidersAsync((p, token) => p.ReverseAsync(latitude, longitude, token), cancellationToken).ConfigureAwait(false);
        if (result != null) {
            await AddCacheAsync(result, DefaultRadiusKm).ConfigureAwait(false);
        }

        return result;
    }

    public IReadOnlyList<GeoLocationResult> GetKnownPlaces() {
        var cached = _cacheEntries
            .Where(entry => (DateTime.UtcNow - entry.TimestampUtc) <= CacheTtl)
            .Select(entry => new GeoLocationResult {
                City = entry.City,
                Country = entry.Country,
                CountryCode = entry.CountryCode,
                Latitude = entry.Latitude,
                Longitude = entry.Longitude
            })
            .ToList();

        // One catalog for every platform (WithinPrayer.Core WebCatalog.Places).
        var defaults = WithinPrayer.Core.Services.WebCatalog.Places
            .Select(place => new GeoLocationResult {
                City = place.City,
                Country = place.Country,
                CountryCode = place.CountryCode,
                Latitude = place.Latitude,
                Longitude = place.Longitude
            });

        // Canonical catalog entries are authoritative. A prior reverse-geocode
        // cache hit near Amsterdam must not replace the shared city coordinate.
        return defaults
            .Concat(cached)
            .GroupBy(place => $"{place.CountryCode}|{place.City}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
    }

    public async Task<GeoLocationResult?> ForwardAsync(string query, CancellationToken cancellationToken) {
        var result = await TryProvidersAsync((p, token) => p.ForwardAsync(query, token), cancellationToken).ConfigureAwait(false);
        if (result != null) {
            await AddCacheAsync(result, DefaultRadiusKm).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>
    /// The providers in order of preference (Rynex's own catalogue first, then the public services): the first
    /// answer wins. A provider that throws or times out is paused; one that answers "nothing here" is not. When every
    /// provider is paused they are all tried anyway, so a lookup never gives up without asking.
    /// </summary>
    private async Task<GeoLocationResult?> TryProvidersAsync(
        Func<IGeoProvider, CancellationToken, Task<GeoLocationResult?>> action, CancellationToken cancellationToken) {
        if (_providers.Count == 0 || !_networkUsable()) {
            return null;
        }

        await _requestLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
            var now = DateTime.UtcNow;
            var available = _providers.Where(p => !_pausedUntilUtc.TryGetValue(p, out var until) || until <= now).ToList();
            foreach (var provider in available.Count > 0 ? available : _providers) {
                cancellationToken.ThrowIfCancellationRequested();
                var wait = _lastRequestUtc + MinRequestInterval - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) {
                    await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                }

                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attempt.CancelAfter(AttemptTimeout);
                try {
                    var result = await action(provider, attempt.Token).ConfigureAwait(false);
                    _pausedUntilUtc.Remove(provider);
                    if (result != null && !string.IsNullOrWhiteSpace(result.CountryCode)) {
                        Console.WriteLine($"GeoLookup: answered by {provider.GetType().Name} ({result.CountryCode})");
                        return result;
                    }
                    Console.WriteLine($"GeoLookup: no answer from {provider.GetType().Name}");
                } catch (Exception exception) when (!cancellationToken.IsCancellationRequested) {
                    if (!_networkUsable()) {
                        Console.WriteLine($"GeoLookup: no network for this app; {provider.GetType().Name} not blamed");
                        return null;
                    }
                    Console.WriteLine($"GeoLookup: {provider.GetType().Name} failed, paused 10 min: {exception.GetType().Name} {exception.Message}");
                    _pausedUntilUtc[provider] = DateTime.UtcNow + FailedProviderPause;
                } finally {
                    _lastRequestUtc = DateTime.UtcNow;
                }
            }
        } finally {
            _requestLock.Release();
        }

        return null;
    }

    private GeoLocationResult? TryGetCached(double latitude, double longitude) {
        var now = DateTime.UtcNow;
        foreach (var entry in _cacheEntries) {
            // An old answer without a country (saved before lookups had to give one) is asked again.
            if ((now - entry.TimestampUtc) > CacheTtl || string.IsNullOrWhiteSpace(entry.CountryCode)) {
                continue;
            }

            var distance = HaversineKm(latitude, longitude, entry.Latitude, entry.Longitude);
            if (distance <= entry.RadiusKm) {
                return new GeoLocationResult {
                    City = entry.City,
                    Country = entry.Country,
                    CountryCode = entry.CountryCode,
                    Latitude = entry.Latitude,
                    Longitude = entry.Longitude
                };
            }
        }

        return null;
    }

    private async Task AddCacheAsync(GeoLocationResult result, double radiusKm) {
        await _cacheLock.WaitAsync().ConfigureAwait(false);
        try {
            _cacheEntries.RemoveAll(entry => (DateTime.UtcNow - entry.TimestampUtc) > CacheTtl);
            _cacheEntries.Insert(0, new GeoCacheEntry {
                City = result.City,
                Country = result.Country,
                CountryCode = result.CountryCode,
                Latitude = result.Latitude,
                Longitude = result.Longitude,
                RadiusKm = radiusKm,
                TimestampUtc = DateTime.UtcNow
            });
            if (_cacheEntries.Count > 50) {
                _cacheEntries.RemoveRange(50, _cacheEntries.Count - 50);
            }

            await SaveCacheAsync().ConfigureAwait(false);
        } finally {
            _cacheLock.Release();
        }
    }

    private void LoadCache() {
        try {
            if (!File.Exists(_cachePath)) {
                return;
            }

            var json = File.ReadAllText(_cachePath);
            var document = JsonSerializer.Deserialize<GeoCacheDocument>(json);
            if (document?.SchemaVersion == CacheSchemaVersion) {
                _cacheEntries.Clear();
                _cacheEntries.AddRange(document.Entries.Where(entry =>
                    (DateTime.UtcNow - entry.TimestampUtc) <= CacheTtl));
            } else {
                TryDeleteCache();
            }
        } catch {
            TryDeleteCache();
        }
    }

    private Task SaveCacheAsync() {
        try {
            var directory = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            var document = new GeoCacheDocument(CacheSchemaVersion, _cacheEntries);
            var json = JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true });
            var tempPath = _cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _cachePath, overwrite: true);
        } catch {
            // ignore write failures
        }

        return Task.CompletedTask;
    }

    private static double HaversineKm(double lat1, double lon1, double lat2, double lon2) {
        const double radius = 6371;
        var dLat = DegreesToRadians(lat2 - lat1);
        var dLon = DegreesToRadians(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
            + Math.Cos(DegreesToRadians(lat1)) * Math.Cos(DegreesToRadians(lat2))
            * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return radius * c;
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180.0;

    private void TryDeleteCache() {
        try { if (File.Exists(_cachePath)) File.Delete(_cachePath); } catch { }
    }

    private sealed class GeoCacheEntry {
        public string City { get; set; } = "";
        public string Country { get; set; } = "";
        public string CountryCode { get; set; } = "";
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public double RadiusKm { get; set; }
        public DateTime TimestampUtc { get; set; }
    }

    private sealed record GeoCacheDocument(int SchemaVersion, List<GeoCacheEntry> Entries);
}
