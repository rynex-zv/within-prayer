using System.Collections.Concurrent;
using System.IO;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Services;

/// <summary>
/// Settings file with write-behind. A change answers the UI at once and the file is written right after on a
/// background thread, coalesced (only the newest content is written), with the same atomic replace as before.
/// Writing synchronously cost ~2 ms per tap on Windows. Every store instance in the process shares the pending
/// content per file, so a read always sees the latest change. <see cref="FlushAll"/> runs when the app goes to
/// the background or closes, so nothing waits in memory then.
/// </summary>
public sealed class FileSettingsStore : ISettingsStore {
    private static readonly ConcurrentDictionary<string, PendingFile> Pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _path;

    public FileSettingsStore(string path) {
        _path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? ".");
    }

    public T Get<T>(string key, T defaultValue) {
        if (typeof(T) != typeof(string)) {
            throw new NotSupportedException("Only string settings are supported.");
        }

        // A change not yet on disk is the current value.
        if (Pending.TryGetValue(_path, out var pending) && pending.TryPeek(out var latest)) {
            return (T)(object)latest;
        }

        if (!File.Exists(_path)) {
            return defaultValue;
        }

        // Existing-but-unreadable settings are a release-significant data
        // failure. Do not disguise access/corruption errors as a clean install.
        var value = File.ReadAllText(_path);
        return (T)(object)(value ?? "");
    }

    public void Set<T>(string key, T value) {
        if (value is not string text) {
            throw new NotSupportedException("Only string settings are supported.");
        }

        Pending.GetOrAdd(_path, path => new PendingFile(path)).Enqueue(text);
    }

    /// <summary>Writes every pending settings file now (app going to the background, closing, tests).</summary>
    public static void FlushAll() {
        foreach (var file in Pending.Values) {
            try { file.Flush(); } catch { /* retried by the background writer */ }
        }
    }

    static FileSettingsStore() {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => FlushAll();
    }

    private sealed class PendingFile(string path) {
        private readonly Lock _gate = new();
        private readonly SemaphoreSlim _writeGate = new(1, 1);
        private string? _content;
        private bool _scheduled;

        public bool TryPeek(out string content) {
            lock (_gate) {
                content = _content ?? "";
                return _content is not null;
            }
        }

        public void Enqueue(string content) {
            lock (_gate) {
                _content = content;
                if (_scheduled) return;
                _scheduled = true;
            }
            ThreadPool.UnsafeQueueUserWorkItem(static file => file.FlushInBackground(), this, preferLocal: false);
        }

        private void FlushInBackground() {
            try {
                Flush();
            } catch (Exception exception) {
                // The change stays in memory (reads still see it) and is retried; a full disk or a locked file must
                // neither crash the app nor drop the change.
                System.Diagnostics.Debug.WriteLine($"[settings] write failed, retrying: {exception.Message}");
                lock (_gate) {
                    if (_content is null || _scheduled) return;
                    _scheduled = true;
                }
                _ = Task.Delay(500).ContinueWith(static (_, state) => ((PendingFile)state!).FlushInBackground(), this, TaskScheduler.Default);
            }
        }

        public void Flush() {
            _writeGate.Wait();
            try {
                string? content;
                lock (_gate) {
                    content = _content;
                    _scheduled = false;
                }
                if (content is null) return;
                Write(content);
                lock (_gate) {
                    // Keep serving from memory if a newer change arrived while writing; it has its own write queued.
                    if (ReferenceEquals(_content, content)) _content = null;
                }
            } finally {
                _writeGate.Release();
            }
        }

        private void Write(string text) {
            // Unique temp name (several stores can share one file, e.g. Android widgets and boot rescheduling) and a
            // single replacing move: the settings file is never absent, so a crash mid-save cannot lose user data.
            var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
            try {
                File.WriteAllText(tempPath, text);
                File.Move(tempPath, path, overwrite: true);
                RpcObservability.RecordPersistenceWrite();
            } finally {
                if (File.Exists(tempPath)) {
                    try {
                        File.Delete(tempPath);
                    } catch {
                    }
                }
            }
        }
    }
}
