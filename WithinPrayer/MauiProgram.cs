using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.IO;
using System;
using WithinPrayer.Core.Services;
using Plugin.LocalNotification;
using Plugin.LocalNotification.AndroidOption;
using Plugin.LocalNotification.iOSOption;
using Plugin.LocalNotification.WindowsOption;
using WithinPrayer.Pages;
using WithinPrayer.Services;
using MauiWebber;

namespace WithinPrayer {
    public static class MauiProgram {
        /// <summary>PRAY_BRIDGE_TRACE=true|false wins; otherwise tracing follows automation runs (E2E diagnostics).</summary>
    internal static bool BridgeTracingEnabled() {
        var value = Environment.GetEnvironmentVariable("PRAY_BRIDGE_TRACE");
        return bool.TryParse(value, out var explicitValue) ? explicitValue : AutomationRuntime.IsEnabled;
    }

    public static MauiApp CreateMauiApp() {
            StartupTiming.Mark("CreateMauiApp start");
            LocalizationBootstrapper.EnsureInitialized();
            StartupTiming.Mark("Localization ready");

            WindowsPackagedDataMigration.Run();
            var builder = MauiApp.CreateBuilder();
            // Label tables (~33 KB) inside bridge answers are serialized once per language (same bytes as before).
            MauiWebberPage.AddJsonConverter(new WithinPrayer.Core.Services.CachedLabelsJsonConverter());
            builder
                .UseMauiApp<App>()
                .ConfigureMauiHandlers(handlers => {
#if ANDROID
                    Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("WithinPrayer.EntryTint", static (handler, _) => {
                        if (handler.PlatformView is null) {
                            return;
                        }

                        handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(
                            ResolveAndroidThemeColor("InputTint", "InputTintDark", "#2FB79D"));
                        ApplyAndroidInputSurface(handler.PlatformView);
                    });

                    Microsoft.Maui.Handlers.PickerHandler.Mapper.AppendToMapping("WithinPrayer.PickerTint", static (handler, _) => {
                        if (handler.PlatformView is null) {
                            return;
                        }

                        handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(
                            ResolveAndroidThemeColor("InputTint", "InputTintDark", "#2FB79D"));
                        ApplyAndroidInputSurface(handler.PlatformView);
                    });

                    Microsoft.Maui.Handlers.DatePickerHandler.Mapper.AppendToMapping("WithinPrayer.DatePickerTint", static (handler, _) => {
                        if (handler.PlatformView is null) {
                            return;
                        }

                        handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(
                            ResolveAndroidThemeColor("InputTint", "InputTintDark", "#2FB79D"));
                        ApplyAndroidInputSurface(handler.PlatformView);
                    });

                    Microsoft.Maui.Handlers.TimePickerHandler.Mapper.AppendToMapping("WithinPrayer.TimePickerTint", static (handler, _) => {
                        if (handler.PlatformView is null) {
                            return;
                        }

                        handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(
                            ResolveAndroidThemeColor("InputTint", "InputTintDark", "#2FB79D"));
                        ApplyAndroidInputSurface(handler.PlatformView);
                    });

                    Microsoft.Maui.Handlers.SwitchHandler.Mapper.AppendToMapping("WithinPrayer.SwitchTint", static (handler, _) => {
                        if (handler.PlatformView is not AndroidX.AppCompat.Widget.SwitchCompat switchCompat) {
                            return;
                        }

                        ApplyAndroidSwitchSurface(switchCompat);
                    });
#endif
                })
                .UseLocalNotification(options => {
                    var stopAction = new NotificationAction(AdhanPlaybackService.StopActionId) {
                        Title = ResolveStopActionTitle(),
                        Android = new AndroidAction {
                            LaunchAppWhenTapped = false
                        },
                        IOS = new iOSAction {
                            Action = iOSActionType.None
                        },
                        Windows = new WindowsAction {
                            LaunchAppWhenTapped = false,
                            DismissWhenTapped = true
                        }
                    };
                    var snooze10Action = new NotificationAction(AdhanPlaybackService.Snooze10ActionId) {
                        Title = ResolveSnooze10ActionTitle(),
                        Android = new AndroidAction {
                            LaunchAppWhenTapped = false
                        },
                        IOS = new iOSAction {
                            Action = iOSActionType.None
                        },
                        Windows = new WindowsAction {
                            LaunchAppWhenTapped = false,
                            DismissWhenTapped = true
                        }
                    };
                    var customSnoozeAction = new NotificationAction(AdhanPlaybackService.OpenCustomSnoozeActionId) {
                        Title = ResolveCustomSnoozeActionTitle(),
                        Android = new AndroidAction {
                            LaunchAppWhenTapped = true
                        },
                        IOS = new iOSAction {
                            Action = iOSActionType.Foreground
                        },
                        Windows = new WindowsAction {
                            LaunchAppWhenTapped = true,
                            DismissWhenTapped = true
                        }
                    };

                    options.AddCategory(new NotificationCategory(NotificationCategoryType.Status) {
                        ActionList = new HashSet<NotificationAction> { stopAction }
                    });
                    options.AddCategory(new NotificationCategory(NotificationCategoryType.Event) {
                        ActionList = new HashSet<NotificationAction> { customSnoozeAction, stopAction }
                    });
                    options.AddCategory(new NotificationCategory(NotificationCategoryType.Recommendation) {
                        ActionList = new HashSet<NotificationAction> { snooze10Action, customSnoozeAction, stopAction }
                    });
                    // "After each prayer" qada reminders: "Prayed it" records one qada of that prayer without opening the app.
                    options.AddCategory(new NotificationCategory(NotificationCategoryType.Reminder) {
                        ActionList = new HashSet<NotificationAction> {
                            new(QadaReminderActions.PrayedActionId) {
                                Title = LocalizationManager.Translate("qadaReminderPrayedAction"),
                                Android = new AndroidAction { LaunchAppWhenTapped = false },
                                IOS = new iOSAction { Action = iOSActionType.None },
                                Windows = new WindowsAction { LaunchAppWhenTapped = false, DismissWhenTapped = true }
                            }
                        }
                    });
                })
                .ConfigureFonts(fonts => {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                    fonts.AddFont("Cairo-Variable.ttf", "Cairo");
                    fonts.AddFont("NotoNaskhArabic-Variable.ttf", "NotoNaskhArabic");
                });
#if DEBUG
            builder.Logging.AddDebug();
#endif

            builder.Services.AddSingleton<ISettingsStore>(_ => new FileSettingsStore(AutomationRuntime.SettingsPath));
            builder.Services.AddSingleton<SettingsService>();
            builder.Services.AddSingleton<ISettingsRepository>(sp => sp.GetRequiredService<SettingsService>());
            builder.Services.AddSingleton<IApplicationTransactionFactory>(sp => sp.GetRequiredService<SettingsService>());
            builder.Services.AddSingleton<ApplicationOperationCoalescer>();
            builder.Services.AddSingleton(_ => new WidgetProfileService(
                new JsonFileWidgetProfileRepository(WidgetStoragePaths.ProfilePath)));
#if WINDOWS && PRAY_WIDGETS
            builder.Services.AddSingleton<IWindowsWidgetCompanionService, WindowsWidgetCompanionService>();
#else
            builder.Services.AddSingleton<IWindowsWidgetCompanionService, NullWindowsWidgetCompanionService>();
#endif
            builder.Services.AddHttpClient<RynexGeoProvider>(client => {
                client.BaseAddress = RynexGeoProvider.BaseAddress;
                client.DefaultRequestHeaders.UserAgent.ParseAdd("WithinPrayer/1.0 (contact: info@rynex.nl)");
            });
            builder.Services.AddHttpClient<PhotonGeoProvider>(client => {
                client.BaseAddress = new Uri("https://photon.komoot.io/");
            });
            builder.Services.AddHttpClient<NominatimGeoProvider>(client => {
                client.BaseAddress = new Uri("https://nominatim.openstreetmap.org/");
                client.DefaultRequestHeaders.UserAgent.ParseAdd("WithinPrayer/1.0 (contact: info@rynex.nl)");
            });
            builder.Services.AddSingleton<GeoService>(sp => new GeoService(
                // In order of preference: our own catalogue, then the public services if it is down or gone.
                new IGeoProvider[] {
                    sp.GetRequiredService<RynexGeoProvider>(),
                    sp.GetRequiredService<PhotonGeoProvider>(),
                    sp.GetRequiredService<NominatimGeoProvider>()
                },
                Path.Combine(AutomationRuntime.DataRoot, "geo_cache.json")
            ));
            builder.Services.AddSingleton<IGeoLookupService>(sp => sp.GetRequiredService<GeoService>());
            builder.Services.AddSingleton<ILocationProvider, LocationProvider>();
            builder.Services.AddHttpClient<IIpLocationService, IpLocationService>(client => {
                client.BaseAddress = new Uri("https://ipapi.co/");
                client.DefaultRequestHeaders.UserAgent.ParseAdd("WithinPrayer/1.0 (contact: info@rynex.nl)");
            });
            builder.Services.AddSingleton<INetworkPrivacyService, NetworkPrivacyService>();
            builder.Services.AddSingleton<IWindowsBackgroundModeService, WindowsBackgroundModeService>();
            builder.Services.AddSingleton<IWindowsWidgetStartupRegistration, WindowsWidgetStartupRegistration>();
            builder.Services.AddSingleton<IAppLogger, AppLogger>();
            builder.Services.AddSingleton<IMauiWebberLogger, MauiWebberAppLogger>();
            builder.Services.AddSingleton<AdhanPlaybackService>();
            builder.Services.AddSingleton<IAdhanPlaybackService>(sp => sp.GetRequiredService<AdhanPlaybackService>());
#if WINDOWS
            builder.Services.AddSingleton<IWindowsNotificationQueueService, WindowsNotificationQueueService>();
#else
            builder.Services.AddSingleton<IWindowsNotificationQueueService, NullWindowsNotificationQueueService>();
#endif
            builder.Services.AddSingleton<PrayerSchedulePlanner>();
            builder.Services.AddSingleton<AndroidAlarmCapabilityService>();
            builder.Services.AddSingleton<ILocalNotificationScheduler>(sp => AutomationRuntime.IsEnabled
                ? new AutomationNotificationScheduler()
                : new LocalNotificationScheduler(
                    sp.GetRequiredService<PrayerSchedulePlanner>(),
                    sp.GetRequiredService<IAppLogger>(),
                    sp.GetRequiredService<AndroidAlarmCapabilityService>(),
                    sp.GetRequiredService<IWindowsNotificationQueueService>()));
            builder.Services.AddSingleton(_ => new PrayerTimesCache(AutomationRuntime.DataRoot));
            builder.Services.AddSingleton<WebPrayerMonthFactory>();
            builder.Services.AddSingleton<IPrayerTimesClient, SharedCorePrayerTimesClient>();
            builder.Services.AddSingleton<PrayerTimesService>();
            builder.Services.AddSingleton<PrayerDataService>();
            builder.Services.AddSingleton<NotificationBootstrapper>();
            builder.Services.AddSingleton<INotificationBootstrapper>(sp => sp.GetRequiredService<NotificationBootstrapper>());
            builder.Services.AddSingleton(new MauiWebberOptions {
                AppId = AutomationRuntime.IsEnabled ? "prayadfree-update-tests" : "prayadfree-app",
                EmbeddedRoot = "web",
                RemoteBaseUrl = new Uri("https://pray.rynex.nl/"),
                ManifestUrl = new Uri("https://pray.rynex.nl/webber-manifest.json"),
                StorageFolderName = "MauiWebber",
                StartupFile = "index.html",
                UpdatePolicy = MauiWebberUpdatePolicy.LocalFirst,
                RollbackEnabled = true,
                UpdateCheckTimeout = TimeSpan.FromMinutes(3),
                IntegrityMode = MauiWebberIntegrityMode.OptionalHash,
                AppendJsLog = BridgeTracingEnabled(),
                RequiredContractVersion = WebContractExporter.SchemaVersion,
                AppInstallStamp = AppInstallStamp
            });
            builder.Services.AddSingleton(sp => new MauiWebberUpdater(
                sp.GetRequiredService<MauiWebberOptions>(),
                CreateMauiWebberHttpClient(),
                sp.GetRequiredService<IMauiWebberLogger>()));
            builder.Services.AddTransient<TodayWebRpcHandler>();
            builder.Services.AddTransient<NativeAppBackend>();
            builder.Services.AddTransient<WebAppRpcHandler>();

            builder.Services.AddSingleton<TodayApplicationService>();
            builder.Services.AddSingleton<ITodayProjectionSource>(sp => sp.GetRequiredService<TodayApplicationService>());
            builder.Services.AddSingleton<IWindowsWidgetProjectionPublisher, WindowsWidgetProjectionPublisher>();

            builder.Services.AddTransient<TodayWebPage>();
#if WINDOWS && PRAY_WIDGETS
            builder.Services.AddTransient<WidgetCompanionPage>();
#endif
            builder.Services.AddTransient<AppShell>();

            builder.Services.AddSingleton<AppPermissionCenterService>();
            builder.Services.AddSingleton<IAppPermissionCenterService>(sp => sp.GetRequiredService<AppPermissionCenterService>());
            builder.Services.AddSingleton<IStartupNavigationService, StartupNavigationService>();

            StartupTiming.Mark("Services registered");
            var mauiApp = builder.Build();
            StartupTiming.Mark("MauiApp built");
            // Here rather than in App: Android may start the process only for a notification button.
            LocalNotificationCenter.Current.NotificationActionTapped += QadaReminderActions.OnActionTapped;
            return mauiApp;
        }

