using System.Text.Json;
using WithinPrayer.Core.Contracts;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

/// <summary>Guards for the bridge fast paths: they may only skip work that provably changes nothing.</summary>
[Collection("WebCoreEngine")]
public sealed class BridgeFastPathTests {
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static string Makkah() => WebCoreExecutionEngine.Execute(null, "settings.update", Json(new {
        section = "locations", field = "value",
        value = new { useGps = false, country = "SA", countryName = "Saudi Arabia", city = "Makkah", locationSource = "manual" }
    })).State;

    [Fact]
    public void The_fast_path_never_hides_a_state_change_for_any_read_only_call() {
        // Queries skip re-serializing the state unless they saved something. For every query, starting from a fresh
        // state (where lazy defaults such as Tasbih presets are still unsaved), the fast result must equal a full
        // capture of what the dispatcher holds afterwards.
        var payloads = new Dictionary<string, object> {
            ["app.getLanguageObject"] = new { language = "en" }, ["settings.getSnapshot"] = new { section = "adhan" },
            ["geo.search"] = new { query = "Berlin" }, ["geo.loadCountry"] = new { countryCode = "DE" },
        };
        var queries = WebContractExporter.RpcContracts
            .Where(item => item.Kind == RpcOperationKind.Query && item.Name != "app.bootstrap")
            .Select(item => item.Name).ToArray();
        Assert.NotEmpty(queries);
        foreach (var method in queries) {
            var start = Makkah(); // resident and canonical: the fast path applies
            WebExecutionResult fast;
            try {
                fast = WebCoreExecutionEngine.Execute(start, method, Json(payloads.GetValueOrDefault(method) ?? new { }));
            } catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or PlatformNotSupportedException or KeyNotFoundException) {
                continue; // needs a payload this test does not build
            }
            // Capture what the dispatcher really holds now (it is resident under fast.State).
            WebCoreExecutionEngine.ForceFullCapture = true;
            try {
                var truth = WebCoreExecutionEngine.Execute(fast.State, "mauiWebber.getRemoteUrl", Json(new { }));
                Assert.True(truth.State == fast.State, $"Read-only call {method} changed the state but the fast path did not report it.");
            } finally {
                WebCoreExecutionEngine.ForceFullCapture = false;
            }
        }
    }

    [Fact]
    public void Read_only_calls_return_the_same_data_with_and_without_the_fast_path() {
        var state = Makkah();
        foreach (var method in new[] { "today.getSnapshot", "calendar.getSnapshot", "qibla.getSnapshot", "tasbih.getSnapshot", "app.getShellSnapshot" }) {
            var fast = WebCoreExecutionEngine.Execute(state, method, Json(new { }));
            WebCoreExecutionEngine.ForceFullCapture = true;
            var full = WebCoreExecutionEngine.Execute(state, method, Json(new { }));
            WebCoreExecutionEngine.ForceFullCapture = false;
            Assert.Equal(Stable(full.Data), Stable(fast.Data));
            Assert.Equal(full.State, fast.State);
        }
    }

    [Fact]
    public void Day_cache_follows_every_calculation_input() {
        var factory = new WebPrayerMonthFactory();
        var settings = new AppSettings {
            Location = new LocationSettings { Mode = LocationMode.Manual, City = "Makkah", CountryCode = "SA", Country = "Saudi Arabia",
                Latitude = 21.3891, Longitude = 39.8579, TimeZoneId = "Asia/Riyadh", Source = "manual" }
        };
        var date = new DateOnly(2026, 12, 2);
        var first = factory.BuildDay(settings, date);
        Assert.Same(first, factory.BuildDay(settings, date)); // reused
        Assert.NotEqual(first.Timings.Fajr, factory.BuildDay(settings with { Offsets = new PrayerOffsets { Fajr = 5 } }, date).Timings.Fajr);
        Assert.NotEqual(first.Timings.Asr, factory.BuildDay(settings with { Madhhab = Madhhab.Hanafi }, date).Timings.Asr);
        Assert.NotEqual(first.Timings.Fajr, factory.BuildDay(settings with { Method = CalculationMethod.MuslimWorldLeague }, date).Timings.Fajr);
        Assert.NotEqual(first.Timings.Fajr, factory.BuildDay(settings with { Location = settings.Location with { Latitude = 24.5247, Longitude = 39.5692 } }, date).Timings.Fajr);
    }

    // Clock-driven fields differ between two calls a moment apart, not by code path.
    private static readonly HashSet<string> Volatile = new(StringComparer.Ordinal) {
        "currentTime", "countdown", "nextFastingCountdown", "progress", "declination", "updatedAt", "generatedAtUnixMilliseconds", "remainingSeconds"
    };

    private static string Stable(object? value) {
        var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(value))!;
        Strip(node);
        return node.ToJsonString();
    }

    private static void Strip(System.Text.Json.Nodes.JsonNode? node) {
        if (node is System.Text.Json.Nodes.JsonObject obj) {
            foreach (var key in obj.Select(pair => pair.Key).ToArray()) {
                if (Volatile.Contains(key)) obj.Remove(key); else Strip(obj[key]);
            }
        } else if (node is System.Text.Json.Nodes.JsonArray array) {
            foreach (var item in array) Strip(item);
        }
    }
}
