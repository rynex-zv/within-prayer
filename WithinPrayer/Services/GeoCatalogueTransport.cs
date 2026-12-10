using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Services;

/// <summary>Native HTTP/file port for the shared optional catalogue backend. Never changes settings.</summary>
internal static partial class GeoCatalogueTransport {
    private static readonly HttpClient Client = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) {
        BaseAddress = new Uri("https://api-app.rynex.nl"), Timeout = TimeSpan.FromSeconds(15)
    };
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> Requests = new();
    private static readonly SemaphoreSlim CacheGate = new(1, 1);

    public static async Task<object> ExecuteAsync(JsonElement payload, CancellationToken cancellationToken) {
        var action = payload.GetProperty("action").GetString();
        if (action == "cancel") {
            if (Requests.TryGetValue(payload.GetProperty("id").GetString() ?? "", out var pending)) {
                try { pending.Cancel(); } catch (ObjectDisposedException) { }
            }
            return new { cancelled = true };
        }
        if (action is "readCache" or "writeCache") {
            var key = payload.GetProperty("key").GetString() ?? "";
            if (!CacheKey().IsMatch(key)) throw new ArgumentException("Invalid catalogue cache key.");
            var folder = Path.Combine(FileSystem.CacheDirectory, "place-catalogue-v1");
            var path = Path.Combine(folder, key + ".json");
            await CacheGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try {
                if (action == "readCache") {
                    if (!File.Exists(path)) return new { value = (object?)null };
                    try {
                        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false));
                        return new { value = (object)document.RootElement.Clone() };
                    } catch (JsonException) { return new { value = (object?)null }; }
                }
                Directory.CreateDirectory(folder);
                var temporary = path + ".tmp";
                await File.WriteAllTextAsync(temporary, payload.GetProperty("value").GetRawText(), cancellationToken).ConfigureAwait(false);
                File.Move(temporary, path, overwrite: true);
                return new { saved = true };
            } finally { CacheGate.Release(); }
        }
        if (action != "request") throw new ArgumentException("Unknown catalogue port action.");
        var pathValue = payload.GetProperty("path").GetString() ?? "";
        if (!AllowedPath().IsMatch(pathValue) || pathValue.Length > 2500) throw new ArgumentException("Invalid catalogue path.");
        var id = payload.GetProperty("id").GetString() ?? "";
        if (id.Length is < 1 or > 100) throw new ArgumentException("Invalid request ID.");
        using var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Requests[id] = source;
        try {
            using var request = new HttpRequestMessage(HttpMethod.Get, pathValue);
            if (payload.TryGetProperty("etag", out var etag) && etag.ValueKind == JsonValueKind.String)
                request.Headers.TryAddWithoutValidation("If-None-Match", etag.GetString());
            using var response = await Client.SendAsync(request, source.Token).ConfigureAwait(false);
            var bytes = await response.Content.ReadAsByteArrayAsync(source.Token).ConfigureAwait(false);
            var binary = pathValue.EndsWith(".json.gz", StringComparison.Ordinal) && response.IsSuccessStatusCode;
            if (binary) {
                var metadata = payload.GetProperty("archive");
                var hash = metadata.GetProperty("sha256").GetString() ?? "";
                var expectedSize = metadata.GetProperty("uncompressedBytes").GetInt64();
                var decoded = await GeoArchive.DecodeAsync(bytes, hash, metadata.GetProperty("compressedBytes").GetInt64(), expectedSize, source.Token).ConfigureAwait(false);
                return new {
                    status = (int)response.StatusCode,
                    body = decoded,
                    archive = new { compressedBytes = bytes.Length, uncompressedBytes = expectedSize, sha256 = hash }
                };
            }
            return new {
                status = (int)response.StatusCode,
                body = binary ? Convert.ToBase64String(bytes) : System.Text.Encoding.UTF8.GetString(bytes),
                binary,
                etag = response.Headers.ETag?.ToString(),
                retryAfter = response.Headers.RetryAfter?.ToString()
            };
        } finally { Requests.TryRemove(id, out _); }
    }

    [GeneratedRegex("^(starter|countries|labels-ar|retry|country-[A-Z]{2}|chunk-[a-f0-9]{64})$")]
    private static partial Regex CacheKey();
    [GeneratedRegex("^/api/v1/geo/(countries|manifest|places\\?[^#\\r\\n]*|files/[a-f0-9]{64}/(starter|[A-Z]{2}-[0-9]+)\\.json\\.gz)$")]
    private static partial Regex AllowedPath();
}