        // Changes on every install or update of the app itself, even when the version number stays the same.
        private static string AppInstallStamp() {
            try {
#if ANDROID
                var context = Android.App.Application.Context;
                var info = context.PackageManager!.GetPackageInfo(context.PackageName!, 0)!;
                return $"{info.VersionName}|{info.LastUpdateTime}";
#else
                var path = Environment.ProcessPath;
                var written = string.IsNullOrEmpty(path) ? "" : File.GetLastWriteTimeUtc(path).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return $"{AppInfo.Current.VersionString}|{AppInfo.Current.BuildString}|{written}";
#endif
            } catch (Exception) {
                return "";
            }
        }

        private static HttpClient CreateMauiWebberHttpClient() {
#if DEBUG
            return new HttpClient(new HttpClientHandler {
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            });
#else
            return new HttpClient();
#endif
        }

        private static string ResolveStopActionTitle() {
            return LocalizationManager.Translate("Stop");
        }

        private static string ResolveSnooze10ActionTitle() {
            return string.Format(LocalizationManager.Translate("SnoozeDelayLabel"), 10);
        }

        private static string ResolveCustomSnoozeActionTitle() {
            return LocalizationManager.Translate("SnoozePageTitle");
        }

#if ANDROID
        private static void ApplyAndroidInputSurface(Android.Views.View view) {
            view.Background = BuildAndroidInputDrawable(view.Context);
            var density = view.Context?.Resources?.DisplayMetrics?.Density ?? 1f;
            var horizontal = (int)(12 * density);
            var vertical = (int)(10 * density);
            view.SetPadding(horizontal, vertical, horizontal, vertical);
        }

