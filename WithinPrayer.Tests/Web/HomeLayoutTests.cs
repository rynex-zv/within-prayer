using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

/// <summary>The customizable Home screen is one Core domain shared by the browser and native hosts.</summary>
public sealed class HomeLayoutTests {
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
    private static string Canonical(object? value) => JsonSerializer.Serialize(value);

    private static HomeLayoutService NewService(out SettingsService repository) {
        repository = new SettingsService(new InMemorySettingsStore());
        return new HomeLayoutService(repository);
    }

    private static JsonElement Device(object snapshot, string device) =>
        JsonSerializer.SerializeToElement(snapshot).GetProperty("devices").GetProperty(device);

    private static JsonElement Item(JsonElement device, string id) =>
        device.GetProperty("items").EnumerateArray().First(item => item.GetProperty("id").GetString() == id);

    private static readonly (string Method, object Payload)[] Script = [
        ("home.getSnapshot", new { }),
        ("home.setMode", new { device = "desktop", mode = "custom" }),
        ("home.addWidget", new { device = "desktop", widget = "ruler", width = 3, height = 1 }),
        ("home.swapWidgets", new { device = "desktop", first = "nextPrayer-1", second = "fasting-1" }),
        ("home.resizeWidget", new { device = "desktop", id = "sunPath-1", width = 2, height = 2 }),
        ("home.moveWidget", new { device = "desktop", id = "hijriDate-1", column = 0, row = 0 }),
        ("home.removeWidget", new { device = "desktop", id = "prayerList-1" }),
        ("home.copyLayout", new { from = "desktop", to = "phone" }),
        ("home.reset", new { device = "tablet" }),
        ("home.getSnapshot", new { }),
    ];

    [Fact]
    public void Browser_and_native_paths_produce_identical_snapshots_for_the_same_script() {
        string? state = null;
        var browser = new List<string>();
        foreach (var (method, payload) in Script) {
            var result = WebCoreExecutionEngine.Execute(state, method, Json(payload));
            state = result.State;
            browser.Add(Canonical(result.Data));
        }
        var service = NewService(out _);
        var native = Script.Select(step => Canonical(service.Execute(step.Method, Json(step.Payload), "en"))).ToList();
        Assert.Equal(browser, native);
    }

    [Fact]
    public void Every_device_starts_on_today_with_its_own_grid() {
        var snapshot = NewService(out _).Execute("home.getSnapshot", Json(new { }), "en");
        foreach (var (device, columns) in new[] { ("phone", 2), ("tablet", 4), ("desktop", 6), ("wide", 8) }) {
            var layout = Device(snapshot, device);
            Assert.Equal("today", layout.GetProperty("mode").GetString());
            Assert.Equal(columns, layout.GetProperty("columns").GetInt32());
            Assert.DoesNotContain(layout.GetProperty("items").EnumerateArray(), item => item.GetProperty("widget").GetString() == "ruler");
        }
    }

    [Fact]
    public void Devices_are_customized_independently() {
        var service = NewService(out _);
        service.Execute("home.removeWidget", Json(new { device = "phone", id = "sunPath-1" }), "en");
        var snapshot = service.Execute("home.getSnapshot", Json(new { }), "en");
        Assert.DoesNotContain(Device(snapshot, "phone").GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetString() == "sunPath-1");
        Assert.Contains(Device(snapshot, "tablet").GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetString() == "sunPath-1");
    }

    [Fact]
    public void Only_the_widget_sizes_that_fit_the_device_grid_are_allowed() {
        var service = NewService(out _);
        Assert.Throws<ArgumentException>(() => service.Execute("home.addWidget", Json(new { device = "phone", widget = "ruler", width = 3, height = 1 }), "en"));
        Assert.Throws<ArgumentException>(() => service.Execute("home.resizeWidget", Json(new { device = "desktop", id = "sunPath-1", width = 4, height = 4 }), "en"));
        var added = service.Execute("home.addWidget", Json(new { device = "phone", widget = "ruler", width = 1, height = 4 }), "en");
        var ruler = Item(Device(added, "phone"), "ruler-1");
        Assert.Equal(1, ruler.GetProperty("width").GetInt32());
        Assert.Equal(4, ruler.GetProperty("height").GetInt32());
        // The phone offers every ruler length that fits two columns, so the user can stretch or shorten it.
        var sizes = ruler.GetProperty("sizes").EnumerateArray().Select(size => $"{size.GetProperty("width").GetInt32()}x{size.GetProperty("height").GetInt32()}").ToArray();
        Assert.Equal(["2x1", "2x2", "1x2", "1x3", "1x4"], sizes);
    }

