using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using MauiWebber;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.AppNotifications;
using WithinPrayer.Core.Services;
using WithinPrayer.Services;
using Windows.System;
using WinRT.Interop;
using WinForms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace WithinPrayer.WinUI {
    public partial class App : MauiWinUIApplication {
        private IntPtr _windowHandle;
        private AppWindow? _appWindow;
        private readonly WindowsBackgroundModeService _backgroundModeService = new();
        private WinForms.NotifyIcon? _trayIcon;
        private WinForms.ContextMenuStrip? _trayMenu;
        private WinForms.ToolStripMenuItem? _trayExitItem;
        private SettingsService? _settingsService;
        private WinForms.ToolStripMenuItem? _trayTestAdhanItem;
        private WinForms.ToolStripMenuItem? _trayStartWithWindowsItem;
        private Drawing.Icon? _trayIconImage;
        private bool _trayIconFromFile;
        private bool _hideOnLaunch;
        private bool _isExitRequested;
        private bool _safeStartupMode;
        private bool _startupStabilityMarked;
        private bool _windowsNavigationAcceleratorsInstalled;
        private FileSystemWatcher? _openRequestWatcher;
        private static readonly string DataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrayAdFree");

        public App() {
            Trace("WinUI.App.ctor:start");
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", MauiWebber.MauiWebberWebView2.BrowserArguments());
            Trace("WinUI.WebView2.AccessibilityForced");
            InitializeComponent();
            Trace("WinUI.App.ctor:end");
        }

        protected override MauiApp CreateMauiApp() {
            Trace("WinUI.CreateMauiApp:start");
            var app = MauiProgram.CreateMauiApp();
            Trace("WinUI.CreateMauiApp:end");
            return app;
        }

        private static void RegisterNotifications() {
            Trace("WinUI.RegisterNotifications:start");
#if !PRAY_MSIX
            SetCurrentProcessExplicitAppUserModelID("Rynex.WithinPrayer");
#endif
            AppNotificationManager.Default.NotificationInvoked += OnNotificationInvoked;
            AppNotificationManager.Default.Register();
            Trace("WinUI.RegisterNotifications:end");
        }

        private static void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args) {
            try {
                if (args.Arguments is System.Collections.IDictionary arguments &&
                    arguments["action"]?.ToString() == "qadaPrayed" &&
                    arguments["prayer"]?.ToString() is { } prayer) {
                    _ = global::WithinPrayer.Services.QadaReminderActions.RecordPrayedAsync(prayer, null);
                    return;
                }

                if (!IsControlNotificationInvocation(args)) {
                    return;
                }

                if (global::WithinPrayer.App.Services?.GetService(typeof(IAdhanPlaybackService)) is IAdhanPlaybackService playbackService) {
                    _ = playbackService.StopAsync();
                }
            } catch {
            }
        }

        private static bool IsControlNotificationInvocation(AppNotificationActivatedEventArgs args) {
            Dictionary<string, string?>? values = null;
            if (args.Arguments is System.Collections.IDictionary dictionary && dictionary.Count > 0) {
                values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                foreach (System.Collections.DictionaryEntry entry in dictionary) {
                    var key = entry.Key?.ToString();
                    if (string.IsNullOrWhiteSpace(key)) {
                        continue;
                    }

                    values[key] = entry.Value?.ToString();
                }
            }

            return WindowsNotificationActionParser.ShouldStopAdhan(args.Argument, values);
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args) {
            var launchArguments = string.IsNullOrWhiteSpace(args.Arguments)
                ? string.Join(' ', Environment.GetCommandLineArgs().Skip(1))
                : args.Arguments;
            var isBackgroundLaunch = WindowsBackgroundModeService.IsBackgroundLaunch(launchArguments);
            _safeStartupMode = WindowsStartupSafety.ArmStartupPendingMarker();
            RuntimeStabilityState.SetWindowsSafeStartupMode(_safeStartupMode);
            Trace($"WinUI.OnLaunched:start args='{launchArguments}'");
            Trace($"WinUI.OnLaunched:safeStartupMode={_safeStartupMode}");
            _hideOnLaunch = isBackgroundLaunch || WindowsWidgetStartupRegistration.IsCompanionLaunch(launchArguments);
            Trace($"WinUI.OnLaunched:hideOnLaunch={_hideOnLaunch}");

            try {
                RegisterNotifications();
            } catch (Exception ex) {
                Trace($"WinUI.OnLaunched:RegisterNotifications:exception {ex}");
            }

            Trace("WinUI.OnLaunched:beforeBase");
            base.OnLaunched(args);
            Trace("WinUI.OnLaunched:afterBase");

            try {
                _settingsService = global::WithinPrayer.App.Services?.GetService(typeof(SettingsService)) as SettingsService;
                if (_settingsService is not null) {
                    _settingsService.Committed += OnSettingsCommitted;
                    OnSettingsCommitted(_settingsService, EventArgs.Empty);
                    if (isBackgroundLaunch &&
                        !_settingsService.Load().Notifications.RunBackgroundServiceOnWindows) {
                        _hideOnLaunch = false;
                    }
                }
                if (_safeStartupMode) {
                    Trace("WinUI.OnLaunched:skipHookBackgroundBehavior_safeMode");
                } else {
                    HookBackgroundBehavior();
                    Trace("WinUI.OnLaunched:afterHookBackgroundBehavior");
                }
            } catch (Exception ex) {
                Trace($"WinUI.OnLaunched:HookBackgroundBehavior:exception {ex}");
            }

            try {
                WatchOpenRequests();
            } catch (Exception ex) {
                Trace($"WinUI.OnLaunched:WatchOpenRequests:exception {ex}");
            }

            _ = MarkStartupStableAfterDelayAsync(Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
        }

        /// <summary>
        /// The Widgets Board's "Customize" asks the app to open its widget settings (<see cref="WindowsOpenRequest"/>):
        /// once at start, and whenever the request file appears while the app runs.
        /// </summary>
        private void WatchOpenRequests() {
            Directory.CreateDirectory(DataRoot);
            var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            void Take() => dispatcher.TryEnqueue(() => _ = OpenRequestedRouteAsync());
            _openRequestWatcher = new FileSystemWatcher(DataRoot, WindowsOpenRequest.FileName) {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
            };
            _openRequestWatcher.Created += (_, _) => Take();
            _openRequestWatcher.Renamed += (_, _) => Take();
            _openRequestWatcher.Changed += (_, _) => Take();
            _openRequestWatcher.EnableRaisingEvents = true;
            Take();
        }

        private async Task OpenRequestedRouteAsync() {
            var route = WindowsOpenRequest.TryTake(DataRoot);
            if (route == null) return;
            Trace($"WinUI.OpenRequest:{route}");
            RestoreWindow();
            for (var attempt = 0; attempt < 40; attempt++) {
                var shell = Microsoft.Maui.Controls.Shell.Current;
                var page = shell?.CurrentPage as MauiWebberPage
                    ?? shell?.CurrentItem?.CurrentItem?.Navigation?.NavigationStack.LastOrDefault() as MauiWebberPage
                    ?? Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Page as MauiWebberPage;
                if (page != null) {
                    await page.NavigateToRouteAsync(route, TimeSpan.FromSeconds(12)).ConfigureAwait(true);
                    return;
                }
                await Task.Delay(250).ConfigureAwait(true);
            }
            Trace("WinUI.OpenRequest:noWebPage");
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string appID);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private const int SwHide = 0;
        private const int SwShow = 5;
        private const int SwRestore = 9;

        private void HookBackgroundBehavior() {
            Trace("WinUI.HookBackgroundBehavior:start");
            var mauiWindow = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault();
            if (mauiWindow?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window nativeWindow) {
                Trace("WinUI.HookBackgroundBehavior:noNativeWindow");
                return;
            }

            _windowHandle = WindowNative.GetWindowHandle(nativeWindow);
            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_windowHandle);
            _appWindow = AppWindow.GetFromWindowId(windowId);
            Trace($"WinUI.HookBackgroundBehavior:windowHandle={_windowHandle}");
            _appWindow.Closing -= OnAppWindowClosing;
            _appWindow.Closing += OnAppWindowClosing;

            if (nativeWindow.Content is UIElement root) {
                InstallWindowsNavigationAccelerators(root);
            }

            InitializeTrayIcon();

            if (_hideOnLaunch) {
                Trace("WinUI.HookBackgroundBehavior:HideWindow");
                HideWindow();
            }

            Trace("WinUI.HookBackgroundBehavior:end");
        }

        private void InstallWindowsNavigationAccelerators(UIElement root) {
            if (_windowsNavigationAcceleratorsInstalled) {
                Trace("WinUI.NavigationAccelerators:alreadyInstalled");
                return;
            }

            AddNavigationAccelerator(root, VirtualKey.GoBack, VirtualKeyModifiers.None, "back");
            AddNavigationAccelerator(root, VirtualKey.Left, VirtualKeyModifiers.Menu, "back");
            AddNavigationAccelerator(root, VirtualKey.GoForward, VirtualKeyModifiers.None, "forward");
            AddNavigationAccelerator(root, VirtualKey.Right, VirtualKeyModifiers.Menu, "forward");
            root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
            _windowsNavigationAcceleratorsInstalled = true;
            Trace("WinUI.NavigationAccelerators:installed");
        }

        private void AddNavigationAccelerator(UIElement root, VirtualKey key, VirtualKeyModifiers modifiers, string direction) {
            var accelerator = new Microsoft.UI.Xaml.Input.KeyboardAccelerator {
                Key = key,
                Modifiers = modifiers
            };
            accelerator.Invoked += async (_, args) => {
                args.Handled = await TryDispatchMauiWebberNavigationAsync(direction).ConfigureAwait(true);
                Trace($"WinUI.NavigationAccelerator:{direction}:handled={args.Handled}");
            };
            root.KeyboardAccelerators.Add(accelerator);
        }

        private static async Task<bool> TryDispatchMauiWebberNavigationAsync(string direction) {
            if (TryGetCurrentMauiWebberPage() is not { } webPage) {
                return false;
            }

            return string.Equals(direction, "forward", StringComparison.OrdinalIgnoreCase)
                ? await webPage.TryHandleForwardNavigationAsync().ConfigureAwait(true)
                : await webPage.TryHandleBackNavigationAsync().ConfigureAwait(true);
        }

        private static MauiWebberPage? TryGetCurrentMauiWebberPage() {
            var shell = Microsoft.Maui.Controls.Shell.Current;
            if (shell == null) {
                return null;
            }

            var currentSection = shell.CurrentItem?.CurrentItem;
            var sectionStack = currentSection?.Navigation?.NavigationStack;
            if (sectionStack?.Count > 0 && sectionStack[^1] is MauiWebberPage sectionWebPage) {
                return sectionWebPage;
            }

            var shellStack = shell.Navigation?.NavigationStack;
            if (shellStack?.Count > 0 && shellStack[^1] is MauiWebberPage shellWebPage) {
                return shellWebPage;
            }

            return shell.CurrentPage as MauiWebberPage;
        }

        private void InitializeTrayIcon() {
            Trace("WinUI.InitializeTrayIcon:start");
            if (_trayIcon != null) {
                Trace("WinUI.InitializeTrayIcon:alreadyInitialized");
                return;
            }

            _trayMenu = new WinForms.ContextMenuStrip();
            _trayMenu.Opening += OnTrayMenuOpening;
            _trayTestAdhanItem = new WinForms.ToolStripMenuItem();
            _trayTestAdhanItem.Click += OnTrayTestAdhanClicked;

            _trayStartWithWindowsItem = new WinForms.ToolStripMenuItem {
                CheckOnClick = true
            };
            _trayStartWithWindowsItem.Click += OnTrayStartWithWindowsClicked;

            _trayExitItem = new WinForms.ToolStripMenuItem();
            _trayExitItem.Click += OnTrayExitClicked;

            _trayMenu.Items.Add(_trayTestAdhanItem);
            _trayMenu.Items.Add(_trayStartWithWindowsItem);
            _trayMenu.Items.Add(new WinForms.ToolStripSeparator());
            _trayMenu.Items.Add(_trayExitItem);

            var trayIconPath = Path.Combine(AppContext.BaseDirectory, "tray.ico");
            if (File.Exists(trayIconPath)) {
                _trayIconImage = new Drawing.Icon(trayIconPath);
                _trayIconFromFile = true;
            } else {
                _trayIconImage = Drawing.SystemIcons.Application;
                _trayIconFromFile = false;
            }

            _trayIcon = new WinForms.NotifyIcon {
                Icon = _trayIconImage,
                Text = "Within Prayer",
                Visible = true,
                ContextMenuStrip = _trayMenu
            };
            _trayIcon.MouseDoubleClick += OnTrayIconMouseDoubleClick;
            Trace("WinUI.InitializeTrayIcon:end");
        }

        private void OnTrayIconMouseDoubleClick(object? sender, WinForms.MouseEventArgs e) {
            if (e.Button == WinForms.MouseButtons.Left) {
                RestoreWindow();
            }
        }

        private void OnTrayMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e) {
            if (_trayMenu == null || _trayTestAdhanItem == null || _trayStartWithWindowsItem == null || _trayExitItem == null) {
                return;
            }

            _trayTestAdhanItem.Text = LocalizationManager.Translate("TrayTestAdhan");
            _trayStartWithWindowsItem.Text = LocalizationManager.Translate("TrayStartMinimizedWithWindows");
            _trayExitItem.Text = LocalizationManager.Translate("TrayExitApp");
            _trayStartWithWindowsItem.Checked = _backgroundModeService.IsEnabled();
        }

        private async void OnTrayTestAdhanClicked(object? sender, EventArgs e) {
            try {
                if (global::WithinPrayer.App.Services?.GetService(typeof(SettingsService)) is not SettingsService settingsService ||
                    global::WithinPrayer.App.Services?.GetService(typeof(IAdhanPlaybackService)) is not IAdhanPlaybackService playbackService) {
                    return;
                }

                var soundKey = settingsService.Load().Notifications.SoundKey;
                await playbackService.PlayPreviewAsync(soundKey).ConfigureAwait(false);
            } catch {
            }
        }

        private void OnTrayStartWithWindowsClicked(object? sender, EventArgs e) {
            if (_trayStartWithWindowsItem == null || _settingsService is null) {
                return;
            }

            var settings = _settingsService.Load();
            _settingsService.Save(settings with {
                Notifications = settings.Notifications with { RunBackgroundServiceOnWindows = _trayStartWithWindowsItem.Checked }
            });
            _trayStartWithWindowsItem.Checked = _backgroundModeService.IsEnabled();
        }

        private void OnSettingsCommitted(object? sender, EventArgs e) {
            if (_settingsService is not null &&
                !_backgroundModeService.SetEnabled(_settingsService.Load().Notifications.RunBackgroundServiceOnWindows)) {
                Trace("WinUI.BackgroundStartup:couldNotApplyPreference");
            }
        }

        private void OnTrayExitClicked(object? sender, EventArgs e) {
            Trace("WinUI.OnTrayExitClicked");
            _isExitRequested = true;
            DisposeTrayIcon();
            Exit();
        }

        private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args) {
            Trace("WinUI.OnAppWindowClosing:start");
            if (_isExitRequested) {
                DisposeTrayIcon();
                Trace("WinUI.OnAppWindowClosing:exitRequested");
                return;
            }

            if (!ShouldHideOnClose()) {
                DisposeTrayIcon();
                Trace("WinUI.OnAppWindowClosing:allowClose");
                return;
            }

            args.Cancel = true;
            HideWindow();
            Trace("WinUI.OnAppWindowClosing:hidden");
        }

        private bool ShouldHideOnClose() {
            try {
                if (global::WithinPrayer.App.Services?.GetService(typeof(SettingsService)) is SettingsService settingsService) {
                    return settingsService.Load().Notifications.HideOnCloseOnWindows;
                }
            } catch {
            }

            return false;
        }

        private void HideWindow() {
            if (_windowHandle != IntPtr.Zero) {
                ShowWindow(_windowHandle, SwHide);
                Trace("WinUI.HideWindow:applied");
            }
        }

        private void RestoreWindow() {
            if (_windowHandle == IntPtr.Zero) {
                Trace("WinUI.RestoreWindow:noHandle");
                return;
            }

            ShowWindow(_windowHandle, SwShow);
            ShowWindow(_windowHandle, SwRestore);
            SetForegroundWindow(_windowHandle);
            Trace("WinUI.RestoreWindow:applied");
        }

        private void DisposeTrayIcon() {
            Trace("WinUI.DisposeTrayIcon:start");
            if (_trayIcon != null) {
                _trayIcon.Visible = false;
                _trayIcon.MouseDoubleClick -= OnTrayIconMouseDoubleClick;
                _trayIcon.Dispose();
                _trayIcon = null;
            }

            if (_trayIconImage != null && _trayIconFromFile) {
                _trayIconImage.Dispose();
                _trayIconImage = null;
            }
            _trayIconFromFile = false;

            if (_trayTestAdhanItem != null) {
                _trayTestAdhanItem.Click -= OnTrayTestAdhanClicked;
                _trayTestAdhanItem = null;
            }

            if (_trayStartWithWindowsItem != null) {
                _trayStartWithWindowsItem.Click -= OnTrayStartWithWindowsClicked;
                _trayStartWithWindowsItem = null;
            }

            if (_trayExitItem != null) {
                _trayExitItem.Click -= OnTrayExitClicked;
                _trayExitItem = null;
            }

            if (_trayMenu != null) {
                _trayMenu.Opening -= OnTrayMenuOpening;
                _trayMenu.Dispose();
                _trayMenu = null;
            }
            Trace("WinUI.DisposeTrayIcon:end");
        }

        private async Task MarkStartupStableAfterDelayAsync(Microsoft.UI.Dispatching.DispatcherQueue dispatcher) {
            if (_startupStabilityMarked) {
                return;
            }

            try {
                await Task.Delay(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
                if (_startupStabilityMarked || _isExitRequested) {
                    return;
                }

                _startupStabilityMarked = true;
                WindowsStartupSafety.MarkStartupStable();
                Trace("WinUI.StartupStable:markerCleared");
                dispatcher.TryEnqueue(() => {
                    if (_trayIcon is null && !_isExitRequested) {
                        try {
                            HookBackgroundBehavior();
                        } catch (Exception ex) {
                            Trace($"WinUI.StartupStable:HookBackgroundBehavior:exception {ex}");
                        }
                    }
                });
            } catch (Exception ex) {
                Trace($"WinUI.StartupStable:exception {ex}");
            }
        }

        private static void Trace(string message) {
            WindowsStartupSafety.Trace(message);
        }
    }
}