        private static Android.Graphics.Drawables.GradientDrawable BuildAndroidInputDrawable(Android.Content.Context? context) {
            var density = context?.Resources?.DisplayMetrics?.Density ?? 1f;
            var fill = ResolveAndroidThemeColor("InputFill", "InputFillDark", "#ECF4F0");
            var stroke = ResolveAndroidThemeColor("InputStroke", "InputStrokeDark", "#BAD4C9");

            var drawable = new Android.Graphics.Drawables.GradientDrawable();
            drawable.SetShape(Android.Graphics.Drawables.ShapeType.Rectangle);
            drawable.SetColor(fill);
            drawable.SetCornerRadius(14f * density);
            drawable.SetStroke(Math.Max(1, (int)Math.Round(density)), stroke);
            return drawable;
        }

        private static void ApplyAndroidSwitchSurface(AndroidX.AppCompat.Widget.SwitchCompat switchCompat) {
            var trackStates = new[] {
                new[] { Android.Resource.Attribute.StateEnabled, Android.Resource.Attribute.StateChecked },
                new[] { Android.Resource.Attribute.StateEnabled, -Android.Resource.Attribute.StateChecked },
                new[] { -Android.Resource.Attribute.StateEnabled, Android.Resource.Attribute.StateChecked },
                new[] { -Android.Resource.Attribute.StateEnabled, -Android.Resource.Attribute.StateChecked }
            };
            var trackColors = new[] {
                ResolveAndroidThemeColor("SwitchTrackOn", "SwitchTrackOnDark", "#7BC9B7"),
                ResolveAndroidThemeColor("SwitchTrackOff", "SwitchTrackOffDark", "#54606C"),
                ResolveAndroidThemeColor("PrimaryDisabled", "PrimaryDisabledDark", "#6A5032"),
                ResolveAndroidThemeColor("InputFillDisabled", "InputFillDisabledDark", "#18222C")
            };
            var thumbColors = new[] {
                ResolveAndroidThemeColor("SwitchThumbOn", "SwitchThumbOnDark", "#FFFFFF"),
                ResolveAndroidThemeColor("SwitchThumbOff", "SwitchThumbOffDark", "#FFFFFF"),
                ResolveAndroidThemeColor("PrimaryDisabledForeground", "PrimaryDisabledForegroundDark", "#FFFFFF"),
                ResolveAndroidThemeColor("InputForegroundDisabled", "InputForegroundDisabledDark", "#FFFFFF")
            };
            switchCompat.TrackTintList = new Android.Content.Res.ColorStateList( trackStates , Array.ConvertAll( trackColors , color => color.ToArgb() ) );

            switchCompat.ThumbTintList = new Android.Content.Res.ColorStateList( trackStates , Array.ConvertAll( thumbColors , color => color.ToArgb() ) );
            //switchCompat.TrackTintList = new Android.Content.Res.ColorStateList(trackStates, trackColors);
            //switchCompat.ThumbTintList = new Android.Content.Res.ColorStateList(trackStates, thumbColors);
        }

