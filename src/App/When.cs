using System.Globalization;

namespace OcarinaNotes;

public static class When
{
    static CultureInfo Culture => CultureInfo.CurrentCulture;

    static bool ThisYear(DateTime time) => time.Year == DateTime.Today.Year;

    public static string Long(DateTime time) => time.ToString(ThisYear(time) ? "dddd d MMMM" : "dddd d MMMM yyyy", Culture);

    public static string Short(DateTime time) => time.ToString(ThisYear(time) ? "d MMM" : "d MMM yyyy", Culture);

    public static string Month(DateTime time) => time.ToString(ThisYear(time) ? "MMMM" : "MMMM yyyy", Culture);

    public static string ShortMonth(DateTime time) => time.ToString(ThisYear(time) ? "MMM" : "MMM yyyy", Culture);

    public static string Weekday(DateTime time) => time.ToString("ddd d", Culture);

    public static string Dated(DateTime time) => time.ToString("d MMMM yyyy", Culture);

    public static string Time(DateTime time) => time.ToString("HH:mm", Culture);

    public static string Day(DateTime time)
    {
        var day = time.Date;
        var today = DateTime.Today;
        if (day == today)
            return "today";
        if (day == today.AddDays(-1))
            return "yesterday";
        if (day == today.AddDays(1))
            return "tomorrow";
        if (day < today && day > today.AddDays(-7))
            return time.ToString("dddd", Culture);
        return Short(time);
    }

    public static string Relative(DateTime time) => $"{Day(time)} at {Time(time)}";
}
