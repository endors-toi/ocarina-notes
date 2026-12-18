using System.Globalization;

namespace OcarinaNotes;

public enum FigureSource
{
    Save,
    History,
    Progress,
    ProgressLog,
    Milestones
}

public enum BucketUnit
{
    Day,
    Week,
    Month
}

public sealed record ReportSources(
    IReadOnlyList<DayTally> Tallies,
    IReadOnlyDictionary<DateTime, TimeSpan> Days,
    IReadOnlyList<PlaySession> Sessions,
    TotalsReading? Current,
    IReadOnlyList<TotalsReading> TotalsLog,
    ProgressLog? Progress,
    IReadOnlyList<HallChange> RecordChanges,
    KeptRecords? Records,
    IReadOnlyList<EarnedMedal> Medals,
    IReadOnlyList<EarnedMedal> Earned,
    IReadOnlyList<Deposit> Deposits,
    ProgressReading? Reading,
    DateTime? LoadedAt,
    Func<string, DateTime, bool>? FirstWitnessed = null)
{
    const string VisitList = "location";

    public static Func<string, DateTime, bool>? Witnessing(ProgressLog? progress, MapCatalogData? maps)
    {
        if (progress is null || maps is null)
            return null;
        var (time, lists) = progress.Replay().FirstOrDefault();
        if (lists is null || !lists.TryGetValue(VisitList, out var earliest))
            return null;
        var bits = new Dictionary<uint, int>();
        if (SaveLists.All.FirstOrDefault(l => l.Name == VisitList) is { } list)
            for (var i = 0; i < list.Sources.Length; i++)
                if (list.Sources[i] is [{ Kind: SaveBitKind.Flag } source])
                    bits.TryAdd((uint)source.Value, i);
        return (stage, day) => day >= time.Date
            && maps.AreaOf(stage) is { } area
            && bits.TryGetValue(area.Area.VisitFlag, out var bit)
            && bit >> 3 < earliest.Length
            && (earliest[bit >> 3] & (1 << (bit & 7))) == 0;
    }

    public static ReportSources Gather(HistoryNames history, Logger log, PlayClock play, SaveTotals totals, MapSync sync, IReadOnlyList<RecordEntry> entries, MapCatalogData? maps = null)
    {
        var tallies = new List<DayTally>();
        foreach (var day in DailyHistory.Days().Order())
        {
            try
            {
                if (HistoryTally.For(day, history, log) is { } tally)
                    tallies.Add(tally);
            }
            catch (Exception e)
            {
                HistoryWords.Tell(log, $"tally-{day:yyyyMMdd}", $"History: {day:yyyy-MM-dd} could not be counted for My Play Data: {e.GetType().Name}: {e.Message}");
            }
        }
        var readings = totals.Log();
        var written = PlayFigures.Written(entries);
        var medals = PlayFigures.Medals(readings, written);
        var loaded = sync.Game.Totals;
        var loadedAt = sync.Game.LoadedAt;
        var deposits = OcarinaNotes.Deposits.Read();
        return new ReportSources(
            tallies,
            play.Days(),
            play.Sessions(),
            loaded,
            readings,
            sync.Game.ProgressLog,
            sync.Game.RecordsLog.Changes(),
            sync.Game.Records(),
            medals.Dated,
            PlayFigures.Reached(medals, loaded, written, loadedAt),
            deposits,
            GameProgress.Read(sync),
            loadedAt,
            Witnessing(sync.Game.ProgressLog, maps));
    }
}

public enum FigureKind
{
    Game,
    Companion
}

public sealed record ReportFigure(long Value, FigureSource Source)
{
    public FigureKind Kind => Source is FigureSource.Save or FigureSource.Progress ? FigureKind.Game : FigureKind.Companion;
}

public sealed record ReportHeadline(ReportFigure Time, ReportFigure Foes, ReportFigure Deaths, ReportFigure Rupees, ReportFigure Finds, ReportFigure Medals);

