using System.Globalization;
using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Calendar;

public sealed class IslamicOccasionTests {
    private readonly IslamicOccasionCatalog _catalog = new();
    private static readonly UmAlQuraCalendar Hijri = new();

    private static DateOnly Date(int year, int month, int day) => DateOnly.FromDateTime(Hijri.ToDateTime(year, month, day, 0, 0, 0, 0));

    private IEnumerable<string> Ids(OccasionTradition tradition, DateOnly date) => _catalog.On(tradition, date).Select(o => o.Id);

    [Fact]
    public void ANightIsShownOnTheEveningBeforeItsDate() {
        var qadr = Date(1447, 9, 27);
        Assert.Contains("qadr_27", Ids(OccasionTradition.Sunni, qadr.AddDays(-1)));
        Assert.DoesNotContain("qadr_27", Ids(OccasionTradition.Sunni, qadr));
    }

    [Fact]
    public void EachTraditionHasItsOwnDaysAndSharesTheEids() {
        Assert.Contains("ghadir", Ids(OccasionTradition.Shia, Date(1447, 12, 18)));
        Assert.Empty(Ids(OccasionTradition.Sunni, Date(1447, 12, 18)));
        Assert.Contains("mawlid", Ids(OccasionTradition.Sunni, Date(1448, 3, 12)));
        Assert.Contains("mawlid", Ids(OccasionTradition.Shia, Date(1448, 3, 17)));
        foreach (var tradition in Enum.GetValues<OccasionTradition>()) {
            Assert.Contains("eid_fitr", Ids(tradition, Date(1447, 10, 1)));
            Assert.Contains("eid_adha", Ids(tradition, Date(1447, 12, 10)));
        }
        Assert.Equal("remembrance", _catalog.On(OccasionTradition.Shia, Date(1448, 1, 10)).Single().Kind);
        Assert.Equal("fast", _catalog.On(OccasionTradition.Sunni, Date(1448, 1, 10)).Single().Kind);
    }

    [Fact]
    public void ADayCanHoldMoreThanOneOccasion() {
        // Shia: the eve of 21 Ramadan is a Night of Power, the 21st itself Imam Ali's martyrdom; the eve of the 23rd too.
        Assert.Equal(["qadr_21"], Ids(OccasionTradition.Shia, Date(1447, 9, 20)));
        Assert.Equal(["ali_martyrdom"], Ids(OccasionTradition.Shia, Date(1447, 9, 21)));
        Assert.Equal(["qadr_23"], Ids(OccasionTradition.Shia, Date(1447, 9, 22)));
        // Sunni: 27 Rajab is the eve of nothing, the 26th the eve of the Isra.
        Assert.Contains("isra_miraj", Ids(OccasionTradition.Sunni, Date(1448, 7, 26)));
    }

    [Fact]
    public void TheDaysOfAshuraLastFromTheFirstToTheTenth() {
        for (var day = 1; day <= 9; day++) {
            var item = _catalog.Days([OccasionTradition.Shia], Date(1448, 1, day)).Single(o => o.Occasion.Id == "ashura_days");
            Assert.Equal(day, item.N);
            Assert.Equal($"Days of Ashura · day {day}", item.Label("en"));
        }
        Assert.Equal(["ashura"], Ids(OccasionTradition.Shia, Date(1448, 1, 10)));
        Assert.Empty(Ids(OccasionTradition.Shia, Date(1448, 1, 11)));
        // The ninth is not called Tasu'a; Sunni keep its fast.
        Assert.Equal("occasion_muharram_9_fast", _catalog.On(OccasionTradition.Sunni, Date(1448, 1, 9)).Single().LabelKey);
    }

