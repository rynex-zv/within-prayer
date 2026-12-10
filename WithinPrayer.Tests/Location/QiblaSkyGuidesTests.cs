using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Location;

public sealed class QiblaSkyGuidesTests {
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static string[] Selected(object? snapshot) =>
        JsonSerializer.SerializeToElement(snapshot).GetProperty("selectedSkyGuides").EnumerateArray().Select(item => item.GetString()!).ToArray();

    [Fact]
    public void Default_shows_sun_and_moon_including_settings_written_before_the_field_existed() {
        Assert.Equal("sun,moon", new QiblaPreferences().SkyGuides);
        Assert.Equal("sun,moon", new QiblaPreferences { SkyGuides = null! }.SkyGuides);
        Assert.Equal(["sun", "moon"], QiblaProjection.ParseSkyGuides(null));
    }

    [Fact]
    public void Selection_is_stored_in_canonical_order_and_an_empty_selection_stays_empty() {
        Assert.Equal("sun,shadow", QiblaProjection.StoreSkyGuides(["shadow", "sun", "sun"]));
        Assert.Equal("none", QiblaProjection.StoreSkyGuides([]));
        Assert.Empty(QiblaProjection.ParseSkyGuides("none"));
        Assert.Equal(["moon"], QiblaProjection.ParseSkyGuides("moon,comet"));
    }

    [Fact]
    public void Unknown_guide_or_missing_array_is_rejected() {
        Assert.Throws<ArgumentException>(() => QiblaProjection.StoreSkyGuides(["sun", "comet"]));
        Assert.Throws<ArgumentException>(() => QiblaProjection.ReadSkyGuidesPayload(Json("""{"guides":"sun"}""")));
        Assert.Throws<ArgumentException>(() => QiblaProjection.ReadSkyGuidesPayload(Json("""{}""")));
    }

    [Fact]
    public void Browser_backend_saves_the_choice_and_returns_it_with_localized_options() {
        var dispatcher = new WebCoreRpcDispatcher();

        var snapshot = dispatcher.Dispatch("qibla.setSkyGuides", Json("""{"guides":["shadow","moon"]}"""));
        Assert.Equal(["moon", "shadow"], Selected(snapshot));
        Assert.Equal(["moon", "shadow"], Selected(dispatcher.Dispatch("qibla.getSnapshot", Json("{}"))));

        var none = dispatcher.Dispatch("qibla.setSkyGuides", Json("""{"guides":[]}"""));
        Assert.Empty(Selected(none));

        var options = JsonSerializer.SerializeToElement(none).GetProperty("skyGuideOptions").EnumerateArray()
            .Select(item => item.GetProperty("id").GetString()!).ToArray();
        Assert.Equal(["sun", "moon", "shadow"], options);
    }
}
