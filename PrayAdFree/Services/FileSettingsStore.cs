using System.IO;
using PrayAdFree.Core.Services;

namespace Pray_Ad_Free.Services;

public sealed class FileSettingsStore : ISettingsStore {
    private readonly string _path;

    public FileSettingsStore(string path) {
        _path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? ".");
    }

    public T Get<T>(string key, T defaultValue) {
        if (typeof(T) != typeof(string)) {
            throw new NotSupportedException("Only string settings are supported.");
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

        // Unique temp name (several stores can share one file, e.g. Android widgets and boot rescheduling) and a
        // single replacing move: the settings file is never absent, so a crash mid-save cannot lose user data.
        var tempPath = $"{_path}.{Guid.NewGuid():N}.tmp";
        try {
            File.WriteAllText(tempPath, text);
            File.Move(tempPath, _path, overwrite: true);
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