    [Fact]
    public void SeveralTraditionsShowEachOnceAndBothOwnDays() {
        var both = new[] { OccasionTradition.Sunni, OccasionTradition.Shia };
        var eid = _catalog.Days(both, Date(1447, 10, 1)).Select(o => o.Occasion.Id).ToArray();
        Assert.Equal(["eid_fitr"], eid);
        Assert.Contains(_catalog.Days(both, Date(1447, 12, 18)), o => o.Occasion.Id == "ghadir");
        Assert.Contains(_catalog.Days(both, Date(1448, 3, 12)), o => o.Occasion.Id == "mawlid");
        Assert.Contains(_catalog.Days(both, Date(1448, 3, 17)), o => o.Occasion.Id == "mawlid");
        // A chosen list wins over the calculation method; none chosen follows it.
        var settings = new AppSettings { Method = CalculationMethod.Jafari };
        Assert.Equal([OccasionTradition.Shia], IslamicOccasionCatalog.TraditionsOf(settings));
        Assert.Equal(both, IslamicOccasionCatalog.TraditionsOf(settings with { Calendar = new CalendarSettings { Traditions = [.. both] } }));
    }

    [Fact]
    public void AlertsComeOnTheDayAndNightsAtMaghrib() {
        PrayerDay Day(DateOnly date) => new() {
            Date = date, TimeZoneId = "UTC", Hijri = new HijriDate(),
            Timings = new PrayerTimings { Maghrib = date.ToDateTime(new TimeOnly(18, 12)) }
        };
        var settings = new AppSettings { Method = CalculationMethod.MuslimWorldLeague };
        Assert.Empty(_catalog.Alerts(settings, Day(Date(1447, 10, 1)), "en"));
        settings = settings with { Calendar = new CalendarSettings { Alerts = OccasionAlertMode.Vibrate } };
        var eid = _catalog.Alerts(settings, Day(Date(1447, 10, 1)), "en").Single();
        Assert.Equal(new TimeOnly(9, 0), TimeOnly.FromDateTime(eid.Time));
        Assert.Equal(OccasionAlertMode.Vibrate, eid.Mode);
        var qadr = _catalog.Alerts(settings, Day(Date(1447, 9, 26)), "en").Single();
        Assert.Equal(new TimeOnly(18, 12), TimeOnly.FromDateTime(qadr.Time));
        // Several days: only the first one notifies.
        var shia = settings with { Calendar = settings.Calendar with { Traditions = [OccasionTradition.Shia] } };
        Assert.Single(_catalog.Alerts(shia, Day(Date(1448, 1, 1)), "en"), a => a.Title.StartsWith("Days of Ashura"));
        Assert.Empty(_catalog.Alerts(shia, Day(Date(1448, 1, 2)), "en"));
    }

    [Fact]
    public void CalendarSettingsArePatchedAndChecked() {
        JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;
        var settings = PrayerAlertSettingsService.Apply("calendar", new AppSettings(), Json("""{"traditions":["shia","sunni"],"main":"gregorian","alerts":"sound"}"""));
        Assert.Equal([OccasionTradition.Shia, OccasionTradition.Sunni], settings.Calendar.Traditions);
        Assert.Equal(MainCalendar.Gregorian, settings.Calendar.Main);
        Assert.Equal(OccasionAlertMode.Sound, settings.Calendar.Alerts);
        settings = PrayerAlertSettingsService.Apply("calendar", settings, Json("""{"traditions":[]}"""));
        Assert.Empty(settings.Calendar.Traditions);
        Assert.True(settings.Calendar.TraditionsChosen);
        Assert.Equal(MainCalendar.Gregorian, settings.Calendar.Main);
        Assert.Throws<ArgumentException>(() => PrayerAlertSettingsService.Apply("calendar", settings, Json("""{"alerts":"loud"}""")));
        Assert.Throws<ArgumentException>(() => PrayerAlertSettingsService.Apply("calendar", settings, Json("""{"traditions":["ismaili"]}""")));
    }

    [Theory]
    [InlineData(CalculationMethod.Jafari, OccasionTradition.Shia)]
    [InlineData(CalculationMethod.Tehran, OccasionTradition.Shia)]
    [InlineData(CalculationMethod.UmmAlQura, OccasionTradition.Sunni)]
    [InlineData(CalculationMethod.MuslimWorldLeague, OccasionTradition.Sunni)]
    public void TheCalculationMethodChoosesTheTradition(CalculationMethod method, OccasionTradition expected) {
        Assert.Equal(expected, IslamicOccasionCatalog.TraditionOf(new AppSettings { Method = method }));
    }

