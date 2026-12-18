using System.Globalization;

namespace OcarinaNotes;

public sealed record EarnedMedal(DateTime Time, string Counter, int Threshold);

public sealed record MedalBook(IReadOnlyList<EarnedMedal> Dated, IReadOnlyList<EarnedMedal> Earned);

public static class PlayFigures
{
    const string Playtime = "playtime_total";

    public static IReadOnlyList<EarnedMedal> Written(IReadOnlyList<RecordEntry> entries)
    {
        var medals = new List<EarnedMedal>();
        foreach (var entry in entries)
            if (entry.Kind == EntryKind.Milestone && TodaysRecord.Milestone(entry.Target) is { } milestone
                && int.TryParse(milestone.Threshold, NumberStyles.None, CultureInfo.InvariantCulture, out var threshold))
                medals.Add(new EarnedMedal(entry.Time, milestone.Counter, threshold));
        medals.Sort((a, b) => a.Time.CompareTo(b.Time));
        return medals;
    }

    public static MedalBook Medals(IReadOnlyList<TotalsReading> log, IReadOnlyList<EarnedMedal> written)
    {
        var earned = new Dictionary<(string Counter, int Rung), EarnedMedal>();
        var heard = new Dictionary<(string Counter, int Rung), DateTime>();
        foreach (var medal in written)
            heard.TryAdd((medal.Counter, medal.Threshold), medal.Time);
        var first = log.Count > 0 ? log[0].Parent?.Saved ?? log[0].Saved : DateTime.MaxValue;
        var last = log.Count > 0 ? log[^1].Saved : DateTime.MinValue;
        foreach (var medal in written)
            if (medal.Time < first)
                earned.TryAdd((medal.Counter, medal.Threshold), medal);
        if (log.Count > 0 && log[0].Parent is { } origin)
            Pass(earned, heard, origin, false);
        for (var i = 0; i < log.Count; i++)
            Pass(earned, heard, log[i], i > 0 || log[i].Parent is not null);
        foreach (var medal in written)
            if (medal.Time > last)
                earned.TryAdd((medal.Counter, medal.Threshold), medal);
        var all = earned.Values.ToList();
        return new MedalBook(all.Where(m => m.Time != default).OrderBy(m => m.Time).ToList(), all);
    }

    static void Pass(Dictionary<(string, int), EarnedMedal> earned, Dictionary<(string, int), DateTime> heard, TotalsReading reading, bool dated)
    {
        foreach (var counter in PlayTotals.All)
        {
            if (!reading.Values.TryGetValue(counter.Id, out var total))
                continue;
            foreach (var rung in counter.Ladder)
            {
                if ((long)rung * counter.Factor > total)
                    break;
                var key = (counter.Id, rung);
                if (earned.ContainsKey(key))
                    continue;
                var time = !dated ? default : heard.TryGetValue(key, out var at) && at <= reading.Saved ? at : reading.Saved;
                earned[key] = new EarnedMedal(time, counter.Id, rung);
            }
        }
    }

    public static IReadOnlyList<EarnedMedal> Reached(MedalBook book, TotalsReading? loaded, IReadOnlyList<EarnedMedal> written, DateTime? loadedAt)
    {
        if (loaded is null)
            return book.Earned;
        var known = book.Earned.ToDictionary(m => (m.Counter, m.Threshold));
        var reached = new Dictionary<(string Counter, int Rung), EarnedMedal>();
        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var counter in PlayTotals.All)
        {
            if (!loaded.Values.TryGetValue(counter.Id, out var total))
                continue;
            values[counter.Id] = total;
            foreach (var rung in counter.Ladder)
            {
                if ((long)rung * counter.Factor > total)
                    break;
                reached[(counter.Id, rung)] = known.TryGetValue((counter.Id, rung), out var medal) ? medal : new EarnedMedal(default, counter.Id, rung);
            }
        }
        var from = BridgeFrom(loaded.Saved, loadedAt);
        foreach (var medal in written)
            if (medal.Time > from)
                reached.TryAdd((medal.Counter, medal.Threshold), medal);
        return reached.Values.ToList();
    }

    public static double Played(IReadOnlyList<TotalsReading> log, IReadOnlyDictionary<DateTime, TimeSpan> days, IReadOnlyList<PlaySession> sessions, DateTime start, DateTime end, DateTime? loadedAt)
    {
        if (log.Count == 0)
            return Clock(days, sessions, start, end);
        var first = log[0].Parent?.Saved ?? log[0].Saved;
        return Clock(days, sessions, start, Min(end, first))
            + SaveTotals.Increase(log, Playtime, start, end)
            + Clock(days, sessions, Max(start, BridgeFrom(log[^1].Saved, loadedAt)), end);
    }

    public static double PlayedAll(TotalsReading? loaded, IReadOnlyList<TotalsReading> log, IReadOnlyDictionary<DateTime, TimeSpan> days, IReadOnlyList<PlaySession> sessions, DateTime? loadedAt)
    {
        if (loaded is null || !loaded.Values.TryGetValue(Playtime, out var total))
            return Played(log, days, sessions, DateTime.MinValue, DateTime.MaxValue, loadedAt);
        return total + Clock(days, sessions, BridgeFrom(loaded.Saved, loadedAt), DateTime.MaxValue);
    }

    static DateTime BridgeFrom(DateTime saved, DateTime? loadedAt) => loadedAt is { } at && at > saved ? at : saved;

    static double Clock(IReadOnlyDictionary<DateTime, TimeSpan> days, IReadOnlyList<PlaySession> sessions, DateTime start, DateTime end)
    {
        if (start >= end)
            return 0;
        double total = 0;
        foreach (var (day, played) in days)
        {
            var next = day.AddDays(1);
            if (next <= start || day >= end)
                continue;
            if (start <= day && next <= end)
            {
                total += played.TotalSeconds;
                continue;
            }
            var inDay = Overlap(sessions, day, next);
            if (inDay > 0)
                total += played.TotalSeconds * Overlap(sessions, Max(start, day), Min(end, next)) / inDay;
        }
        return total;
    }

    static double Overlap(IReadOnlyList<PlaySession> sessions, DateTime start, DateTime end)
    {
        double sum = 0;
        foreach (var session in sessions)
        {
            if (session.End <= start || session.Start >= end)
                continue;
            var span = (session.End - session.Start).TotalSeconds;
            if (span <= 0)
            {
                sum += session.Seconds;
                continue;
            }
            var from = Max(session.Start, start);
            var to = Min(session.End, end);
            sum += session.Seconds * (to - from).TotalSeconds / span;
        }
        return sum;
    }

    static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;

    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
}
