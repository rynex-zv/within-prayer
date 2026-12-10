using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
#if ANDROID
using WithinPrayer.Platforms.Android;
#endif
using WithinPrayer.Services;

namespace WithinPrayer {
    public partial class App : Application {
        public static IServiceProvider? Services { get; private set; }
        public static event EventHandler? AppResumed;
        private readonly IServiceProvider _services;
        private readonly IAppLogger _logger;
        private readonly IStartupNavigationService _startupNavigationService;
        private Window? _mainWindow;
        private bool _startupNotificationBootstrapQueued;
#if WINDOWS && PRAY_WIDGETS
        private bool _widgetCompanionStartupQueued;
#endif

        public App(IServiceProvider services, IAppLogger logger) {
            StartupTiming.Mark("App start");
            InitializeComponent();
            StartupTiming.Mark("App resources loaded");
            _services = services;
            Services = services;
            _logger = logger;
            _startupNavigationService = services.GetRequiredService<IStartupNavigationService>();
            _logger.LogEvent("AppCtor", "start");
            RegisterExceptionHandlers();

            var startupSettings = LoadSettingsSafe();
            LocalizationBootstrapper.EnsureInitialized(startupSettings.Language);
            _logger.LogEvent("AppCtor", "Theme.Apply.start");
            try {
                ThemeManager.ApplyTheme(startupSettings);
                _logger.LogEvent("AppCtor", "Theme.Apply.ok");
            } catch (Exception ex) {
                _logger.LogException(ex, "App.ThemeManager.ApplyTheme");
                _logger.LogEvent("AppCtor", "Theme.Apply.failed");
            }

            try {
                _logger.LogEvent("AppCtor", "AdhanPlayback.Resolve.start");
                var playbackService = _services.GetRequiredService<IAdhanPlaybackService>();
                _logger.LogEvent("AppCtor", "AdhanPlayback.Resolve.ok");
                _logger.LogEvent("AppCtor", "AdhanPlayback.Initialize.start");
                playbackService.Initialize();
                _logger.LogEvent("AppCtor", "AdhanPlayback.Initialize.ok");
            } catch (Exception ex) {
                _logger.LogException(ex, "App.InitializeAdhanPlaybackService");
            }
            TryProcessPendingAlarmUi("AppCtor");
            _logger.LogEvent("AppCtor", "end");
            StartupTiming.Mark("App ready");
        }

        protected override Window CreateWindow( IActivationState? activationState ) {
            try {
                StartupTiming.Mark("CreateWindow start");
                _logger.LogEvent("CreateWindow", "beforeResolveRoot");
                var rootPage = _startupNavigationService.CreateStartupPage();
                _mainWindow = new Window(rootPage);
#if WINDOWS
                // WinUI's main window is not a Unicode window: an Arabic title came out as "????" (or cut short with a
                // UTF-8 code page). The taskbar shows the brand name, the same name Windows shows in Start.
                _mainWindow.Title = "Within Prayer";
#endif
                QueueStartupNotificationBootstrap("CreateWindow");
                QueueWidgetCompanionStartup();
                TryProcessPendingAlarmUi("CreateWindow");
#if ANDROID
                RunAfterFirstScreen(() => WidgetUpdateCoordinator.RequestImmediateRefresh("CreateWindow"));
#endif
                StartupTiming.Mark("CreateWindow done");
                return _mainWindow;
            } catch (Exception ex) {
                _logger.LogException(ex, "App.CreateWindow");
                _logger.LogEvent("CreateWindow", "fallbackPage");
                var fallbackPage = new ContentPage {
                    BackgroundColor = Color.FromArgb("#08111D"),
                    Content = new ScrollView {
                        Content = new VerticalStackLayout {
                            Padding = new Thickness(20, 36, 20, 20),
                            Spacing = 12,
                            Children = {
                                new Label {
                                    Text = "Failed to load UI.",
                                    TextColor = Colors.White,
                                    FontAttributes = FontAttributes.Bold,
                                    FontSize = 22
                                },
                                new Label {
                                    Text = ex.Message,
                                    TextColor = Color.FromArgb("#D3E2F5"),
                                    FontSize = 14
                                }
                            }
                        }
                    }
                };
                return new Window(fallbackPage);
            }
        }

        private void QueueStartupNotificationBootstrap(string reason) {
            if (_startupNotificationBootstrapQueued) {
                return;
            }

            _startupNotificationBootstrapQueued = true;
            RunAfterFirstScreen(() => TryScheduleNotifications(reason));
        }

        // Startup work the first screen does not need (notification schedule, widget refresh) waits until the app is on
        // screen instead of competing with it for the CPU. Alarm handling is never deferred.
        private static readonly TimeSpan FirstScreenDelay = TimeSpan.FromSeconds(2);

        private static void RunAfterFirstScreen(Action action) {
            _ = Task.Run(async () => {
                await Task.Delay(FirstScreenDelay).ConfigureAwait(false);
                await MainThread.InvokeOnMainThreadAsync(action).ConfigureAwait(false);
            });
        }

