using System.Text.RegularExpressions;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

/// <summary>
/// Phase 0 parity guard: the browser backend (Core WebCoreRpcDispatcher, run through WASM) and the
/// native backend (MAUI NativeAppBackend) must expose the same RPC surface as the generated contract.
/// A method that exists on one platform only is a cross-device inconsistency by definition.
/// </summary>
public sealed partial class BackendParityTests {
    // Methods that are intentionally host-only. Keep this list short and justified.
    private static readonly HashSet<string> NativeOnly = new(StringComparer.Ordinal) {
        "mauiWebber.trace",          // bridge diagnostics, never sent to Core
        "automation.writeReports",   // automation harness writes files on the device
        "diagnostics.takeNativeCrashes", // native crash files; the browser has no native side to crash
        "mauiWebber.clearSiteData",  // web clears its own caches in lib/siteDataReset.ts without an RPC
    };

    private static readonly HashSet<string> WebOnly = new(StringComparer.Ordinal) {
    };

    [Fact]
    public void Every_contract_method_is_dispatched_by_the_browser_backend() {
        var web = BrowserRoutedMethods();
        var missing = ContractMethods().Where(method => !web.Contains(method) && !NativeOnly.Contains(method)).ToArray();
        Assert.True(missing.Length == 0, $"Browser backend does not handle: {string.Join(", ", missing)}");
    }

    [Fact]
    public void Every_contract_method_is_dispatched_by_the_native_backend() {
        var native = NativeRoutedMethods();
        var missing = ContractMethods().Where(method => !native.Contains(method) && !WebOnly.Contains(method)).ToArray();
        Assert.True(missing.Length == 0, $"Native backend does not handle: {string.Join(", ", missing)}");
    }

    [Fact]
    public void Neither_backend_dispatches_methods_outside_the_contract() {
        var contract = ContractMethods().ToHashSet(StringComparer.Ordinal);
        var web = ReadDispatchedMethods(Path.Combine("WithinPrayer.Core", "Services", "WebCoreRpcDispatcher.cs"));
        var native = ReadDispatchedMethods(Path.Combine("WithinPrayer", "Services", "WebAppRpcHandler.cs"));
        var extraWeb = web.Where(method => !contract.Contains(method) && !WebOnly.Contains(method)).ToArray();
        var extraNative = native.Where(method => !contract.Contains(method) && !NativeOnly.Contains(method)).ToArray();
        Assert.True(extraWeb.Length == 0, $"Browser backend handles uncontracted methods: {string.Join(", ", extraWeb)}");
        Assert.True(extraNative.Length == 0, $"Native backend handles uncontracted methods: {string.Join(", ", extraNative)}");
    }

    [Fact]
    public void Today_refresh_returns_a_fresh_snapshot_on_native_like_the_browser() {
        // Browser: today.refresh => TodaySnapshot() (fresh). Native previously returned the stale snapshot
        // and published the fresh one later as an event, so the two platforms diverged after every refresh.
        var native = ReadRepoFile(Path.Combine("WithinPrayer", "Services", "WebAppRpcHandler.cs"));
        Assert.DoesNotContain("AcknowledgeTodayRefreshAsync", native, StringComparison.Ordinal);
    }

    [Fact]
    public void Browser_backend_does_not_replace_the_location_time_zone_with_the_device_time_zone() {
        // Prayer times must be computed in the location's zone on every platform. Native always uses
        // settings.Location.TimeZoneId; the browser must not overwrite it with Intl's zone on each call.
        var web = ReadRepoFile(Path.Combine("WithinPrayer.Core", "Services", "WebCoreRpcDispatcher.cs"));
        Assert.DoesNotMatch(new Regex(@"if \(!string\.IsNullOrWhiteSpace\(platformTimeZone\)\)\s*_state\.TimeZoneId\s*=\s*platformTimeZone;"), web);
    }

    private static IEnumerable<string> ContractMethods() =>
        WebContractExporter.RpcContracts
            .Where(item => item.Kind != WithinPrayer.Core.Contracts.RpcOperationKind.Obsolete)
            .Select(item => item.Name);

    /// <summary>Browser routing = browser platform adapter (capabilities) + Core dispatcher.</summary>
    private static HashSet<string> BrowserRoutedMethods() {
        var methods = ReadDispatchedMethods(Path.Combine("WithinPrayer.Core", "Services", "WebCoreRpcDispatcher.cs"));
        AddSharedCatalogueMethods(methods);
        var adapter = ReadRepoFile(Path.Combine("Pray.web", "src", "native", "webPlatformAdapter.ts"));
        foreach (Match match in TsMethodEquals().Matches(adapter)) methods.Add(match.Groups[1].Value);
        return methods;
    }

    /// <summary>Native routing = MauiWebber transport page (host updater/diagnostics) + NativeAppBackend.</summary>
    private static HashSet<string> NativeRoutedMethods() {
        var methods = ReadDispatchedMethods(Path.Combine("WithinPrayer", "Services", "WebAppRpcHandler.cs"));
        AddSharedCatalogueMethods(methods);
        var host = ReadRepoFile(Path.Combine("WithinPrayer", "Services", "WebAppRpcHandler.cs"));
        Assert.Contains("operation.Method == \"geo.transport\"", host);
        methods.Add("geo.transport");
        var page = ReadRepoFile(Path.Combine("MauiWebber", "MauiWebberPage.cs"));
        foreach (Match match in CsRequestMethodEquals().Matches(page)) methods.Add(match.Groups[1].Value);
        return methods;
    }