    [Fact]
    public void EveryOccasionHasAKnownKindAndLabel() {
        string[] kinds = ["eid", "night", "fast", "holy", "birth", "remembrance", "event", "season"];
        var root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "Pray.web"))) root = Path.GetDirectoryName(root)!;
        foreach (var language in new[] { "ar", "en", "es", "fr", "id", "tr" }) {
            var labels = File.ReadAllText(Path.Combine(root, "Pray.web", "src", "i18n", $"{language}.json"));
            foreach (var tradition in Enum.GetValues<OccasionTradition>()) {
                foreach (var occasion in _catalog.For(tradition)) {
                    Assert.Contains(occasion.Kind, kinds);
                    Assert.Contains($"\"{occasion.LabelKey}\"", labels);
                    Assert.Contains($"\"occasionKind_{occasion.Kind}\"", labels);
                }
            }
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"calendar\":null}")]
    [InlineData("{\"calendar\":{\"traditions\":null}}")]
    public void Settings_saved_before_calendar_settings_read_as_defaults(string json) {
        var store = new InMemorySettingsStore();
        new SettingsService(store).Save(new AppSettings());
        var saved = System.Text.Json.Nodes.JsonNode.Parse(store.Get("app_settings", ""))!.AsObject();
        saved.Remove("calendar");
        if (json.Length > 0) foreach (var (key, value) in System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject().ToList()) saved[key] = value?.DeepClone();
        store.Set("app_settings", saved.ToJsonString());
        var settings = new SettingsService(store).Load();
        Assert.NotNull(settings.Calendar);
        Assert.NotNull(settings.Calendar.Traditions);
        Assert.Equal(MainCalendar.Hijri, settings.Calendar.Main);
        Assert.Equal(OccasionAlertMode.Off, settings.Calendar.Alerts);
        Assert.NotEmpty(IslamicOccasionCatalog.TraditionsOf(settings));
    }

    [Fact]
    public void Traditions_never_chosen_follow_the_method_both_off_show_the_common_occasions_only() {
        JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;
        var shiaMethod = new AppSettings { Method = CalculationMethod.Jafari };
        Assert.Equal([OccasionTradition.Shia], IslamicOccasionCatalog.TraditionsOf(shiaMethod));

        // Saving the main calendar alone leaves the traditions automatic.
        var settings = PrayerAlertSettingsService.Apply("calendar", shiaMethod, Json("""{"main":"gregorian"}"""));
        Assert.False(settings.Calendar.HasChosenTraditions);
        Assert.Equal([OccasionTradition.Shia], IslamicOccasionCatalog.TraditionsOf(settings));

        // Both off: Ramadan, the two Eids, Arafah and the new year, nothing of either tradition.
        settings = PrayerAlertSettingsService.Apply("calendar", settings, Json("""{"traditions":[]}"""));
        Assert.Empty(IslamicOccasionCatalog.TraditionsOf(settings));
        var common = new IslamicOccasionCatalog().For([]).Select(o => o.Id).OrderBy(id => id).ToArray();
        Assert.Equal(["arafah", "eid_adha", "eid_fitr", "new_year", "ramadan_start"], common);
        var ashura = new DateOnly(2027, 6, 15); // 10 Muharram 1449 (Umm al-Qura)
        Assert.Empty(new IslamicOccasionCatalog().Days(IslamicOccasionCatalog.TraditionsOf(settings), ashura));

        // null: follow the method again.
        settings = PrayerAlertSettingsService.Apply("calendar", settings, Json("""{"traditions":null}"""));
        Assert.False(settings.Calendar.HasChosenTraditions);
        Assert.Equal([OccasionTradition.Shia], IslamicOccasionCatalog.TraditionsOf(settings));
    }
}