        private void QueueWidgetCompanionStartup() {
#if WINDOWS && PRAY_WIDGETS
            if (_widgetCompanionStartupQueued) return;
            _widgetCompanionStartupQueued = true;
            var acceptanceLaunch = false;
#if DEBUG
            acceptanceLaunch = string.Equals(Environment.GetEnvironmentVariable("PRAY_WIDGET_COMPANION_ACCEPTANCE"), "true", StringComparison.OrdinalIgnoreCase);
#endif
            if (!acceptanceLaunch && !_services.GetRequiredService<WidgetProfileService>().Snapshot().Companion.StartWithWindows) return;
            _ = Task.Run(async () => {
                await Task.Delay(750).ConfigureAwait(false);
                try {
                    await _services.GetRequiredService<IWindowsWidgetCompanionService>().OpenAsync().ConfigureAwait(false);
                } catch (Exception ex) {
                    _logger.LogException(ex, "WidgetCompanion.Startup");
                }
            });
#endif
        }

        protected override void OnStart() {
            base.OnStart();
            TryScheduleNotifications("OnStart");
            TryProcessPendingAlarmUi("OnStart");
#if ANDROID
            WidgetUpdateCoordinator.RequestImmediateRefresh("OnStart");
#endif
            QueueWindowsWidgetProjectionRefresh("OnStart");
        }

        protected override void OnSleep() {
            // Settings are written behind the UI; make sure nothing waits in memory while the app is suspended.
            FileSettingsStore.FlushAll();
            base.OnSleep();
        }

        protected override void OnResume() {
            base.OnResume();
            TryScheduleNotifications("OnResume");
            TryProcessPendingAlarmUi("OnResume");
            AppResumed?.Invoke(this, EventArgs.Empty);
#if ANDROID
            WidgetUpdateCoordinator.RequestImmediateRefresh("OnResume");
#endif
            QueueWindowsWidgetProjectionRefresh("OnResume");
        }

        private void QueueWindowsWidgetProjectionRefresh(string reason) {
            if (!OperatingSystem.IsWindows()) return;
            try {
                var publisher = _services.GetRequiredService<IWindowsWidgetProjectionPublisher>();
                _ = publisher.RefreshAsync(reason);
            } catch (Exception ex) {
                _logger.LogException(ex, $"App.QueueWindowsWidgetProjectionRefresh:{reason}");
            }
        }

        private void TryScheduleNotifications(string reason) {
            try {
                var settings = LoadSettingsSafe();
                if (!settings.OnboardingCompleted) {
                    _logger.LogEvent("TryScheduleNotifications", $"skip_onboarding:{reason}");
                    return;
                }

                _logger.LogEvent("TryScheduleNotifications", $"start:{reason}");
                var bootstrapper = _services.GetRequiredService<NotificationBootstrapper>();
                _ = bootstrapper.EnsureScheduledAsync(reason, requestPermissions: false);
                _logger.LogEvent("TryScheduleNotifications", $"queued:{reason}");
            } catch (Exception ex) {
                _logger.LogException(ex, "App.TryScheduleNotifications");
            }
        }

        internal static void NotifyUiActivated(string reason) {
            if (Current is App app) {
                app.TryProcessPendingAlarmUi(reason);
            }
        }

        private void TryProcessPendingAlarmUi(string reason) {
#if ANDROID
            try {
                AndroidAlarmLaunchCoordinator.TryDispatchPending(reason);
                if (Services?.GetService(typeof(AdhanPlaybackService)) is AdhanPlaybackService playbackService) {
                    _ = playbackService.TryPresentPendingAlarmScreenAsync(reason);
                }
            } catch (Exception ex) {
                _logger.LogException(ex, $"App.TryProcessPendingAlarmUi:{reason}");
            }
#endif
        }

        private void RegisterExceptionHandlers() {
            // Each crash is also kept as a small file (NativeCrashStore) for the opt-in diagnostic reports.
            AppDomain.CurrentDomain.UnhandledException += (_, args) => {
                var exception = args.ExceptionObject as Exception ?? new Exception("Unknown unhandled exception");
                _logger.LogException(exception, "AppDomain.UnhandledException");
                NativeCrashStore.Save(exception, "AppDomain.UnhandledException", fatal: args.IsTerminating);
            };

            TaskScheduler.UnobservedTaskException += (_, args) => {
                _logger.LogException(args.Exception, "TaskScheduler.UnobservedTaskException");
                NativeCrashStore.Save(args.Exception, "TaskScheduler.UnobservedTaskException", fatal: false);
                args.SetObserved();
            };
#if ANDROID
            Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += (_, args) => {
                NativeCrashStore.Save(args.Exception, "Android.UnhandledException", fatal: true);
            };
#endif
        }

        private AppSettings LoadSettingsSafe() {
            try {
                return _services.GetRequiredService<SettingsService>().Load();
            } catch (Exception ex) {
                _logger.LogException(ex, "App.LoadSettingsSafe");
                return new AppSettings();
            }
        }

    }
}
