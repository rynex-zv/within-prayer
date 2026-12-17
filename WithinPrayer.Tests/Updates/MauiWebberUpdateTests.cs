using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MauiWebber;

namespace WithinPrayer.Tests.Updates {
    public sealed class MauiWebberUpdateTests {
        [Theory]
        [InlineData("0.0.1.100", "0.0.2.101", true)]
        [InlineData("0.0.2.100", "0.0.2.101", false)]
        [InlineData("", "0.0.2.101", true)]
        public async Task Only_a_new_full_release_activates_automatically(string current, string next, bool automatic) {
            var updater = Create(current, next, false, out var slot);
            var result = await updater.CheckForUpdatesAsync();
            Assert.Equal("updated", result.Status);
            Assert.Equal(automatic, result.Automatic);
            Assert.False(File.Exists(Path.Combine(slot, "active", "index.html")));
            Assert.True(File.Exists(Path.Combine(slot, "staging", "index.html")));
            var activated = await updater.PullRemoteAndActivateAsync();
            Assert.NotNull(activated.StartupFile);
            Assert.True(File.Exists(Path.Combine(slot, "active", "index.html")));
        }

        [Fact]
        public async Task Background_checks_leave_the_running_bundle_untouched_until_activation() {
            var updater = Create("0.0.3.100", "0.0.3.101", false, out var slot);
            var embeddedEntry = await updater.ResolveStartupFileAsync();
            var active = Path.Combine(slot, "active");
            Directory.CreateDirectory(active);
            File.Copy(Path.Combine(Path.GetDirectoryName(embeddedEntry)!, "webber-manifest.json"), Path.Combine(active, "webber-manifest.json"));
            await File.WriteAllTextAsync(Path.Combine(active, "index.html"), "currently visible page");
            for (var check = 0; check < 3; check++) {
                Assert.Equal("updated", (await updater.CheckForUpdatesAsync()).Status);
                Assert.Equal("currently visible page", await File.ReadAllTextAsync(Path.Combine(active, "index.html")));
                Assert.Equal("100", updater.InstalledVersion);
            }
            Assert.NotNull((await updater.PullRemoteAndActivateAsync()).StartupFile);
            Assert.Equal("101", updater.InstalledVersion);
            Assert.Equal("currently visible page", await File.ReadAllTextAsync(Path.Combine(slot, "previous", "index.html")));
        }

        [Fact]
        public async Task Corrupt_full_release_is_never_activated() {
            var updater = Create("0.0.1.100", "0.0.2.101", true, out var slot);
            var result = await updater.CheckForUpdatesAsync();
            Assert.Equal("error", result.Status);
            Assert.False(result.Automatic);
            Assert.False(Directory.Exists(Path.Combine(slot, "active")));
        }

        [Fact]
        public async Task Matching_version_with_different_files_is_an_update_not_already_installed() {
            var updater = Create("0.0.3.100", "0.0.3.100", false, out var slot, sameVersion: true, changedContents: true);
            await updater.ResolveStartupFileAsync();
            var before = updater.InstalledBundleIdentity;
            Assert.Equal("updated", (await updater.CheckForUpdatesAsync()).Status);
            Assert.False(Directory.Exists(Path.Combine(slot, "active")));
            var result = await updater.PullRemoteAndActivateAsync();
            Assert.Equal("updated", result.Status);
            Assert.NotEqual(before, updater.InstalledBundleIdentity);
            Assert.Contains("replacement", await File.ReadAllTextAsync(result.StartupFile!));
            var identity = updater.InstalledBundleIdentity;
            Assert.Equal("same", (await updater.PullRemoteAndActivateAsync()).Status);
            Assert.Equal(identity, updater.InstalledBundleIdentity);
        }

        [Fact]
        public async Task Matching_version_and_files_really_are_already_installed() {
            var updater = Create("0.0.3.100", "0.0.3.100", false, out var slot, sameVersion: true);
            await updater.ResolveStartupFileAsync();
            Assert.Equal("same", (await updater.CheckForUpdatesAsync()).Status);
            Assert.False(Directory.Exists(Path.Combine(slot, "staging")));
        }

        // The website's builds are numbered "1112", GitHub Pages builds "1111.005". A different shape means the user
        // switched sources: always taken, both ways, and kept over the app's own web copy at the next start. Within
        // one source only a newer build is taken.
        [Fact]
        public async Task Switching_sources_always_updates_and_one_source_only_moves_forward() {
            var (updater, pull) = await CreateSwitching("1100");
            Assert.Equal("updated", await pull("1112"));       // website, newer than the app's own copy
            Assert.Equal("updated", await pull("1111.004"));   // website 1112 -> GitHub build
            Assert.Equal("1111.004", updater.InstalledVersion);
            Assert.Contains("active", await updater.ResolveStartupFileAsync()); // kept at the next start
            Assert.Equal("error", await pull("1111.003"));     // same source, older
            Assert.Equal("same", await pull("1111.004"));      // same source, same build
            Assert.Equal("updated", await pull("1111.005"));   // same source, newer
            Assert.Equal("updated", await pull("1111"));       // GitHub build -> website, lower number
            Assert.Equal("1111", updater.InstalledVersion);
            Assert.Equal("error", await pull("1110"));         // same source, older
            Assert.Equal("updated", await pull("1112"));       // same source, newer
            Assert.Equal("updated", await pull("1111.006"));   // website -> GitHub build again
            Assert.Equal("1111.006", updater.InstalledVersion);
            Assert.Contains("active", await updater.ResolveStartupFileAsync());
        }

