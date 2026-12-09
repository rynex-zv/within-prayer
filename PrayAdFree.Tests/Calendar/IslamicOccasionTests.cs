using System.Globalization;
using PrayAdFree.Core.Models;
using PrayAdFree.Core.Services;

namespace PrayAdFree.Tests.Calendar;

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
}
