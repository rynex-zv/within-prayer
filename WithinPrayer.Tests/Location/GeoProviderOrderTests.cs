using WithinPrayer.Services;

namespace WithinPrayer.Tests.Location;

/// <summary>Our own catalogue first; the public services take over when it is down, gone or has no answer.</summary>
public sealed class GeoProviderOrderTests {
    private sealed class Stub(string name, Func<GeoLocationResult?>? answer = null, bool fails = false, TimeSpan? delay = null) : IGeoProvider {
        public int Calls;
        public async Task<GeoLocationResult?> ReverseAsync(double latitude, double longitude, CancellationToken cancellationToken) {
            Calls++;
            if (delay is { } wait) await Task.Delay(wait, cancellationToken);
            if (fails) throw new HttpRequestException(name + " is down");
            return answer?.Invoke();
        }
        public Task<GeoLocationResult?> ForwardAsync(string query, CancellationToken cancellationToken) => ReverseAsync(0, 0, cancellationToken);
    }

    private static GeoLocationResult Place(string city, string code = "SY") => new() { City = city, CountryCode = code, Latitude = 33.5, Longitude = 36.3 };
    private static GeoService Service(params IGeoProvider[] providers) =>
        new(providers, Path.Combine(Path.GetTempPath(), "geo-order-" + Guid.NewGuid().ToString("N") + ".json"));

    [Fact]
    public async Task The_first_provider_answers_when_it_works() {
        var own = new Stub("own", () => Place("Own"));
        var photon = new Stub("photon", () => Place("Photon"));
        for (var i = 0; i < 3; i++) {
            var result = await Service(own, photon).ReverseAsync(33.5 + i, 36.3, CancellationToken.None);
            Assert.Equal("Own", result?.City);
        }
        Assert.Equal(0, photon.Calls);
    }

    [Fact]
    public async Task A_dead_server_falls_back_and_is_skipped_afterwards() {
        var own = new Stub("own", fails: true);
        var photon = new Stub("photon", () => Place("Photon"));
        var service = Service(own, photon);
        Assert.Equal("Photon", (await service.ReverseAsync(10, 10, CancellationToken.None))?.City);
        Assert.Equal("Photon", (await service.ReverseAsync(20, 20, CancellationToken.None))?.City);
        Assert.Equal(1, own.Calls); // paused after its failure
    }

    [Fact]
    public async Task Without_network_no_server_is_asked_or_blamed() {
        var own = new Stub("own", () => Place("Own"));
        var service = new GeoService([own], Path.Combine(Path.GetTempPath(), "geo-order-" + Guid.NewGuid().ToString("N") + ".json"), () => false);
        Assert.Null(await service.ReverseAsync(5, 5, CancellationToken.None));
        Assert.Equal(0, own.Calls);
    }

    [Fact]
    public async Task A_failure_while_the_network_is_blocked_does_not_pause_the_server() {
        var online = true;
        var calls = 0;
        var own = new Stub("own", () => { calls++; if (calls == 1) { online = false; throw new HttpRequestException("blocked"); } return Place("Own"); });
        var photon = new Stub("photon", () => Place("Photon"));
        var service = new GeoService([own, photon], Path.Combine(Path.GetTempPath(), "geo-order-" + Guid.NewGuid().ToString("N") + ".json"), () => online);
        Assert.Null(await service.ReverseAsync(6, 6, CancellationToken.None));
        Assert.Equal(0, photon.Calls);
        online = true;
        Assert.Equal("Own", (await service.ReverseAsync(7, 7, CancellationToken.None))?.City); // asked again, not paused
    }

    [Fact]
    public async Task An_answer_without_a_country_goes_on_to_the_next_provider() {
        var own = new Stub("own", () => null); // nothing here
        var photon = new Stub("photon", () => Place("No country", ""));
        var nominatim = new Stub("nominatim", () => Place("Damascus"));
        Assert.Equal("Damascus", (await Service(own, photon, nominatim).ReverseAsync(1, 1, CancellationToken.None))?.City);
    }

    [Fact]
    public async Task A_hanging_server_is_given_up_after_its_own_timeout() {
        var own = new Stub("own", () => Place("Late"), delay: TimeSpan.FromSeconds(30));
        var photon = new Stub("photon", () => Place("Photon"));
        var started = DateTime.UtcNow;
        Assert.Equal("Photon", (await Service(own, photon).ReverseAsync(2, 2, CancellationToken.None))?.City);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task When_all_are_down_the_lookup_says_nothing() {
        Assert.Null(await Service(new Stub("a", fails: true), new Stub("b", fails: true)).ReverseAsync(3, 3, CancellationToken.None));
    }
}