public sealed record TimeBucket(DateTime Start, DateTime End, double Seconds, long Foes, long Deaths, long Rupees, long Finds, long Medals,
    IReadOnlyList<DayTally> Held, IReadOnlyList<FindCount> Found, IReadOnlyDictionary<string, long> Counters);

public sealed record TimeReport(
    BucketUnit Unit,
    IReadOnlyList<TimeBucket> Buckets,
    double Total,
    int DaysPlayed,
    double AveragePerDay,
    int Sessions,
    PlaySession? Longest,
    int LongestStreak,
    DateTime? StreakEnd,
    DateTime? BusiestDay,
    double BusiestSeconds,
    IReadOnlyList<double> Weekdays,
    IReadOnlyList<long> Hours,
    bool FindsTotal);

public sealed record CounterReport(PlayCounter Counter, long? Value, IReadOnlyList<EarnedMedal> Medals, int? Highest, int? Next, double? ToGo);

public sealed record Ranked<TKey>(TKey Key, long Count);

public sealed record SpentItem(string? Item, long Count, long Rupees);

public sealed record RupeeReport(long Collected, long Spent, IReadOnlyList<SpentItem> Items, long Deposited)
{
    public long Net => Collected - Spent - Deposited;
}

public sealed record MagicReport(long Kind, long Count, long Amount, double Share);

public sealed record FindsReport(IReadOnlyList<FindCount> Counts, IReadOnlyList<(DateTime Time, double Completion)> Samples, ProgressReading? Current, DateTime? Since);

