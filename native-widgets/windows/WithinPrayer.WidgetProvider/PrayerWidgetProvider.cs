using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Windows.Widgets;
using Microsoft.Windows.Widgets.Providers;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using WithinPrayer.Services;

namespace WithinPrayer.WidgetProvider;

/// <summary>
/// Windows 11 Widgets Board provider. Each Board widget shows one widget profile (a built-in Home card or one the
/// user made in Settings → Widgets), chosen with the Board's "Customize". Cards are built here from the app's own
/// settings, so the Board stays right while the app is closed; a timer redraws active widgets each minute and when
/// the user changes a widget in the app.
/// </summary>
internal sealed class PrayerWidgetProvider : IWidgetProvider, IWidgetProvider2 {
    private static readonly ConcurrentDictionary<string, WidgetContext> Active = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string> Instances = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string> LastCard = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, bool> Customizing = new(StringComparer.Ordinal);
    internal static ManualResetEvent ExitEvent { get; } = new(false);
    private static readonly string SharedRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PrayAdFree");
    private readonly WidgetProfileService _profiles = new(new JsonFileWidgetProfileRepository(Path.Combine(SharedRoot, "widget_profiles.json")));
    private readonly SettingsService _settings = new(new FileSettingsStore(Path.Combine(SharedRoot, "app_settings.json")));
    private readonly WindowsBoardCardRenderer _renderer = new();
    private readonly WebPrayerMonthFactory _months = new();
    private readonly WidgetProjectionFactory _projections = new();
    private readonly Lock _gate = new();
    private readonly Timer _timer;

