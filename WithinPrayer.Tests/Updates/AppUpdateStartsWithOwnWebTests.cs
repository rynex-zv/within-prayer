using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MauiWebber;

namespace WithinPrayer.Tests.Updates;

// A new app starts with the web interface it carries, even when a downloaded one has a higher number. A downloaded
// one survives an app update only for a custom web address, and only when the user asked to keep it.
public sealed class AppUpdateStartsWithOwnWebTests {
    [Fact]
    public async Task An_app_update_drops_the_downloaded_web_and_starts_with_its_own() {
        var app = new App();
        var startup = await app.Install("install-1").ResolveStartupFileAsync();
        Assert.DoesNotContain(Path.Combine("active", ""), startup);
        Assert.NotNull((await app.Install("install-1").PullRemoteAndActivateAsync()).StartupFile);
        Assert.Equal("101", app.Install("install-1").InstalledVersion);

        // Same install: the downloaded 101 stays.
        await app.Install("install-1").ResolveStartupFileAsync();
        Assert.True(Directory.Exists(app.Slot("active")));

        // The app is updated (its own web is still 100): it starts with 100, and Update offers 101 again.
        var updated = app.Install("install-2");
        var entry = await updated.ResolveStartupFileAsync();
        Assert.False(Directory.Exists(app.Slot("active")));
        Assert.False(Directory.Exists(app.Slot("previous")));
        Assert.Contains("embedded", entry);
        Assert.Equal("100", updated.InstalledVersion);
        Assert.Equal("updated", (await updated.CheckForUpdatesAsync()).Status);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task Only_a_custom_address_with_keep_on_survives_an_app_update(bool custom, bool keep, bool kept) {
        var app = new App();
        var first = app.Install("install-1");
        await first.ResolveStartupFileAsync();
        if (custom) first.SetRemoteBaseUrl("https://my-own-web.test/");
        first.KeepRemoteAfterAppUpdate = keep;
        Assert.Equal(custom, first.IsCustomRemoteBaseUrl);
        Assert.NotNull((await first.PullRemoteAndActivateAsync()).StartupFile);

        await app.Install("install-2").ResolveStartupFileAsync();
        Assert.Equal(kept, Directory.Exists(app.Slot("active")));
    }

    [Fact]
    public async Task A_new_web_bundle_in_the_app_counts_as_an_update_even_without_an_install_stamp() {
        var app = new App();
        await app.Install(null).ResolveStartupFileAsync();
        Assert.NotNull((await app.Install(null).PullRemoteAndActivateAsync()).StartupFile);
        await app.Install(null).ResolveStartupFileAsync();
        Assert.True(Directory.Exists(app.Slot("active")));

        app.ShipNewEmbeddedWeb();
        await app.Install(null).ResolveStartupFileAsync();
        Assert.False(Directory.Exists(app.Slot("active")));
    }

    // One app id = one device; Install(stamp) is the app as installed with that stamp.
    private sealed class App {
        private readonly string _id = Guid.NewGuid().ToString("N");
        private readonly byte[] _remoteManifest;
        private readonly byte[] _html = Encoding.UTF8.GetBytes("<!doctype html><html><body>web</body></html>");

        public App() {
            FileSystem.Packages[_id + "/webber-manifest.json"] = Manifest("100", "0.0.3.100");
            FileSystem.Packages[_id + "/index.html"] = _html;
            _remoteManifest = Manifest("101", "0.0.3.101");
        }

        public void ShipNewEmbeddedWeb() => FileSystem.Packages[_id + "/webber-manifest.json"] = Manifest("100", "0.0.4.100");

        public string Slot(string name) => Path.Combine(FileSystem.AppDataDirectory, "updater-tests", _id, name);

        public MauiWebberUpdater Install(string? stamp) => new(new MauiWebberOptions {
            AppId = _id, EmbeddedRoot = _id, RemoteBaseUrl = new Uri("https://updates.test/"), StorageFolderName = "updater-tests",
            AppInstallStamp = stamp is null ? null : () => stamp
        }, new HttpClient(new Handler(_remoteManifest, _html)));

        private byte[] Manifest(string version, string cacheVersion) => JsonSerializer.SerializeToUtf8Bytes(new {
            version, cacheVersion, entry = "index.html",
            files = new[] { new { path = "index.html", sha256 = Convert.ToHexString(SHA256.HashData(_html)).ToLowerInvariant() } }
        });
    }

    private sealed class Handler(byte[] manifest, byte[] html) : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new ByteArrayContent(request.RequestUri!.AbsolutePath.EndsWith("webber-manifest.json") ? manifest : html)
            });
    }
}
