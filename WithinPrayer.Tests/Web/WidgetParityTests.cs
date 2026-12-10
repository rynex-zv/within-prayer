using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

/// <summary>Widget profiles and previews are one Core domain; hosts only differ in storage and refresh hooks.</summary>
public sealed partial class WidgetParityTests {
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    // Profile IDs are random GUIDs and previews contain the ticking clock; neither differs by platform.
    private static string Stable(object? value) {
        var node = JsonSerializer.SerializeToNode(value);
        // The moon and the sky guides are worked out for the exact instant, so two calls a moment apart differ slightly (like the clocks).
        static void DropMoon(System.Text.Json.Nodes.JsonNode? item) {
            if (item is System.Text.Json.Nodes.JsonObject obj) {
                obj.Remove("Moon");
                obj.Remove("Sky");
                foreach (var (_, child) in obj.ToList()) DropMoon(child);
            } else if (item is System.Text.Json.Nodes.JsonArray array) {
                foreach (var child in array) DropMoon(child);
            }
        }
        DropMoon(node);
        var text = node?.ToJsonString() ?? "null";
        text = Guid32().Replace(text, "<id>");
        return Clock().Replace(text, "<clock>");
    }

    [Fact]
    public void Browser_and_native_paths_produce_identical_widget_results() {
        var location = new { useGps = false, country = "NL", countryName = "Netherlands", city = "Amsterdam", locationSource = "manual" };
        var capabilities = new { platform = "Preview", surface = "Preview", family = "Medium", widthDp = 300, heightDp = 180 };

        // Browser
        var state = WebCoreExecutionEngine.Execute(null, "settings.update", Json(new { section = "locations", field = "value", value = location })).State;
        string Run(string method, object payload) {
            var result = WebCoreExecutionEngine.Execute(state, method, Json(payload));
            state = result.State;
            return Stable(result.Data);
        }
        var created = WebCoreExecutionEngine.Execute(state, "widgets.createProfile", Json(new { template = "NextPrayer", name = "Home" }));
        state = created.State;
        var browserCreate = Stable(created.Data);
        var browserId = Guid32().Match(JsonSerializer.Serialize(created.Data)).Value;
        var browser = new[] {
            browserCreate,
            Run("widgets.getPreview", new { profileId = browserId, capabilities }),
            Run("widgets.duplicateProfile", new { id = browserId, name = "Copy" }),
            Stable(JsonSerializer.SerializeToNode(WebCoreExecutionEngine.Execute(state, "widgets.getCatalog", Json(new { })).Data)),
        };

        // Native routing: the same service over the native repository abstraction.
        var settings = new SettingsService(new InMemorySettingsStore());
        new LocationService(settings).Update(Json(location), "en");
        DateTime? month = null;
        var schedule = new PrayerScheduleService(settings, () => "en", () => DateTime.UtcNow, () => month, value => month = value);
        var widgets = new WidgetProfileService(new InMemoryWidgetProfileRepository());
        var refreshed = new List<string>();
        var service = new WidgetRpcService(widgets, settings, () => "en", schedule, refreshed.Add);
        var nativeCreate = Stable(service.Execute("widgets.createProfile", Json(new { template = "NextPrayer", name = "Home" })));
        var nativeId = widgets.Snapshot().Profiles.Last().Id;
        var native = new[] {
            nativeCreate,
            Stable(service.Execute("widgets.getPreview", Json(new { profileId = nativeId, capabilities }))),
            Stable(service.Execute("widgets.duplicateProfile", Json(new { id = nativeId, name = "Copy" }))),
            Stable(service.Execute("widgets.getCatalog", Json(new { }))),
        };

        Assert.Equal(browser, native);
        Assert.Equal(new[] { "create-profile", "duplicate-profile" }, refreshed); // host hook fires on changes only
    }

    [Fact]
    public void Invalid_widget_requests_are_rejected_on_every_platform() {
        Assert.Throws<ArgumentException>(() => WebCoreExecutionEngine.Execute(null, "widgets.createProfile", Json(new { template = "NotATemplate" })));
        var native = new WidgetRpcService(new WidgetProfileService(new InMemoryWidgetProfileRepository()), new SettingsService(new InMemorySettingsStore()),
            () => "en", new PrayerScheduleService(new SettingsService(new InMemorySettingsStore()), () => "en", () => DateTime.UtcNow, () => null, _ => { }), _ => { });
        Assert.Throws<ArgumentException>(() => native.Execute("widgets.createProfile", Json(new { template = "NotATemplate" })));
        // Unknown profile: the same exception type on both paths.
        Assert.Throws<KeyNotFoundException>(() => WebCoreExecutionEngine.Execute(null, "widgets.getPreview", Json(new { profileId = "missing", capabilities = new { } })));
        Assert.Throws<KeyNotFoundException>(() => native.Execute("widgets.getPreview", Json(new { profileId = "missing", capabilities = new { } })));
    }

    [Fact]
    public void Both_backends_route_widgets_to_the_core_service() {
        var root = FindRepoRoot();
        var web = File.ReadAllText(Path.Combine(root, "WithinPrayer.Core", "Services", "WebCoreRpcDispatcher.cs"));
        var native = File.ReadAllText(Path.Combine(root, "WithinPrayer", "Services", "WebAppRpcHandler.cs"));
        foreach (var source in new[] { web, native }) Assert.Contains("_widgetRpc.Execute(method, payload)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("TryBuildRequestedWidgetPreview", native, StringComparison.Ordinal);
        Assert.DoesNotContain("TryReadWidgetPreviewRequest", web, StringComparison.Ordinal);
    }

    [Fact]
    public void Home_screen_and_windows_widgets_use_the_preview_projection_and_language_rule() {
        var root = FindRepoRoot();
        foreach (var path in new[] {
            Path.Combine(root, "WithinPrayer", "Services", "WindowsWidgetProjectionPublisher.cs"),
            Path.Combine(root, "WithinPrayer", "Platforms", "Android", "AndroidWidgetEnvironment.cs")
        }) {
            var source = File.ReadAllText(path);
            Assert.Contains("WidgetRpcService.BuildProjection(", source, StringComparison.Ordinal);
            Assert.Contains("AppShellService.ResolveLanguage(", source, StringComparison.Ordinal);
            Assert.DoesNotContain("? \"ar\" : \"en\"", source, StringComparison.Ordinal); // "auto" must follow the device
        }
    }

    [GeneratedRegex("[0-9a-f]{32}")]
    private static partial Regex Guid32();

    [GeneratedRegex(@"\b\d{1,2}:\d{2}(:\d{2})?( [AP]M)?\b|\b\d{2}:\d{2}:\d{2}\b|""\d{13}""|\b\d{13}\b")]
    private static partial Regex Clock();

    private static string FindRepoRoot() {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "WithinPrayer.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
