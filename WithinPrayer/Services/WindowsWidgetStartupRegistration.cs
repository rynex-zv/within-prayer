using System.Diagnostics;
using WithinPrayer.Core.Models;
#if WINDOWS
using Microsoft.Win32;
#endif

namespace WithinPrayer.Services;

public interface IWindowsWidgetStartupRegistration {
    bool IsSupported { get; }
    bool IsEnabled();
    bool SetEnabled(bool enabled);
}

public sealed class WindowsWidgetStartupRegistration : IWindowsWidgetStartupRegistration {
    public const string LaunchArgument = WidgetCompanionLaunch.Argument;
#if WINDOWS && PRAY_WIDGETS
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "PrayAdFreeWidgetCompanion";
#endif
    public bool IsSupported => OperatingSystem.IsWindows()
#if !PRAY_WIDGETS
        && false
#endif
        ;

    public bool IsEnabled() {
#if WINDOWS && PRAY_WIDGETS
        try {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            var raw = key?.GetValue(RunValueName) as string;
            return !string.IsNullOrWhiteSpace(raw) && raw.Contains(LaunchArgument, StringComparison.OrdinalIgnoreCase);
        } catch { return false; }
#else
        return false;
#endif
    }

    public bool SetEnabled(bool enabled) {
#if WINDOWS && PRAY_WIDGETS
        try {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true);
            if (key == null) return false;
            if (enabled) {
                var path = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(path)) return false;
                key.SetValue(RunValueName, $"\"{path}\" {LaunchArgument}", RegistryValueKind.String);
            } else key.DeleteValue(RunValueName, false);
            return IsEnabled() == enabled;
        } catch { return false; }
#else
        return !enabled;
#endif
    }

    public static bool IsCompanionLaunch(string? arguments) => WidgetCompanionLaunch.IsRequested(arguments);
}