    // Both selected hosts dispatch the optional catalogue through the same TS backend, before Core/settings.
    private static void AddSharedCatalogueMethods(HashSet<string> methods) {
        var backend = ReadRepoFile(Path.Combine("Pray.web", "src", "native", "geoCatalogueBackend.ts"));
        var transport = ReadRepoFile(Path.Combine("Pray.web", "src", "native", "mauiWebberClient.ts"));
        foreach (Match match in Regex.Matches(backend, "case \\\"(geo\\.[a-zA-Z]+)\\\"")) {
            var name = match.Groups[1].Value;
            Assert.Contains($"\"{name}\"", transport);
            methods.Add(name);
        }
        // The raw native port is never called by browser UI; its browser equivalent is createBrowserGeoPort.
        methods.Add("geo.transport");
    }

    private static HashSet<string> ReadDispatchedMethods(string relativePath) {
        var source = ReadRepoFile(relativePath);
        var methods = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in DispatchArm().Matches(source)) {
            foreach (Match name in QuotedMethod().Matches(match.Groups["names"].Value)) methods.Add(name.Groups[1].Value);
        }
        return methods;
    }

    private static string ReadRepoFile(string relativePath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relativePath));

    // A switch-expression arm: one or more quoted method names joined by "or", followed by =>.
    [GeneratedRegex(@"^\s*(?<names>""[a-zA-Z]+\.[a-zA-Z.]+""(?:\s+or\s+""[a-zA-Z]+\.[a-zA-Z.]+"")*)\s*=>", RegexOptions.Multiline)]
    private static partial Regex DispatchArm();

    [GeneratedRegex(@"""([a-zA-Z]+\.[a-zA-Z.]+)""")]
    private static partial Regex QuotedMethod();

    [GeneratedRegex(@"method === ""([a-zA-Z]+\.[a-zA-Z.]+)""")]
    private static partial Regex TsMethodEquals();

    [GeneratedRegex(@"string\.Equals\(request\.Method, ""([a-zA-Z]+\.[a-zA-Z.]+)""")]
    private static partial Regex CsRequestMethodEquals();

    private static string FindRepoRoot() {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "WithinPrayer.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}

public sealed class BrowserTimeZoneParityTests {
    private static System.Text.Json.JsonElement Json(object value) => System.Text.Json.JsonSerializer.SerializeToElement(value);

    private static string StoredTimeZone(string stateJson) {
        using var document = System.Text.Json.JsonDocument.Parse(stateJson);
        // The location (and its zone) lives in the shared settings since Phase 3.
        var settings = Property(document.RootElement, "settings");
        return Property(Property(settings, "location"), "timeZoneId").GetString() ?? "";
    }

    private static System.Text.Json.JsonElement Property(System.Text.Json.JsonElement element, string name) {
        foreach (var property in element.EnumerateObject()) {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return property.Value;
        }
        throw new KeyNotFoundException(name);
    }

    private static string WithLocation(string source, string timeZoneId) =>
        WebCoreExecutionEngine.Execute(null, "settings.update", Json(new {
            section = "locations",
            field = "value",
            value = new { latitude = 21.4225, longitude = 39.8262, timeZoneId, locationSource = source, useGps = source == "gps" },
            _platform = new { timeZoneId },
        })).State;

    [Fact]
    public void Manual_location_keeps_its_own_zone_when_the_browser_is_elsewhere() {
        var state = WithLocation("manual", "Asia/Riyadh");
        var next = WebCoreExecutionEngine.Execute(state, "today.getSnapshot", Json(new { _platform = new { timeZoneId = "Europe/Amsterdam" } }));
        Assert.Equal("Asia/Riyadh", StoredTimeZone(next.State));
    }

    [Fact]
    public void Ip_location_keeps_the_provider_zone() {
        var state = WithLocation("ip", "Asia/Riyadh");
        var next = WebCoreExecutionEngine.Execute(state, "today.getSnapshot", Json(new { _platform = new { timeZoneId = "Europe/Amsterdam" } }));
        Assert.Equal("Asia/Riyadh", StoredTimeZone(next.State));
    }

    [Fact]
    public void Gps_location_uses_the_zone_of_its_coordinates_not_the_device() {
        // A GPS point in Makkah keeps Makkah's clock even when the device (or a VPN-reported place) says otherwise.
        var state = WithLocation("gps", "Europe/Amsterdam");
        var next = WebCoreExecutionEngine.Execute(state, "today.getSnapshot", Json(new { _platform = new { timeZoneId = "Europe/Amsterdam" } }));
        Assert.Equal("Asia/Riyadh", StoredTimeZone(next.State));
    }

    [Fact]
    public void Vpn_location_in_new_york_shows_new_york_prayer_times() {
        // Regression: Edge with a US VPN reported New York as "GPS"; Fajr was shown as 11:39 (European clock).
        var state = WebCoreExecutionEngine.Execute(null, "settings.update", Json(new {
            section = "locations", field = "value",
            value = new { latitude = 40.7128, longitude = -74.006, country = "US", countryName = "United States", city = "New York",
                locationSource = "gps", useGps = true, timeZoneId = "Europe/Berlin" },
            _platform = new { timeZoneId = "Europe/Berlin" },
        })).State;
        Assert.Equal("America/New_York", StoredTimeZone(state));
        var today = System.Text.Json.JsonSerializer.SerializeToElement(
            WebCoreExecutionEngine.Execute(state, "today.getSnapshot", Json(new { _platform = new { timeZoneId = "Europe/Berlin" } })).Data);
        var fajr = today.GetProperty("todayTimings").EnumerateArray().First(item => item.GetProperty("id").GetString() == "fajr").GetProperty("time").GetString()!;
        var hour = int.Parse(fajr.Split(':')[0]);
        Assert.InRange(hour, 4, 7); // New York Fajr is around 05:30-06:00, never 11:xx
    }
}