        private static Android.Graphics.Color ResolveAndroidThemeColor(string lightKey, string darkKey, string fallbackHex) {
            var resource = Application.Current?.Resources;
            var key = IsDarkThemeActive() ? darkKey : lightKey;

            if (resource != null && resource.TryGetValue(key, out var value)) {
                if (value is Microsoft.Maui.Graphics.Color mauiColor) {
                    return Android.Graphics.Color.Argb(
                        (int)Math.Round(mauiColor.Alpha * 255),
                        (int)Math.Round(mauiColor.Red * 255),
                        (int)Math.Round(mauiColor.Green * 255),
                        (int)Math.Round(mauiColor.Blue * 255));
                }

                if (value is SolidColorBrush brush) {
                    var brushColor = brush.Color;
                    return Android.Graphics.Color.Argb(
                        (int)Math.Round(brushColor.Alpha * 255),
                        (int)Math.Round(brushColor.Red * 255),
                        (int)Math.Round(brushColor.Green * 255),
                        (int)Math.Round(brushColor.Blue * 255));
                }
            }

            return Android.Graphics.Color.ParseColor(fallbackHex);
        }

        private static bool IsDarkThemeActive() {
            var appTheme = Application.Current?.UserAppTheme ?? AppTheme.Unspecified;
            if (appTheme == AppTheme.Unspecified) {
                appTheme = Application.Current?.RequestedTheme ?? AppTheme.Unspecified;
            }

            return appTheme != AppTheme.Light;
        }
#endif
    }
}
