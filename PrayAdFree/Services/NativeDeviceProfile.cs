using System.Runtime.InteropServices;
using Microsoft.Maui.Devices;

namespace Pray_Ad_Free.Services;

/// <summary>
/// Coarse hardware for diagnostic reports: total RAM, CPU cores, architecture, processor name and OS version.
/// Never the device model, manufacturer or any id. The page rounds RAM to a common size before sending.
/// Read once and kept; every part that fails is simply left out.
/// </summary>
public static class NativeDeviceProfile {
    private static readonly Lazy<object> Profile = new(Read);

    public static object Current => Profile.Value;

    private static object Read() => new {
        ramGb = Safe(TotalRamGb),
        cores = Environment.ProcessorCount,
        arch = Safe(() => RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()),
        cpu = Safe(ProcessorName),
        osVersion = Safe(() => DeviceInfo.Current.VersionString),
    };

    private static double? TotalRamGb() {
        long bytes = 0;
#if ANDROID
        if (Android.App.Application.Context.GetSystemService(Android.Content.Context.ActivityService) is Android.App.ActivityManager manager) {
            var info = new Android.App.ActivityManager.MemoryInfo();
            manager.GetMemoryInfo(info);
            bytes = info.TotalMem;
        }
#elif IOS || MACCATALYST
        bytes = (long)Foundation.NSProcessInfo.ProcessInfo.PhysicalMemory;
#endif
        if (bytes <= 0) bytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return bytes > 0 ? Math.Round(bytes / 1024d / 1024d / 1024d, 1) : null;
    }

    private static string? ProcessorName() {
#if ANDROID
        // Android 12+: the chip, e.g. "Qualcomm SM8550". Older: the board family, e.g. "qcom".
        if (OperatingSystem.IsAndroidVersionAtLeast(31)) {
            var soc = $"{Android.OS.Build.SocManufacturer} {Android.OS.Build.SocModel}".Trim();
            if (!string.IsNullOrWhiteSpace(soc) && !soc.Contains("unknown", StringComparison.OrdinalIgnoreCase)) return soc;
        }
        return Android.OS.Build.Hardware;
#elif WINDOWS
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return (key?.GetValue("ProcessorNameString") as string)?.Trim();
#else
        // iPhone and iPad do not name their processor without naming the model, so it is left out.
        return null;
#endif
    }

    private static T? Safe<T>(Func<T?> read) {
        try {
            return read();
        } catch {
            return default;
        }
    }
}