        // The app's own web copy is a website build: a GitHub build is kept over it, but an older website build is not
        // (same source, the app's own copy is newer), so the app starts with its own 1112 again.
        [Fact]
        public async Task The_apps_own_newer_website_copy_wins_over_an_older_website_build() {
            var (updater, pull) = await CreateSwitching("1112");
            Assert.Equal("updated", await pull("1111.004"));
            Assert.Contains("active", await updater.ResolveStartupFileAsync());
            Assert.Equal("updated", await pull("1111"));
            Assert.Equal("1112", updater.InstalledVersion);
            Assert.DoesNotContain(Path.DirectorySeparatorChar + "active" + Path.DirectorySeparatorChar, await updater.ResolveStartupFileAsync());
        }

        private static async Task<(MauiWebberUpdater Updater, Func<string, Task<string>> Pull)> CreateSwitching(string ownVersion) {
            var id = Guid.NewGuid().ToString("N");
            var html = Encoding.UTF8.GetBytes("<!doctype html><html><body>page</body></html>");
            var files = new[] { new { path = "index.html", sha256 = Convert.ToHexString(SHA256.HashData(html)).ToLowerInvariant() } };
            FileSystem.Packages[id + "/webber-manifest.json"] = JsonSerializer.SerializeToUtf8Bytes(new { version = ownVersion, cacheVersion = "0.0.3." + ownVersion, entry = "index.html", files });
            FileSystem.Packages[id + "/index.html"] = html;
            var remoteVersion = "";
            var handler = new SwitchingHandler(() => JsonSerializer.SerializeToUtf8Bytes(new { version = remoteVersion, cacheVersion = "0.0.3." + remoteVersion, entry = "index.html", files }), html);
            var options = new MauiWebberOptions { AppId = id, EmbeddedRoot = id, RemoteBaseUrl = new Uri("https://updates.test/"), StorageFolderName = "updater-tests" };
            var updater = new MauiWebberUpdater(options, new HttpClient(handler));
            await updater.ResolveStartupFileAsync();
            return (updater, async version => {
                remoteVersion = version;
                return (await updater.PullRemoteAndActivateAsync()).Status;
            });
        }

        private sealed class SwitchingHandler(Func<byte[]> manifest, byte[] html) : HttpMessageHandler {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(request.RequestUri!.AbsolutePath.EndsWith("webber-manifest.json") ? manifest() : html) });
        }

        private static MauiWebberUpdater Create(string current, string next, bool corrupt, out string slot, bool sameVersion = false, bool changedContents = false) {
            var id = Guid.NewGuid().ToString("N");
            var html = Encoding.UTF8.GetBytes("<!doctype html><html><body>updated</body></html>");
            var files = new[] { new { path = "index.html", sha256 = Convert.ToHexString(SHA256.HashData(html)).ToLowerInvariant() } };
            var embedded = JsonSerializer.SerializeToUtf8Bytes(new { version = "100", cacheVersion = current, entry = "index.html", files });
            var remoteHtml = changedContents ? Encoding.UTF8.GetBytes("<!doctype html><html><body>replacement</body></html>") : html;
            var remoteFiles = new[] { new { path = "index.html", sha256 = Convert.ToHexString(SHA256.HashData(remoteHtml)).ToLowerInvariant() } };
            var remote = JsonSerializer.SerializeToUtf8Bytes(new { version = sameVersion ? "100" : "101", cacheVersion = next, entry = "index.html", files = remoteFiles });
            FileSystem.Packages[id + "/webber-manifest.json"] = embedded;
            FileSystem.Packages[id + "/index.html"] = html;
            var options = new MauiWebberOptions { AppId = id, EmbeddedRoot = id, RemoteBaseUrl = new Uri("https://updates.test/"), StorageFolderName = "updater-tests" };
            slot = Path.Combine(FileSystem.AppDataDirectory, options.StorageFolderName, id);
            return new MauiWebberUpdater(options, new HttpClient(new Handler(remote, corrupt ? Encoding.UTF8.GetBytes("corrupt") : remoteHtml)));
        }

        private sealed class Handler(byte[] manifest, byte[] html) : HttpMessageHandler {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(request.RequestUri!.AbsolutePath.EndsWith("webber-manifest.json") ? manifest : html) });
        }
    }
}

namespace MauiWebber {
    // Test-only ports. The updater implementation above is linked directly from production.
    internal static class FileSystem {
        public static string AppDataDirectory { get; } = Path.Combine(Path.GetTempPath(), "pray-updater-tests", Guid.NewGuid().ToString("N"));
        public static ConcurrentDictionary<string, byte[]> Packages { get; } = new();
        public static Task<Stream> OpenAppPackageFileAsync(string path) => Packages.TryGetValue(path, out var bytes)
            ? Task.FromResult<Stream>(new MemoryStream(bytes)) : throw new FileNotFoundException(path);
    }
    internal static class Preferences {
        private static readonly ConcurrentDictionary<string, object> Values = new();
        public static T Get<T>(string key, T fallback) => Values.TryGetValue(key, out var value) ? (T)value : fallback;
        public static void Set<T>(string key, T value) where T : notnull => Values[key] = value;
        public static void Remove(string key) => Values.TryRemove(key, out _);
    }
}
