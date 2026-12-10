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
