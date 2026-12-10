using System.Globalization;
using System.Text.Json.Serialization;

namespace WithinPrayer.Core.Services;

/// <summary>Calendar geometry shared by browser and native projections, using the prayer engine's Umm al-Qura calendar.</summary>
public static class CalendarPeriodPresenter {
    public sealed record Month([property: JsonPropertyName("number")] int Number, [property: JsonPropertyName("year")] int Year, [property: JsonPropertyName("startDate")] string StartDate, [property: JsonPropertyName("startWeekday")] int StartWeekday, [property: JsonPropertyName("dayCount")] int DayCount);
    public sealed record Period([property: JsonPropertyName("year")] int Year, [property: JsonPropertyName("month")] int Month, [property: JsonPropertyName("startDate")] string StartDate, [property: JsonPropertyName("endDate")] string EndDate,
        [property: JsonPropertyName("previousMonth")] string PreviousMonth, [property: JsonPropertyName("nextMonth")] string NextMonth, [property: JsonPropertyName("previousYear")] string PreviousYear, [property: JsonPropertyName("nextYear")] string NextYear,
        [property: JsonPropertyName("yearStartDate")] string YearStartDate, [property: JsonPropertyName("yearEndDate")] string YearEndDate,
        [property: JsonPropertyName("alternateYearLabel")] string AlternateYearLabel, [property: JsonPropertyName("months")] Month[] Months);

    public static Period Build(DateTime anchor, bool hijri) {
        Calendar calendar = hijri ? new UmAlQuraCalendar() : new GregorianCalendar();
        var year = calendar.GetYear(anchor);
        var month = calendar.GetMonth(anchor);
        var start = calendar.ToDateTime(year, month, 1, 0, 0, 0, 0);
        var yearStart = calendar.ToDateTime(year, 1, 1, 0, 0, 0, 0);
        var months = Enumerable.Range(1, 12).Select(number => {
            var date = calendar.ToDateTime(year, number, 1, 0, 0, 0, 0);
            return new Month(number, year, Iso(date), (int)date.DayOfWeek, calendar.GetDaysInMonth(year, number));
        }).ToArray();
        var yearEnd = calendar.AddYears(yearStart, 1).AddDays(-1);
        Calendar alternate = hijri ? new GregorianCalendar() : new UmAlQuraCalendar();
        var alternateStartYear = alternate.GetYear(yearStart);
        var alternateEndYear = alternate.GetYear(yearEnd);
        var alternateYearLabel = alternateStartYear == alternateEndYear ? $"{alternateStartYear}" : $"{alternateStartYear} – {alternateEndYear}";
        return new Period(year, month, Iso(start), Iso(start.AddDays(calendar.GetDaysInMonth(year, month) - 1)),
            Iso(calendar.AddMonths(start, -1)), Iso(calendar.AddMonths(start, 1)),
            Iso(calendar.AddYears(yearStart, -1)), Iso(calendar.AddYears(yearStart, 1)),
            Iso(yearStart), Iso(yearEnd), alternateYearLabel, months);
    }

    private static string Iso(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