    public PrayerWidgetProvider() {
        try {
            foreach (var info in WidgetManager.GetDefault().GetWidgetInfos()) {
                Instances[info.WidgetContext.Id] = info.WidgetContext.DefinitionId;
                if (info.WidgetContext.IsActive) Active[info.WidgetContext.Id] = info.WidgetContext;
            }
        } catch (Exception exception) {
            Log("hydrate", "", "", exception, 0);
        }
        // Prayer changes, countdown minutes and edits made in the app: redraw what changed.
        _timer = new Timer(_ => RefreshActive(), null, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20));
    }

    public void CreateWidget(WidgetContext widgetContext) {
        Instances[widgetContext.Id] = widgetContext.DefinitionId;
        Active[widgetContext.Id] = widgetContext;
        EnsureAssignment(widgetContext);
        Update(widgetContext, force: true);
    }

    public void DeleteWidget(string widgetId, string customState) {
        Instances.TryRemove(widgetId, out _);
        Active.TryRemove(widgetId, out _);
        LastCard.TryRemove(widgetId, out _);
        Customizing.TryRemove(widgetId, out _);
        try {
            _profiles.RefreshFromStorage();
            _profiles.Unassign(widgetId);
        } catch (Exception exception) {
            Log("delete", widgetId, "", exception, 0);
        }
        if (Instances.IsEmpty) ExitEvent.Set();
    }

    public void Activate(WidgetContext widgetContext) {
        Active[widgetContext.Id] = widgetContext;
        Update(widgetContext, force: true);
    }

    public void Deactivate(string widgetId) => Active.TryRemove(widgetId, out _);

    public void OnWidgetContextChanged(WidgetContextChangedArgs contextChangedArgs) {
        var context = contextChangedArgs.WidgetContext;
        if (Active.ContainsKey(context.Id)) Active[context.Id] = context;
        EnsureAssignment(context);
        Update(context, force: true);
    }

    public void OnCustomizationRequested(WidgetCustomizationRequestedArgs customizationRequestedArgs) {
        var context = customizationRequestedArgs.WidgetContext;
        Customizing[context.Id] = true;
        try {
            var document = _profiles.RefreshFromStorage();
            var language = Language(_settings.Load());
            var current = ProfileFor(document, context.Id);
            var selected = current.Id;
            OpenAppSettings(current.IsBuiltIn ? "/settings/widgets" : $"/settings/widgets?step=edit&id={Uri.EscapeDataString(current.Id)}");
            WidgetManager.GetDefault().UpdateWidget(new WidgetUpdateRequestOptions(context.Id) {
                Template = _renderer.RenderChooser(document.Profiles, selected, language, WebCatalog.IsRtl(language)),
                Data = "{}"
            });
        } catch (Exception exception) {
            Log("customize", context.Id, "", exception, 0);
        }
    }

    public void OnActionInvoked(WidgetActionInvokedArgs actionInvokedArgs) {
        var context = actionInvokedArgs.WidgetContext;
        try {
            switch (actionInvokedArgs.Verb) {
                case WindowsBoardCardRenderer.VerbChoose: {
                    var profileId = ReadInput(actionInvokedArgs.Data, "profile");
                    _profiles.RefreshFromStorage();
                    if (!string.IsNullOrEmpty(profileId) && _profiles.Snapshot().Profiles.Any(item => item.Id == profileId)) {
                        Assign(context, profileId);
                    }
                    Customizing.TryRemove(context.Id, out _);
                    break;
                }
                case WindowsBoardCardRenderer.VerbTasbihIncrement:
                    using (var empty = JsonDocument.Parse("{}")) {
                        new TasbihService(_settings).Execute("tasbih.increment", empty.RootElement.Clone(), Language(_settings.Load()));
                    }
                    break;
                case WindowsBoardCardRenderer.VerbQadaPrayNext: {
                    var settings = _settings.Load();
                    var language = Language(settings);
                    var prayer = QadaService.Widget(settings.Qada, LocationClock.Now(settings, DateTime.UtcNow), language).NextPrayerId;
                    if (!string.IsNullOrEmpty(prayer)) {
                        using var payload = JsonDocument.Parse($"{{\"counts\":{{\"{prayer}\":1}}}}");
                        new QadaService(_settings).Execute("qada.pray", payload.RootElement.Clone(), language);
                    }
                    break;
                }
                case WindowsBoardCardRenderer.VerbQadaPray: {
                    var prayer = ReadInput(actionInvokedArgs.Data, "prayer");
                    if (prayer is { Length: > 0 } && prayer.All(char.IsAsciiLetterLower)) {
                        using var payload = JsonDocument.Parse($"{{\"counts\":{{\"{prayer}\":1}}}}");
                        new QadaService(_settings).Execute("qada.pray", payload.RootElement.Clone(), Language(_settings.Load()));
                    }
                    break;
                }
                case WindowsBoardCardRenderer.VerbQadaFullDay:
                    using (var payload = JsonDocument.Parse("{\"times\":1}")) {
                        new QadaService(_settings).Execute("qada.prayFullDay", payload.RootElement.Clone(), Language(_settings.Load()));
                    }
                    break;
                default:
                    Log("unsupported-action", context.Id, actionInvokedArgs.Verb, null, 0);
                    break;
            }
            FileSettingsStore.FlushAll();
        } catch (Exception exception) {
            Log("action", context.Id, actionInvokedArgs.Verb, exception, 0);
        }
        Update(context, force: true);
    }

    /// <summary>Opens the app at its widget settings (starts it if needed; a running app takes the request itself).</summary>
    private static void OpenAppSettings(string route) {
        try {
            WindowsOpenRequest.Write(SharedRoot, route);
            if (Process.GetProcessesByName("WithinPrayer").Length > 0) return;
            var family = global::Windows.ApplicationModel.Package.Current.Id.FamilyName;
            Process.Start(new ProcessStartInfo("explorer.exe", $@"shell:AppsFolder\{family}!App") { UseShellExecute = true });
        } catch (Exception exception) {
            Log("open-app", "", route, exception, 0);
        }
    }

    private void RefreshActive() {
        foreach (var context in Active.Values) Update(context, force: false);
    }

    private void Update(WidgetContext context, bool force) {
        if (Customizing.ContainsKey(context.Id)) return;
        var started = Stopwatch.GetTimestamp();
        var family = ToFamily(context.Size);
        var profileId = "";
        try {
            string card;
            long revision;
            lock (_gate) {
                var document = _profiles.RefreshFromStorage();
                var profile = ProfileFor(document, context.Id);
                profileId = profile.Id;
                revision = profile.Revision;
                card = _renderer.Render(profile, Projection(profile), family, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }
            if (!force && LastCard.TryGetValue(context.Id, out var previous) && previous == card) return;
            LastCard[context.Id] = card;
            WidgetManager.GetDefault().UpdateWidget(new WidgetUpdateRequestOptions(context.Id) {
                Template = card,
                Data = "{}",
                CustomState = $"{profileId}:{revision}:{family}"
            });
            Log("render", context.Id, profileId, null, Stopwatch.GetElapsedTime(started).TotalMilliseconds, family, revision);
        } catch (Exception exception) {
            Log("render", context.Id, profileId, exception, Stopwatch.GetElapsedTime(started).TotalMilliseconds, family);
        }
    }

    /// <summary>The card's data, read fresh from the app's settings (same projection as the app and Android).</summary>
    private WidgetProjection Projection(WidgetProfile profile) {
        var settings = _settings.Load();
        var language = Language(settings);
        var now = LocationClock.Now(settings, DateTime.UtcNow);
        if (profile.Template == WidgetTemplateKind.Qada) {
            var view = QadaService.Widget(settings.Qada, now, language);
            return new WidgetProjection {
                GeneratedAtUnixMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Language = language,
                IsRtl = WebCatalog.IsRtl(language),
                QadaToday = view.Today,
                QadaTodayLabel = view.TodayLabel,
                QadaRemaining = view.Remaining,
                QadaRows = view.Rows,
                QadaNextPrayerId = view.NextPrayerId,
                QadaNextPrayerName = view.NextPrayerName
            };
        }
        return WidgetRpcService.BuildProjection(settings, now, language, _months, _projections);
    }

    private static string Language(AppSettings settings) =>
        AppShellService.ResolveLanguage(settings.Language, System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName);

    private static WidgetProfile ProfileFor(WidgetProfileDocument document, string instanceId) {
        var profileId = document.Assignments.FirstOrDefault(item => item.InstanceId == instanceId)?.ProfileId ?? "default-next-prayer";
        return document.Profiles.FirstOrDefault(item => item.Id == profileId)
            ?? document.Profiles.First(item => item.Template == WidgetTemplateKind.NextPrayer && item.IsBuiltIn);
    }

    /// <summary>Each Board entry starts as its Home card; "My widget" starts as your newest own widget.</summary>
    private static string StartingProfile(WidgetProfileDocument document, string definitionId) => definitionId switch {
        "WithinPrayer_Times" => "default-daily-prayer",
        "WithinPrayer_Date" => "default-date-and-prayer",
        "WithinPrayer_Fasting" => "default-fasting",
        "WithinPrayer_Tasbih" => "default-tasbih",
        "WithinPrayer_Qibla" => "default-qibla-bearing",
        "WithinPrayer_Qada" => "default-qada",
        "WithinPrayer_QadaTap" => "default-qada-tap",
        "WithinPrayer_QadaRemaining" => "default-qada-remaining",
        "WithinPrayer_QadaByPrayer" => "default-qada-by-prayer",
        "WithinPrayer_QadaPlan" => "default-qada-plan",
        "WithinPrayer_QadaActivity" => "default-qada-activity",
        "WithinPrayer_Ruler" => "default-ruler",
        "WithinPrayer_SunPath" => "default-sun-path",
        "WithinPrayer_Calendar" => "default-calendar-month",
        "WithinPrayer_Moon" => "default-moon-phase",
        "WithinPrayer_Widget" => document.Profiles.LastOrDefault(item => !item.IsBuiltIn)?.Id ?? "default-next-prayer",
        _ => "default-next-prayer"
    };

    private static string? ReadInput(string data, string name) {
        if (string.IsNullOrWhiteSpace(data)) return null;
        using var json = JsonDocument.Parse(data);
        return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private void EnsureAssignment(WidgetContext context) {
        try {
            var document = _profiles.RefreshFromStorage();
            var existing = document.Assignments.FirstOrDefault(item => item.InstanceId == context.Id);
            Assign(context, existing?.ProfileId ?? StartingProfile(document, context.DefinitionId));
        } catch (Exception exception) {
            Log("assignment", context.Id, "", exception, 0, ToFamily(context.Size));
        }
    }

    private void Assign(WidgetContext context, string profileId) {
        var family = ToFamily(context.Size);
        _profiles.Assign(new WidgetInstanceAssignment {
            InstanceId = context.Id,
            ProfileId = profileId,
            Platform = WidgetPlatform.WindowsSystem,
            Surface = WidgetSurface.Board,
            Family = family,
            MinWidthDp = family == WidgetFamily.Small ? 160 : family == WidgetFamily.Medium ? 320 : 480,
            MaxWidthDp = family == WidgetFamily.Small ? 160 : family == WidgetFamily.Medium ? 320 : 480,
            MinHeightDp = family == WidgetFamily.Large ? 320 : 160,
            MaxHeightDp = family == WidgetFamily.Large ? 320 : 160
        });
    }

    private static WidgetFamily ToFamily(WidgetSize size) => size switch {
        WidgetSize.Small => WidgetFamily.Small,
        WidgetSize.Large => WidgetFamily.Large,
        _ => WidgetFamily.Medium
    };

    private static void Log(string operation, string instanceId, string profileId, Exception? exception, double elapsedMs, WidgetFamily family = WidgetFamily.Medium, long revision = 0) {
        try {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrayAdFree", "logs");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, "windows-widgets.log"),
                $"{DateTimeOffset.UtcNow:O}\tplatform=windows11\toperation={operation}\tinstance={instanceId}\tprofile={profileId}\tfamily={family}\trevision={revision}\trenderMs={elapsedMs:F2}\terror={exception?.GetType().Name}:{exception?.Message}{Environment.NewLine}");
        } catch {
        }
    }
}