public sealed record PlayReport(
    PlayPeriod Period,
    bool HasHistory,
    DateTime? FirstReading,
    DateTime? Saved,
    ReportHeadline Headline,
    TimeReport Time,
    IReadOnlyList<CounterReport> Counters,
    IReadOnlyList<Ranked<string>> Bosses,
    IReadOnlyList<Ranked<string>> Foes,
    IReadOnlyList<Ranked<(string Cause, long Reason, long Sub)>> DeathCauses,
    IReadOnlyList<Ranked<string?>> DeathPlaces,
    RupeeReport Rupees,
    IReadOnlyList<Ranked<long>> Items,
    IReadOnlyList<MagicReport> Magic,
    IReadOnlyList<Ranked<string>> Songs,
    IReadOnlyList<Ranked<string>> Places,
    IReadOnlyList<(string Stage, DateTime Day)> FirstEntered,
    FindsReport Finds,
    IReadOnlyList<HallChange> HallChanges,
    IReadOnlyDictionary<string, long>? HallRows,
    IReadOnlyList<EarnedMedal> Medals)
{
    public PlayReport? Previous { get; init; }

    public IReadOnlyList<CounterReport> Ladders { get; init; } = Array.Empty<CounterReport>();

    public ProgressReading? Reading { get; init; }

    const string Defeats = "defeat_total";
    const string DeathTimes = "death_times";
    const string RupeeTotal = "rupee_total";
    const int DayColumns = 62;
    const int WeekColumns = 52;
    static readonly HashSet<string> BossIds = new(HallRecords.Bosses, StringComparer.Ordinal);

    public static PlayReport Build(PlayPeriod period, ReportSources sources, bool compare = false)
    {
        var all = period.Kind == PeriodKind.All;
        var tallies = sources.Tallies.Where(t => period.Contains(t.Day)).ToList();
        var log = sources.TotalsLog;
        var firstReading = log.Count > 0 ? log[0].Saved : (DateTime?)null;
        var covered = all ? sources.Current is not null : SaveTotals.Covers(log, period.Start, period.End);

        long? Save(string counter)
        {
            if (!covered)
                return null;
            if (all)
                return sources.Current!.Values.TryGetValue(counter, out var total) ? total : null;
            return SaveTotals.Increase(log, counter, period.Start, period.End);
        }

        ReportFigure FromSave(string counter, long history) =>
            Save(counter) is { } value ? new ReportFigure(value, FigureSource.Save) : new ReportFigure(history, FigureSource.History);

        var days = sources.Days.Where(d => period.Contains(d.Key)).ToList();
        var gameClock = log.Count > 0 || sources.Current is not null;
        var played = all
            ? PlayFigures.PlayedAll(sources.Current, log, sources.Days, sources.Sessions, sources.LoadedAt)
            : PlayFigures.Played(log, sources.Days, sources.Sessions, period.Start, period.End, sources.LoadedAt);
        var deposits = sources.Deposits.Where(d => period.Contains(d.Time)).ToList();

        var defeated = Sum(tallies.SelectMany(t => t.Defeated).Where(d => d.Key.StartsWith(DayTally.EnemyPrefix, StringComparison.Ordinal)));
        var deaths = tallies.SelectMany(t => t.Deaths).ToList();
        var collected = tallies.Sum(t => t.Collected);


        var finds = FindsOf(period, sources);
        var medals = sources.Medals.Where(m => all || period.Contains(m.Time)).ToList();
        var earned = all ? sources.Earned : medals;
        var headline = new ReportHeadline(
            new ReportFigure((long)played, gameClock ? FigureSource.Save : FigureSource.History),
            FromSave(Defeats, defeated.Sum(d => d.Count)),
            FromSave(DeathTimes, deaths.Sum(d => d.Value)),
            FromSave(RupeeTotal, collected),
            new ReportFigure(all ? sources.Reading?.Categories.Sum(c => c.Done) ?? 0 : finds.Counts.Sum(c => c.Found + c.Late), all ? FigureSource.Progress : FigureSource.ProgressLog),
            new ReportFigure(earned.Count, gameClock ? FigureSource.Save : FigureSource.Milestones));

        var spent = new List<Spend>();
        foreach (var tally in tallies)
            spent.AddRange(Spending.Match(tally.Spends, sources.Deposits.Where(d => d.Time.Date == tally.Day.Date)));
        var rupees = new RupeeReport(
            collected,
            spent.Sum(s => s.Rupees),
            spent.GroupBy(s => s.Item)
                .Select(g => new SpentItem(g.Key, g.Count(), g.Sum(s => s.Rupees)))
                .OrderBy(s => s.Item is null).ThenByDescending(s => s.Rupees).ThenByDescending(s => s.Count)
                .ToList(),
            deposits.Sum(d => d.Amount));

        var magic = tallies.SelectMany(t => t.Magic)
            .GroupBy(m => m.Key)
            .Select(g => (Kind: g.Key, Count: g.Sum(m => m.Value.Count), Amount: g.Sum(m => m.Value.Amount)))
            .ToList();
        var magicTotal = Math.Max(1, magic.Sum(m => m.Amount));

        var firstSeen = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var tally in sources.Tallies.OrderBy(t => t.Day))
            foreach (var (stage, _) in tally.Places)
                firstSeen.TryAdd(stage, tally.Day);

        var report = new PlayReport(
            period,
            tallies.Count > 0,
            firstReading,
            sources.Current?.Saved,
            headline,
            TimeOf(period, sources, days),
            CountersOf(period, earned, Save),
            defeated.Where(d => BossIds.Contains(d.Key)).ToList(),
            defeated.Where(d => !BossIds.Contains(d.Key)).ToList(),
            Sum(deaths.Select(d => new KeyValuePair<(string, long, long), long>((d.Key.Cause, d.Key.Reason, d.Key.Sub), d.Value))),
            Sum(deaths.Select(d => new KeyValuePair<string?, long>(d.Key.Stage, d.Value))),
            rupees,
            Sum(tallies.SelectMany(t => t.ItemsUsed)),
            magic.OrderByDescending(m => m.Amount).ThenByDescending(m => m.Count)
                .Select(m => new MagicReport(m.Kind, m.Count, m.Amount, m.Amount / (double)magicTotal)).ToList(),
            Sum(tallies.SelectMany(t => t.Songs)),
            Sum(tallies.SelectMany(t => t.Places).Select(p => new KeyValuePair<string, long>(p.Stage, p.Entries))),
            firstSeen.Where(f => period.Contains(f.Value) && sources.FirstWitnessed?.Invoke(f.Key, f.Value) == true).OrderBy(f => f.Value).Select(f => (f.Key, f.Value)).ToList(),
            finds,
            sources.RecordChanges.Where(c => all || period.Contains(c.Time)).OrderBy(c => c.Time).ToList(),
            all && sources.Records is { } records ? OcarinaNotes.HallRows.Of(records.Values) : null,
            medals);

        report = report with
        {
            Ladders = CountersOf(PlayPeriod.AllTime(), sources.Earned, id => sources.Current?.Values.TryGetValue(id, out var total) == true ? total : null),
            Reading = sources.Reading
        };
        if (compare && !all && period.Previous() is { } previous)
            report = report with { Previous = Build(previous, sources) };
        return report;
    }

    static List<Ranked<TKey>> Sum<TKey>(IEnumerable<KeyValuePair<TKey, long>> counts) => counts
        .GroupBy(c => c.Key)
        .Select(g => new Ranked<TKey>(g.Key, g.Sum(c => c.Value)))
        .OrderByDescending(r => r.Count)
        .ToList();

    static TimeReport TimeOf(PlayPeriod period, ReportSources sources, List<KeyValuePair<DateTime, TimeSpan>> days)
    {
        var start = period.Start;
        var end = period.End;
        var unit = BucketUnit.Day;
        var all = period.Kind == PeriodKind.All;
        var found = new List<(DateTime Time, long Done)>();
        if (all)
        {
            var known = sources.Days.Keys.Concat(sources.Tallies.Select(t => t.Day.Date)).ToList();
            start = known.Count > 0 ? known.Min() : DateTime.Today;
            if (sources.Progress is { } progress)
                foreach (var (time, lists) in progress.Replay())
                    found.Add((time, GameProgress.Of(time, key => lists.GetValueOrDefault(key)).Categories.Sum(c => c.Done)));
            if (sources.Reading is { } reading)
                found.Add((DateTime.Now, reading.Categories.Sum(c => c.Done)));
            var span = (end - start).TotalDays;
            if (span > WeekColumns * 7)
            {
                unit = BucketUnit.Month;
                start = new DateTime(start.Year, start.Month, 1);
            }
            else if (span > DayColumns)
            {
                unit = BucketUnit.Week;
                start = PlayPeriod.Of(PeriodKind.Week, start).Start;
            }
        }
        var steps = new List<(DateTime Saved, Dictionary<string, long> Up)>();
        for (var i = 0; i < sources.TotalsLog.Count; i++)
        {
            var reading = sources.TotalsLog[i];
            if (reading.Saved < start || reading.Saved >= end || SaveTotals.ParentAt(sources.TotalsLog, i) is not { } parent)
                continue;
            var up = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var (counter, value) in reading.Values)
                if (parent.Values.TryGetValue(counter, out var before) && value > before)
                    up[counter] = value - before;
            steps.Add((reading.Saved, up));
        }
        var buckets = new List<TimeBucket>();
        for (var at = start; at < end;)
        {
            var next = unit switch
            {
                BucketUnit.Month => at.AddMonths(1),
                BucketUnit.Week => at.AddDays(7),
                _ => at.AddDays(1)
            };
            var from = at;
            var held = sources.Tallies.Where(t => t.Day >= from && t.Day < next).ToList();
            var foundIn = sources.Progress?.Finds(from, next) ?? Array.Empty<FindCount>();
            var counters = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var (_, up) in steps.Where(s => s.Saved >= from && s.Saved < next))
                foreach (var (counter, value) in up)
                    counters[counter] = counters.GetValueOrDefault(counter) + value;
            buckets.Add(new TimeBucket(at, next,
                PlayFigures.Played(sources.TotalsLog, sources.Days, sources.Sessions, from, next, sources.LoadedAt),
                held.Sum(t => t.Enemies),
                held.Sum(t => t.Deaths.Sum(d => d.Value)),
                held.Sum(t => t.Collected),
                all ? found.LastOrDefault(f => f.Time < next).Done : foundIn.Sum(c => c.Found + c.Late),
                sources.Medals.Count(m => m.Time >= from && m.Time < next),
                held,
                foundIn,
                counters));
            at = next;
        }
        days = days.Select(d => d.Key.Date)
            .Concat(sources.TotalsLog.Select(r => r.Saved.Date))
            .Where(d => all || period.Contains(d))
            .Distinct()
            .Order()
            .Select(d => new KeyValuePair<DateTime, TimeSpan>(d, TimeSpan.FromSeconds(PlayFigures.Played(sources.TotalsLog, sources.Days, sources.Sessions, d, d.AddDays(1), sources.LoadedAt))))
            .ToList();
        var weekdays = new double[7];
        foreach (var (day, spent) in days)
            weekdays[(int)day.DayOfWeek] += spent.TotalSeconds;
        var hours = new long[24];
        foreach (var tally in sources.Tallies.Where(t => period.Contains(t.Day)))
            for (var h = 0; h < 24 && h < tally.Hours.Count; h++)
                hours[h] += tally.Hours[h];
        var played = days.Where(d => d.Value.TotalSeconds >= 1).OrderBy(d => d.Key).ToList();
        var total = days.Sum(d => d.Value.TotalSeconds);
        var sessions = sources.Sessions.Where(s => period.Contains(s.Start)).ToList();
        var streak = 0;
        var best = 0;
        DateTime? bestEnd = null;
        DateTime? previous = null;
        foreach (var (day, _) in played)
        {
            streak = previous is { } p && day == p.AddDays(1) ? streak + 1 : 1;
            if (streak > best)
            {
                best = streak;
                bestEnd = day;
            }
            previous = day;
        }
        var busiest = played.OrderByDescending(d => d.Value).FirstOrDefault();
        return new TimeReport(
            unit,
            buckets,
            total,
            played.Count,
            played.Count == 0 ? 0 : total / played.Count,
            sessions.Count,
            sessions.OrderByDescending(s => s.Seconds).FirstOrDefault(),
            best,
            bestEnd,
            played.Count == 0 ? null : busiest.Key,
            played.Count == 0 ? 0 : busiest.Value.TotalSeconds,
            weekdays,
            hours,
            all);
    }

    static List<CounterReport> CountersOf(PlayPeriod period, IReadOnlyList<EarnedMedal> medals, Func<string, long?> save)
    {
        var all = period.Kind == PeriodKind.All;
        var rows = new List<CounterReport>();
        foreach (var counter in PlayTotals.All)
        {
            var value = save(counter.Id);
            var earned = medals.Where(m => m.Counter == counter.Id).ToList();
            var highest = earned.Count == 0 ? (int?)null : earned.Max(m => m.Threshold);
            int? next = null;
            double? toGo = null;
            if (all && value is { } total)
                foreach (var rung in counter.Ladder)
                    if ((long)rung * counter.Factor > total)
                    {
                        next = rung;
                        toGo = ((long)rung * counter.Factor - total) / (double)counter.Factor;
                        break;
                    }
            rows.Add(new CounterReport(counter, value, earned, highest, next, toGo));
        }
        return rows;
    }

    static FindsReport FindsOf(PlayPeriod period, ReportSources sources)
    {
        var all = period.Kind == PeriodKind.All;
        var since = sources.Progress?.First();
        var counts = sources.Progress?.Finds(period.Start, period.End) ?? GameProgress.Labels.Select(l => new FindCount(l, 0, 0)).ToArray();
        var samples = new List<(DateTime, double)>();
        (DateTime Time, double Completion)? before = null;
        if (sources.Progress is { } progress)
            foreach (var (time, lists) in progress.Replay())
            {
                var completion = GameProgress.Of(time, key => lists.GetValueOrDefault(key)).Completion;
                if (time < period.Start)
                    before = (time, completion);
                else if (time < period.End)
                    samples.Add((time, completion));
            }
        if (before is { } start && !all)
            samples.Insert(0, (period.Start, start.Completion));
        return new FindsReport(counts, samples, all ? sources.Reading : null, since);
    }
}