    [Fact]
    public void Swapping_exchanges_places_and_rows_grow_without_limit() {
        var service = NewService(out _);
        var swapped = Device(service.Execute("home.swapWidgets", Json(new { device = "desktop", first = "nextPrayer-1", second = "fasting-1" }), "en"), "desktop");
        Assert.Equal(1, Item(swapped, "nextPrayer-1").GetProperty("row").GetInt32());
        Assert.Equal(0, Item(swapped, "fasting-1").GetProperty("row").GetInt32());

        object snapshot = swapped;
        for (var i = 0; i < 20; i++) snapshot = service.Execute("home.addWidget", Json(new { device = "desktop", widget = "calendarMonth", width = 3, height = 2 }), "en");
        Assert.True(Device(snapshot, "desktop").GetProperty("rows").GetInt32() > 20);
    }

    [Fact]
    public void Moving_onto_occupied_cells_pushes_the_covered_widgets_down_without_overlap() {
        var service = NewService(out var repository);
        service.Execute("home.moveWidget", Json(new { device = "desktop", id = "prayerList-1", column = 2, row = 0 }), "en");
        var items = repository.Load().Home.Devices["desktop"].Items;
        for (var a = 0; a < items.Count; a++)
            for (var b = a + 1; b < items.Count; b++)
                Assert.False(items[a].Column < items[b].Column + items[b].Width && items[b].Column < items[a].Column + items[a].Width &&
                    items[a].Row < items[b].Row + items[b].Height && items[b].Row < items[a].Row + items[a].Height,
                    $"{items[a].Id} overlaps {items[b].Id}");
        Assert.Equal(0, items.First(item => item.Id == "prayerList-1").Row);
    }

    [Fact]
    public void Export_then_import_round_trips_every_device() {
        var source = NewService(out _);
        source.Execute("home.setMode", Json(new { device = "wide", mode = "custom" }), "en");
        source.Execute("home.addWidget", Json(new { device = "wide", widget = "ruler", width = 3, height = 2 }), "en");
        var json = JsonSerializer.SerializeToElement(source.Execute("home.export", Json(new { }), "en")).GetProperty("json").GetString()!;
        Assert.Contains("\"format\": \"prayadfree.home-layout\"", json);

        var target = NewService(out var repository);
        target.Execute("home.import", Json(new { json }), "en");
        Assert.Equal(json, HomeLayoutService.Export(repository.Load().Home));
        Assert.Equal("custom", repository.Load().Home.Devices["wide"].Mode);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"format\":\"other\",\"version\":1,\"devices\":{}}")]
    [InlineData("{\"format\":\"prayadfree.home-layout\",\"version\":1,\"devices\":{\"phone\":{\"mode\":\"custom\",\"items\":[{\"widget\":\"ruler\",\"column\":0,\"row\":0,\"width\":3,\"height\":1}]}}}")]
    [InlineData("{\"format\":\"prayadfree.home-layout\",\"version\":1,\"devices\":{\"phone\":{\"mode\":\"custom\",\"items\":[{\"widget\":\"nextPrayer\",\"column\":0,\"row\":0,\"width\":2,\"height\":1},{\"widget\":\"hijriDate\",\"column\":1,\"row\":0,\"width\":1,\"height\":1}]}}}")]
    [InlineData("{\"format\":\"prayadfree.home-layout\",\"version\":1,\"devices\":{\"tv\":{\"mode\":\"custom\",\"items\":[]}}}")]
    [InlineData("{\"format\":\"prayadfree.home-layout\",\"version\":1,\"devices\":{\"phone\":{\"mode\":\"custom\",\"items\":[{\"widget\":\"unknown\",\"column\":0,\"row\":0,\"width\":1,\"height\":1}]}}}")]
    public void Import_rejects_invalid_files_and_changes_nothing(string json) {
        var service = NewService(out var repository);
        var before = HomeLayoutService.Export(HomeLayoutService.Normalize(repository.Load().Home));
        Assert.Throws<ArgumentException>(() => service.Execute("home.import", Json(new { json }), "en"));
        Assert.Equal(before, HomeLayoutService.Export(HomeLayoutService.Normalize(repository.Load().Home)));
    }

    [Fact]
    public void Import_keeps_devices_missing_from_the_file() {
        var service = NewService(out var repository);
        service.Execute("home.setMode", Json(new { device = "tablet", mode = "custom" }), "en");
        const string json = "{\"format\":\"prayadfree.home-layout\",\"version\":1,\"devices\":{\"phone\":{\"mode\":\"custom\",\"items\":[{\"widget\":\"ruler\",\"column\":0,\"row\":0,\"width\":1,\"height\":3}]}}}";
        service.Execute("home.import", Json(new { json }), "en");
        var home = repository.Load().Home;
        Assert.Equal("custom", home.Devices["tablet"].Mode);
        Assert.Single(home.Devices["phone"].Items);
    }

    [Fact]
    public void Home_layout_changes_do_not_touch_the_prayer_schedule_fingerprint() {
        var settings = new AppSettings();
        var changed = settings with { Home = HomeLayoutService.Normalize(new HomeLayoutSettings()) };
        Assert.Equal(AppSettingsFingerprint.PrayerSchedule(settings), AppSettingsFingerprint.PrayerSchedule(changed));
    }
}
