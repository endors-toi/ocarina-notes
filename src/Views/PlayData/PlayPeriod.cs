using System.Globalization;

namespace OcarinaNotes;

public enum PeriodKind
{
    All,
    Month,
    Week
}

public sealed record PlayPeriod(PeriodKind Kind, DateTime Start, DateTime End)
{
    public static PlayPeriod AllTime() => new(PeriodKind.All, DateTime.MinValue, DateTime.Today.AddDays(1));

    public static PlayPeriod Of(PeriodKind kind, DateTime day) => kind switch
    {
        PeriodKind.Month => new(kind, new DateTime(day.Year, day.Month, 1), new DateTime(day.Year, day.Month, 1).AddMonths(1)),
        PeriodKind.Week => new(kind, WeekStart(day), WeekStart(day).AddDays(7)),
        _ => AllTime()
    };

    static DateTime WeekStart(DateTime day)
    {
        var first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        return day.Date.AddDays(-(((int)day.DayOfWeek - (int)first + 7) % 7));
    }

    public PlayPeriod? Previous() => Kind == PeriodKind.All ? null : Of(Kind, Start.AddDays(-1));

    public PlayPeriod? Next() => Kind == PeriodKind.All ? null : Of(Kind, End);

    public bool Contains(DateTime time) => time >= Start && time < End;

    public string Label => Kind switch
    {
        PeriodKind.Month => When.Month(Start),
        PeriodKind.Week => $"Week of {Start.ToString(Start.Year == DateTime.Today.Year ? "d MMMM" : "d MMMM yyyy", CultureInfo.CurrentCulture)}",
        _ => "All time"
    };
}
