using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace MauiWebber;

public sealed class MauiWebberUpdater {
    private const string ActiveSlot = "active";
    private const string PreviousSlot = "previous";
    private const string EmbeddedSlot = "embedded";
    private const string StagingSlot = "staging";
    private const string ManifestFileName = "webber-manifest.json";
    private const string UseRemoteSlotPreferencePrefix = "MauiWebber.UseRemoteSlot.";
    private const string RemoteBaseUrlPreferencePrefix = "MauiWebber.RemoteBaseUrl.";
    private const string AppInstallPreferencePrefix = "MauiWebber.AppInstall.";
    private const string KeepAfterAppUpdatePreferencePrefix = "MauiWebber.KeepRemoteAfterAppUpdate.";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) {
        WriteIndented = true
    };

    private readonly MauiWebberOptions _options;
    private readonly HttpClient _httpClient;
    private readonly IMauiWebberLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _embeddedVersion;
    private MauiWebberManifest? _embeddedManifest;

    public MauiWebberUpdater(MauiWebberOptions options, HttpClient? httpClient = null, IMauiWebberLogger? logger = null) {
        _options = options;
        _httpClient = httpClient ?? new HttpClient();
        _logger = logger ?? NullMauiWebberLogger.Instance;
    }

    public MauiWebberOptions Options => _options;
    public string? InstalledVersion => CurrentInstalledVersion();
    public string? InstalledBundleIdentity {
        get {
            var active = LoadManifest(SlotPath(ActiveSlot));
            var manifest = active?.Version == InstalledVersion ? active : _embeddedManifest;
            if (manifest == null) return null;
            var files = manifest.Files.OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
                .Select(file => new { path = file.Path.ToLowerInvariant(), sha256 = file.Sha256?.ToLowerInvariant() });
            return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
                manifest.Version, manifest.CacheVersion, manifest.ContractVersion, manifest.Entry, files
            })));
        }
    }

    public Uri RemoteBaseUrl => LoadRemoteBaseUrl();

    public Uri ManifestUrl => new(RemoteBaseUrl, ManifestFileName);

    public Uri SetRemoteBaseUrl(string? url) {
        var normalized = NormalizeRemoteBaseUrl(url);
        Preferences.Set(RemoteBaseUrlPreferenceKey(), normalized.AbsoluteUri);
        _logger.Log("RemoteBaseUrl.Set", normalized.AbsoluteUri);
        return normalized;
    }

    /// <summary>True when the user set a web address other than the app's own.</summary>
    public bool IsCustomRemoteBaseUrl =>
        !string.Equals(LoadRemoteBaseUrl().AbsoluteUri, NormalizeRemoteBaseUrl(_options.RemoteBaseUrl.AbsoluteUri).AbsoluteUri, StringComparison.OrdinalIgnoreCase);

    /// <summary>Keep a web interface downloaded from a custom address when the app is updated (off by default).</summary>
    public bool KeepRemoteAfterAppUpdate {
        get => Preferences.Get(KeepAfterAppUpdatePreferenceKey(), false);
        set {
            Preferences.Set(KeepAfterAppUpdatePreferenceKey(), value);
            _logger.Log("KeepRemoteAfterAppUpdate.Set", value ? "true" : "false");
        }
    }

    public void ResetRemoteBaseUrl() {
        Preferences.Remove(RemoteBaseUrlPreferenceKey());
        _logger.Log("RemoteBaseUrl.Reset", _options.RemoteBaseUrl.AbsoluteUri);
    }

    public async Task<string> ResolveStartupFileAsync(CancellationToken cancellationToken = default) {
        var started = DateTime.UtcNow;
        _logger.Log("ResolveStartupFile.Start", _options.AppId);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
            var embeddedManifest = await LoadEmbeddedManifestAsync(cancellationToken).ConfigureAwait(false);
            StartWithOwnWebAfterAppUpdate(embeddedManifest);
#if DEBUG
            if (Preferences.Get(UseRemoteSlotPreferenceKey(), false)) {
                var active = SlotPath(ActiveSlot);
                if (IsHealthy(active) && IsSlotAtLeastVersion(active, embeddedManifest.Version)) {
                    var entry = EntryPath(active);
                    LogResolve("active-debug", entry, started);
                    return entry;
                }
            }

            var debugEmbedded = await ResolveEmbeddedStartupUrlAsync(embeddedManifest, cancellationToken).ConfigureAwait(false);
            LogResolve("embedded-debug", debugEmbedded, started);
            return debugEmbedded;
#else
            var active = SlotPath(ActiveSlot);
            if (IsHealthy(active) && IsSlotAtLeastVersion(active, embeddedManifest.Version)) {
                var entry = EntryPath(active);
                LogResolve("active", entry, started);
                return entry;
            }

            // The previous copy is only a rollback for a damaged download. A healthy download that the app's own copy has
            // overtaken starts the app's own copy: the previous copy can be from the other source (switching back from
            // GitHub Pages left that build there), and another source always counts as an update.
            var previous = SlotPath(PreviousSlot);
            if (_options.RollbackEnabled && !IsHealthy(active) && IsHealthy(previous) && IsSlotAtLeastVersion(previous, embeddedManifest.Version)) {
                ReplaceDirectory(active, previous);
                var entry = EntryPath(active);
                LogResolve("previous", entry, started);
                return entry;
            }

            var embedded = await ResolveEmbeddedStartupUrlAsync(embeddedManifest, cancellationToken).ConfigureAwait(false);
            LogResolve("embedded", embedded, started);
            return embedded;
#endif
        } catch (Exception ex) {
            _logger.LogException(ex, "MauiWebber.ResolveStartupFile");
            throw;
        } finally {
            _gate.Release();
        }
    }

    public async Task<MauiWebberUpdateResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default) {
        if (_options.UpdatePolicy != MauiWebberUpdatePolicy.LocalFirst) {
            return MauiWebberUpdateResult.Skipped(CurrentInstalledVersion());
        }

        if (!await _gate.WaitAsync(_options.UpdateGateWaitTimeout, cancellationToken).ConfigureAwait(false)) {
            _logger.Log("UpdateCheck.Skip", "busy");
            return MauiWebberUpdateResult.Failed("Another web update check is already running. Try again in a few seconds.", CurrentInstalledVersion());
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.UpdateCheckTimeout);
        var token = timeout.Token;
        var started = DateTime.UtcNow;
        var manifestUrl = ManifestUrl;
        _logger.Log("UpdateCheck.Start", manifestUrl.ToString());
        try {
            var remoteManifest = await LoadRemoteManifestAsync(manifestUrl, token).ConfigureAwait(false);
            if (remoteManifest == null || string.IsNullOrWhiteSpace(remoteManifest.Version)) {
                _logger.Log("UpdateCheck.Skip", "remote_manifest_missing");
                return MauiWebberUpdateResult.Failed("Remote web manifest is missing or invalid.", CurrentInstalledVersion());
            }

            if (_options.RequiredContractVersion > 0 &&
                remoteManifest.ContractVersion != _options.RequiredContractVersion) {
                _logger.Log("UpdateCheck.Skip", $"contract_mismatch:required={_options.RequiredContractVersion};remote={remoteManifest.ContractVersion}");
                return MauiWebberUpdateResult.Failed(
                    $"Web update contract is incompatible (required {_options.RequiredContractVersion}, received {remoteManifest.ContractVersion}).",
                    CurrentInstalledVersion());
            }

            var embeddedManifest = await LoadEmbeddedManifestAsync(token).ConfigureAwait(false);
            var activeManifest = LoadManifest(SlotPath(ActiveSlot));
            var installedManifest = activeManifest != null &&
                                    !string.IsNullOrWhiteSpace(activeManifest.Version) &&
                                    IsAcceptableOver(activeManifest.Version, embeddedManifest.Version)
                ? activeManifest
                : embeddedManifest;
            if (IsSameBundle(installedManifest, remoteManifest)) {
                _logger.Log("UpdateCheck.Skip", $"same_version:{remoteManifest.Version}");
                return MauiWebberUpdateResult.SameVersion(remoteManifest.Version);
            }

            if (!IsAcceptableOver(remoteManifest.Version, installedManifest.Version)) {
                _logger.Log("UpdateCheck.Skip", $"remote_older:remote={remoteManifest.Version};installed={installedManifest.Version}");
                return MauiWebberUpdateResult.Failed(
                    $"Remote web version {remoteManifest.Version} is older than installed version {installedManifest.Version}.",
                    installedManifest.Version);
            }

            var staging = SlotPath(StagingSlot);
            if (IsHealthy(staging) && IsSlotSameBundle(staging, remoteManifest) &&
                remoteManifest.Files.All(file => File.Exists(Path.Combine(staging, NormalizeRelativePath(file.Path))) &&
                    IsHashValid(File.ReadAllBytes(Path.Combine(staging, NormalizeRelativePath(file.Path))), file.Sha256))) {
                return MauiWebberUpdateResult.Updated(remoteManifest.Version) with { Automatic = CacheEpoch(remoteManifest.CacheVersion) > CacheEpoch(installedManifest.CacheVersion) };
            }
            DeleteDirectory(staging);
            Directory.CreateDirectory(staging);
            await WriteManifestAsync(staging, remoteManifest, token).ConfigureAwait(false);

            foreach (var file in remoteManifest.Files.Where(item => !string.IsNullOrWhiteSpace(item.Path))) {
                token.ThrowIfCancellationRequested();
                var relativePath = NormalizeRelativePath(file.Path);
                var targetPath = Path.Combine(staging, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

                var sourceUri = new Uri(RemoteBaseUrl, relativePath.Replace('\\', '/'));
                byte[] bytes;
                try {
                    bytes = await _httpClient.GetByteArrayAsync(sourceUri, token).ConfigureAwait(false);
                } catch (HttpRequestException) when (IsOptionalRemoteFile(relativePath)) {
                    _logger.Log("UpdateCheck.OptionalFileMissing", relativePath);
                    continue;
                }

                if (!IsHashValid(bytes, file.Sha256)) {
                    DeleteDirectory(staging);
                    _logger.Log("UpdateCheck.Fail", $"hash:{relativePath}");
                    return MauiWebberUpdateResult.Failed($"Downloaded web asset failed validation: {relativePath}", CurrentInstalledVersion());
                }

                await File.WriteAllBytesAsync(targetPath, bytes, token).ConfigureAwait(false);
            }

            if (!IsHealthy(staging)) {
                DeleteDirectory(staging);
                _logger.Log("UpdateCheck.Fail", "staging_unhealthy");
                return MauiWebberUpdateResult.Failed("Downloaded web bundle failed health checks.", CurrentInstalledVersion());
            }

            // A background check must not replace files under the running WebView.
            // Keep the validated bundle staged until activation is requested.
            _logger.Log("UpdateCheck.Staged", $"version={remoteManifest.Version};ms={(DateTime.UtcNow - started).TotalMilliseconds:F0}");
            return MauiWebberUpdateResult.Updated(remoteManifest.Version) with { Automatic = CacheEpoch(remoteManifest.CacheVersion) > CacheEpoch(installedManifest.CacheVersion) };
        } catch (Exception ex) {
            _logger.LogException(ex, "MauiWebber.CheckForUpdates");
            DeleteDirectory(SlotPath(StagingSlot));
            return MauiWebberUpdateResult.Failed(
                ex is OperationCanceledException && !cancellationToken.IsCancellationRequested
                    ? "Web update timed out. Check the network and try again."
                    : CleanError(ex),
                CurrentInstalledVersion());
        } finally {
            _gate.Release();
        }
    }

    private static int CacheEpoch(string version) {
        var parts = version.Split('.');
        return parts.Length >= 3 && int.TryParse(parts[2], out var epoch) ? epoch : 0;
    }

    public async Task<MauiWebberUpdateResult> PullRemoteAndActivateAsync(CancellationToken cancellationToken = default) {
        var result = await CheckForUpdatesAsync(cancellationToken).ConfigureAwait(false);
        if (string.Equals(result.Status, "error", StringComparison.Ordinal)) {
            return result;
        }
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
        var staging = SlotPath(StagingSlot);
        var active = SlotPath(ActiveSlot);
        if (string.Equals(result.Status, "updated", StringComparison.Ordinal)) {
            if (!IsHealthy(staging) || !IsSlotSameVersion(staging, result.Version))
                return MauiWebberUpdateResult.Failed("The staged web update is not ready for activation.", CurrentInstalledVersion());
            RewriteHtmlForLocalSlot(staging, LoadManifest(staging)!);
            var previous = SlotPath(PreviousSlot);
            if (_options.RollbackEnabled && Directory.Exists(active)) {
                DeleteDirectory(previous);
                Directory.Move(active, previous);
            } else { DeleteDirectory(active); }
            try { Directory.Move(staging, active); }
            catch {
                if (!Directory.Exists(active) && IsHealthy(previous)) Directory.Move(previous, active);
                throw;
            }
        }
        if (!IsHealthy(active)) {
            if (string.Equals(result.Status, "same", StringComparison.Ordinal)) {
                var embedded = SlotPath(EmbeddedSlot);
                if (!IsHealthy(embedded)) {
                    var embeddedManifest = await LoadEmbeddedManifestAsync(cancellationToken).ConfigureAwait(false);
                    await EnsureEmbeddedAsync(embeddedManifest, cancellationToken).ConfigureAwait(false);
                }

                if (IsHealthy(embedded) && IsSlotSameVersion(embedded, result.Version)) {
                    ReplaceDirectory(active, embedded);
                    Preferences.Set(UseRemoteSlotPreferenceKey(), true);
                    var activeEntry = EntryPath(active);
                    _logger.Log("RemoteSlot.ActivatedFromEmbedded", activeEntry);
                    return result with {
                        StartupFile = activeEntry
                    };
                }

                return result with {
                    Error = "Same web version is installed, but no healthy active web slot is available."
                };
            }

            var fallbackVersion = result.Version ?? CurrentInstalledVersion();
            return MauiWebberUpdateResult.Failed(result.Error ?? "Remote web bundle is not available or failed health checks.", fallbackVersion);
        }

        Preferences.Set(UseRemoteSlotPreferenceKey(), true);
        var entry = EntryPath(active);
        _logger.Log("RemoteSlot.Activated", entry);
        return result with {
            Version = LoadManifest(active)?.Version ?? result.Version,
            StartupFile = entry
        };
        } finally { _gate.Release(); }
    }

    // A new app (store update, installed APK) starts with the web interface it carries, whatever version number a
    // downloaded one has: the numbers come from one counter shared by every build, so a higher one need not contain
    // what this app was built with. Update then offers anything newer from the website. A downloaded interface is
    // kept only for a custom web address, and only when the user asked for that.
    private void StartWithOwnWebAfterAppUpdate(MauiWebberManifest embedded) {
        var stamp = $"{_options.AppInstallStamp?.Invoke()}|{BundleIdentity(embedded)}";
        var key = AppInstallPreferencePrefix + _options.AppId;
        var known = Preferences.Get(key, string.Empty);
        if (string.Equals(known, stamp, StringComparison.Ordinal)) return;
        Preferences.Set(key, stamp);
        if (KeepRemoteAfterAppUpdate && IsCustomRemoteBaseUrl) {
            _logger.Log("AppUpdate.KeptDownloadedWeb", LoadRemoteBaseUrl().AbsoluteUri);
            return;
        }
        var dropped = new[] { ActiveSlot, PreviousSlot, StagingSlot }.Where(slot => Directory.Exists(SlotPath(slot))).ToArray();
        foreach (var slot in dropped) DeleteDirectory(SlotPath(slot));
        Preferences.Set(UseRemoteSlotPreferenceKey(), false);
        _logger.Log("AppUpdate.UsingOwnWeb", $"version={embedded.Version};dropped={string.Join(',', dropped)}");
    }

    private static string BundleIdentity(MauiWebberManifest manifest) {
        var files = manifest.Files.OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .Select(file => new { path = file.Path.ToLowerInvariant(), sha256 = file.Sha256?.ToLowerInvariant() });
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
            manifest.Version, manifest.CacheVersion, manifest.ContractVersion, manifest.Entry, files
        })));
    }

    private string KeepAfterAppUpdatePreferenceKey() => KeepAfterAppUpdatePreferencePrefix + _options.AppId;

    public void UseEmbeddedOnNextStartup() {
        Preferences.Set(UseRemoteSlotPreferenceKey(), false);
        _logger.Log("RemoteSlot.Disabled", _options.AppId);
    }

    private void LogResolve(string source, string entry, DateTime started) {
        _logger.Log("ResolveStartupFile.End", $"source={source};ms={(DateTime.UtcNow - started).TotalMilliseconds:F0};entry={entry}");
    }

    private async Task<string> ResolveEmbeddedStartupUrlAsync(CancellationToken cancellationToken) {
        var manifest = await LoadEmbeddedManifestAsync(cancellationToken).ConfigureAwait(false);
        return await ResolveEmbeddedStartupUrlAsync(manifest, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> ResolveEmbeddedStartupUrlAsync(MauiWebberManifest manifest, CancellationToken cancellationToken) {
        var entry = string.IsNullOrWhiteSpace(manifest.Entry) ? _options.StartupFile : manifest.Entry;
        var relativePath = $"{_options.EmbeddedRoot.TrimEnd('/', '\\')}/{entry.TrimStart('/', '\\')}".Replace('\\', '/');
#if ANDROID
        return $"file:///android_asset/{relativePath}";
#else
        await EnsureEmbeddedAsync(manifest, cancellationToken).ConfigureAwait(false);
        return EntryPath(SlotPath(EmbeddedSlot));
#endif
    }

    private async Task EnsureEmbeddedAsync(CancellationToken cancellationToken) {
        var manifest = await LoadEmbeddedManifestAsync(cancellationToken).ConfigureAwait(false);
        await EnsureEmbeddedAsync(manifest, cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureEmbeddedAsync(MauiWebberManifest manifest, CancellationToken cancellationToken) {
        var embedded = SlotPath(EmbeddedSlot);
        if (IsHealthy(embedded) && IsSlotSameBundle(embedded, manifest)) {
            return;
        }

        DeleteDirectory(embedded);
        Directory.CreateDirectory(embedded);

        await WriteManifestAsync(embedded, manifest, cancellationToken).ConfigureAwait(false);

        foreach (var file in manifest.Files.Where(item => !string.IsNullOrWhiteSpace(item.Path))) {
            cancellationToken.ThrowIfCancellationRequested();
            var relativePath = NormalizeRelativePath(file.Path);
            var packagePath = $"{_options.EmbeddedRoot.TrimEnd('/', '\\')}/{relativePath.Replace('\\', '/')}";
            var targetPath = Path.Combine(embedded, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

            await using var source = await FileSystem.OpenAppPackageFileAsync(packagePath).ConfigureAwait(false);
            await using var target = File.Create(targetPath);
            await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        }

        // Version files are deliberately not in the manifest (the browser must never cache them), but the embedded
        // app reads them for its About screen. Without them every native start logged a 404 and showed no version.
        foreach (var versionFile in new[] { "version.web.json", "version.web.info" }) {
            try {
                await using var source = await FileSystem.OpenAppPackageFileAsync($"{_options.EmbeddedRoot.TrimEnd('/', '\\')}/{versionFile}").ConfigureAwait(false);
                await using var target = File.Create(Path.Combine(embedded, versionFile));
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            } catch (FileNotFoundException) {
                // Older bundles without version metadata: the UI falls back gracefully.
            }
        }
    }

    private async Task<MauiWebberManifest> LoadEmbeddedManifestAsync(CancellationToken cancellationToken) {
        var path = $"{_options.EmbeddedRoot.TrimEnd('/', '\\')}/{ManifestFileName}";
        await using var stream = await FileSystem.OpenAppPackageFileAsync(path).ConfigureAwait(false);
        var manifest = await JsonSerializer.DeserializeAsync<MauiWebberManifest>(stream, JsonOptions, cancellationToken).ConfigureAwait(false)
            ?? new MauiWebberManifest { Version = "embedded", Entry = _options.StartupFile };
        _embeddedVersion = manifest.Version;
        _embeddedManifest = manifest;
        return manifest;
    }

    private async Task<MauiWebberManifest?> LoadRemoteManifestAsync(Uri manifestUrl, CancellationToken cancellationToken) {
        try {
            return await _httpClient.GetFromJsonAsync<MauiWebberManifest>(manifestUrl, JsonOptions, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger.LogException(ex, "MauiWebber.LoadRemoteManifest");
            return null;
        }
    }

    private Uri LoadRemoteBaseUrl() {
        var saved = Preferences.Get(RemoteBaseUrlPreferenceKey(), string.Empty);
        if (Uri.TryCreate(saved, UriKind.Absolute, out var uri)) {
            return NormalizeRemoteBaseUrl(uri.AbsoluteUri);
        }

        return NormalizeRemoteBaseUrl(_options.RemoteBaseUrl.AbsoluteUri);
    }

    private Uri NormalizeRemoteBaseUrl(string? url) {
        if (string.IsNullOrWhiteSpace(url)) {
            throw new InvalidOperationException("Remote web URL is empty.");
        }

        var trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) {
            throw new InvalidOperationException("Remote web URL must start with http:// or https://.");
        }

        var builder = new UriBuilder(uri);
        if (builder.Path.EndsWith(ManifestFileName, StringComparison.OrdinalIgnoreCase)) {
            builder.Path = builder.Path[..^ManifestFileName.Length];
        }

        if (!builder.Path.EndsWith("/", StringComparison.Ordinal)) {
            builder.Path += "/";
        }

        builder.Query = string.Empty;
        builder.Fragment = string.Empty;
        return builder.Uri;
    }

    private string? CurrentInstalledVersion() {
        string? installed = null;
        foreach (var candidate in new[] {
                     LoadManifest(SlotPath(ActiveSlot))?.Version,
                     LoadManifest(SlotPath(EmbeddedSlot))?.Version,
                     _embeddedVersion
                 }) {
            if (!string.IsNullOrWhiteSpace(candidate) &&
                // The downloaded interface (listed first) stays the installed one when it is from another source.
                (installed == null || (!IsOtherSource(candidate, installed) && CompareVersions(candidate, installed) > 0))) {
                installed = candidate;
            }
        }

        return installed;
    }

    private MauiWebberManifest? LoadManifest(string slotPath) {
        try {
            var path = Path.Combine(slotPath, ManifestFileName);
            return File.Exists(path)
                ? JsonSerializer.Deserialize<MauiWebberManifest>(File.ReadAllText(path), JsonOptions)
                : null;
        } catch {
            return null;
        }
    }

    private bool IsHealthy(string slotPath) {
        var manifest = LoadManifest(slotPath);
        if (_options.RequiredContractVersion > 0 &&
            manifest?.ContractVersion != _options.RequiredContractVersion) {
            return false;
        }

        var entry = manifest?.Entry;
        if (string.IsNullOrWhiteSpace(entry)) {
            entry = _options.StartupFile;
        }

        return File.Exists(Path.Combine(slotPath, NormalizeRelativePath(entry)));
    }

    private bool IsSlotSameVersion(string slotPath, string? expectedVersion) {
        var manifest = LoadManifest(slotPath);
        return !string.IsNullOrWhiteSpace(manifest?.Version) &&
               string.Equals(manifest.Version, expectedVersion, StringComparison.Ordinal);
    }

    private bool IsSlotSameBundle(string slotPath, MauiWebberManifest expected) {
        return IsSameBundle(LoadManifest(slotPath), expected);
    }

    private static bool IsSameBundle(MauiWebberManifest? installed, MauiWebberManifest expected) {
        if (installed == null || !string.Equals(installed.Version, expected.Version, StringComparison.Ordinal) ||
            !string.Equals(installed.CacheVersion, expected.CacheVersion, StringComparison.Ordinal) ||
            !string.Equals(installed.Entry, expected.Entry, StringComparison.Ordinal) ||
            installed.ContractVersion != expected.ContractVersion ||
            installed!.Files.Count != expected.Files.Count) {
            return false;
        }

        var installedHashes = installed.Files.ToDictionary(
            item => item.Path,
            item => item.Sha256,
            StringComparer.OrdinalIgnoreCase);
        return expected.Files.All(item =>
            installedHashes.TryGetValue(item.Path, out var hash) &&
            string.Equals(hash, item.Sha256, StringComparison.OrdinalIgnoreCase));
    }

    private bool IsSlotAtLeastVersion(string slotPath, string? minimumVersion) {
        if (string.IsNullOrWhiteSpace(minimumVersion)) {
            return true;
        }

        var version = LoadManifest(slotPath)?.Version;
        if (string.IsNullOrWhiteSpace(version)) {
            return false;
        }

        return IsAcceptableOver(version, minimumVersion);
    }

    private string EntryPath(string slotPath) {
        var manifest = LoadManifest(slotPath);
        var entry = string.IsNullOrWhiteSpace(manifest?.Entry) ? _options.StartupFile : manifest!.Entry;
        return Path.Combine(slotPath, NormalizeRelativePath(entry));
    }

    private async Task WriteManifestAsync(string slotPath, MauiWebberManifest manifest, CancellationToken cancellationToken) {
        var path = Path.Combine(slotPath, ManifestFileName);
        Directory.CreateDirectory(slotPath);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(manifest, JsonOptions), cancellationToken).ConfigureAwait(false);
    }

    private string SlotPath(string slot) {
        return Path.Combine(FileSystem.AppDataDirectory, _options.StorageFolderName, Sanitize(_options.AppId), slot);
    }

    private string RemoteBaseUrlPreferenceKey() => $"{RemoteBaseUrlPreferencePrefix}{_options.AppId}";

    private string UseRemoteSlotPreferenceKey() {
        return $"{UseRemoteSlotPreferencePrefix}{Sanitize(_options.AppId)}";
    }

    private static bool IsHashValid(byte[] bytes, string? expectedHash) {
        if (string.IsNullOrWhiteSpace(expectedHash)) {
            return true;
        }

        var actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        return string.Equals(actual, expectedHash.Trim().ToLowerInvariant(), StringComparison.Ordinal);
    }

    private static bool IsOptionalRemoteFile(string relativePath) {
        return string.Equals(
            relativePath.Replace('\\', '/'),
            "version.web.info",
            StringComparison.OrdinalIgnoreCase);
    }

    private void RewriteHtmlForLocalSlot(string slotPath, MauiWebberManifest manifest) {
        var entry = string.IsNullOrWhiteSpace(manifest.Entry) ? _options.StartupFile : manifest.Entry;
        var entryPath = Path.Combine(slotPath, NormalizeRelativePath(entry));
        if (!File.Exists(entryPath)) {
            return;
        }

        var html = File.ReadAllText(entryPath);
        var rewritten = html
            .Replace("src=\"/", "src=\"", StringComparison.Ordinal)
            .Replace("href=\"/", "href=\"", StringComparison.Ordinal)
            .Replace("src='/", "src='", StringComparison.Ordinal)
            .Replace("href='/", "href='", StringComparison.Ordinal);

        if (string.Equals(html, rewritten, StringComparison.Ordinal)) {
            return;
        }

        File.WriteAllText(entryPath, rewritten);
        _logger.Log("UpdateCheck.RewriteHtmlForLocalSlot", entry);
    }

    private static string NormalizeRelativePath(string path) {
        var normalized = path.Replace('\\', '/').TrimStart('/');
        if (normalized.Contains("..", StringComparison.Ordinal)) {
            throw new InvalidOperationException($"Unsafe web asset path: {path}");
        }

        return normalized.Replace('/', Path.DirectorySeparatorChar);
    }

    private static string Sanitize(string value) {
        return string.Concat(value.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_'));
    }

    /// <summary>
    /// Version order by number, part by part: "1112" is after "1111.005" (GitHub build 5 on top of 1111), which is after
    /// "1111". A part may be a word, "-" and a number ("git-5"). Text that is not a version compares as text.
    /// </summary>
    private static int CompareVersions(string left, string right) {
        if (TryVersionParts(left, out var leftParts) && TryVersionParts(right, out var rightParts)) {
            for (var index = 0; index < Math.Max(leftParts.Length, rightParts.Length); index++) {
                var difference = (index < leftParts.Length ? leftParts[index] : 0).CompareTo(index < rightParts.Length ? rightParts[index] : 0);
                if (difference != 0) return difference;
            }
            return 0;
        }
        return string.CompareOrdinal(left, right);
    }

    private static bool TryVersionParts(string version, out long[] parts) {
        var texts = version.Trim().Split('.');
        parts = new long[texts.Length];
        for (var index = 0; index < texts.Length; index++) {
            var text = texts[index];
            var dash = text.IndexOf('-');
            if (dash > 0 && text[..dash].All(char.IsAsciiLetter)) text = text[(dash + 1)..];
            if (text.Length == 0 || !text.All(char.IsAsciiDigit) || !long.TryParse(text, out parts[index])) return false;
        }
        return true;
    }

    /// <summary>
    /// The website's own builds are numbered "1112"; builds from elsewhere (GitHub Pages) "1111.005". Two versions of
    /// different shape come from different sources: the user switched sources, so the other one is always taken.
    /// Within one source only a newer (or same-numbered, different) bundle is.
    /// </summary>
    private static bool IsOtherSource(string left, string right) => IsSourceBuild(left) != IsSourceBuild(right);

    private static bool IsSourceBuild(string version) => !version.Trim().All(char.IsAsciiDigit);

    /// <summary>`version` may replace or be kept over `other`: from another source, or not older.</summary>
    private static bool IsAcceptableOver(string version, string other) =>
        IsOtherSource(version, other) || CompareVersions(version, other) >= 0;

    private static string CleanError(Exception ex) {
        return ex switch {
            OperationCanceledException => "Web update was cancelled.",
            HttpRequestException => "Could not download the web update. Check the network and try again.",
            JsonException => "Remote web manifest is not valid JSON.",
            IOException => "Could not write the downloaded web update.",
            _ => string.IsNullOrWhiteSpace(ex.Message) ? "Web update failed." : ex.Message
        };
    }

    private static void ReplaceDirectory(string target, string source) {
        DeleteDirectory(target);
        CopyDirectory(source, target);
    }

    private static void CopyDirectory(string source, string target) {
        Directory.CreateDirectory(target);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories)) {
            Directory.CreateDirectory(directory.Replace(source, target));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)) {
            File.Copy(file, file.Replace(source, target), overwrite: true);
        }
    }

    private static void DeleteDirectory(string path) {
        if (Directory.Exists(path)) {
            Directory.Delete(path, recursive: true);
        }
    }
}

public sealed record MauiWebberUpdateResult(
    string Status,
    string? Version,
    string? StartupFile,
    string? Error) {
    public bool Automatic { get; init; }

    public static MauiWebberUpdateResult Updated(string version) {
        return new("updated", version, null, null);
    }

    public static MauiWebberUpdateResult SameVersion(string version) {
        return new("same", version, null, null);
    }

    public static MauiWebberUpdateResult Skipped(string? version) {
        return new("skipped", version, null, null);
    }

    public static MauiWebberUpdateResult Failed(string error, string? version) {
        return new("error", version, null, error);
    }
}
