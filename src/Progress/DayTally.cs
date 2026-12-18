namespace OcarinaNotes;

public sealed record DeathKey(string Cause, long Reason, long Sub, string? Stage);

public sealed record Spend(DateTime Time, long Rupees, long Reason, string? Item);

public sealed record MagicUse(long Count, long Amount);

public sealed record DayTally(
    DateTime Day,
    int Entries,
    IReadOnlyDictionary<string, long> Defeated,
    IReadOnlyDictionary<DeathKey, long> Deaths,
    IReadOnlyDictionary<long, MagicUse> Magic,
    IReadOnlyDictionary<long, long> ItemsUsed,
    IReadOnlyDictionary<string, long> Pickups,
    IReadOnlyDictionary<string, long> Songs,
    IReadOnlyList<(string Stage, long Entries)> Places,
    long Collected,
    IReadOnlyList<Spend> Spends,
    IReadOnlyList<int> Hours)
{
    internal const int Death = 2;
    internal const int Defeat = 3;
    internal const int MagicUsed = 6;
    internal const int ItemUse = 7;
    internal const int Pickup = 11;
    internal const int BottleFill = 12;
    internal const int StageChange = 25;
    internal const int RupeeGain = 29;
    internal const int Melody = 30;
    internal const int ShopPurchase = 5;
    internal const int EventChange = 7;
    internal const string EnemyPrefix = "Enemy_";
    static readonly TimeSpan BoughtWithin = TimeSpan.FromSeconds(10);

    public long Enemies => Defeated.Where(d => d.Key.StartsWith(EnemyPrefix, StringComparison.Ordinal)).Sum(d => d.Value);

    public static DayTally Of(DateTime day, IReadOnlyList<HistoryRow> rows, HistoryNames history)
    {
        var defeated = new Dictionary<string, long>(StringComparer.Ordinal);
        var deaths = new Dictionary<DeathKey, long>();
        var magic = new Dictionary<long, MagicUse>();
        var used = new Dictionary<long, long>();
        var pickups = new Dictionary<string, long>(StringComparer.Ordinal);
        var songs = new Dictionary<string, long>(StringComparer.Ordinal);
        var places = new List<(string Stage, long Entries)>();
        var placeAt = new Dictionary<string, int>(StringComparer.Ordinal);
        long collected = 0;
        var spends = new List<Spend>();

        static void Add<TKey>(Dictionary<TKey, long> counts, TKey key) where TKey : notnull => counts[key] = counts.GetValueOrDefault(key) + 1;

        foreach (var row in rows)
            switch (row.Type)
            {
                case Defeat:
                    Add(defeated, HistoryWords.ActorKey(row.H2, history));
                    break;
                case RupeeGain when row.I1 > 0:
                    collected += row.I1;
                    break;
                case RupeeGain when row.I1 < 0 && row.I2 is ShopPurchase or EventChange:
                    var item = rows.Where(r => r.Type is Pickup or BottleFill && r.Time >= row.Time && r.Time - row.Time <= BoughtWithin)
                        .OrderBy(r => r.Time).Select(r => HistoryWords.ActorKey(r.H1, history)).FirstOrDefault();
                    spends.Add(new Spend(row.Time, -row.I1, row.I2, item));
                    break;
                case Pickup:
                    Add(pickups, HistoryWords.ActorKey(row.H1, history));
                    break;
                case ItemUse:
                    Add(used, row.I1);
                    break;
                case MagicUsed:
                    var was = magic.GetValueOrDefault(row.I1) ?? new MagicUse(0, 0);
                    magic[row.I1] = new MagicUse(was.Count + 1, was.Amount + row.I2);
                    break;
                case Melody:
                    Add(songs, HistoryWords.ActorKey(row.H1, history));
                    break;
            }

        foreach (var row in rows.Where(r => r.Type == StageChange && r.H2 != 0).OrderBy(r => r.Time))
        {
            var stage = history.Stage(row.H2);
            if (stage is not null && !MapSync.IsPlace(stage))
                continue;
            var key = stage ?? HistoryWords.Raw(row.H2);
            if (placeAt.TryGetValue(key, out var at))
                places[at] = (key, places[at].Entries + 1);
            else
            {
                placeAt[key] = places.Count;
                places.Add((key, 1));
            }
        }

        var stages = rows.Where(r => r.Type == StageChange && r.H2 != 0).OrderBy(r => r.Time).ToList();
        foreach (var row in rows.Where(r => r.Type == Death))
        {
            var before = stages.LastOrDefault(s => s.Time <= row.Time);
            var key = new DeathKey(
                HistoryWords.CauseKey(row.H1, history),
                row.I1,
                row.I2,
                before is null ? null : history.Stage(before.H2) ?? HistoryWords.Raw(before.H2));
            Add(deaths, key);
        }

        var hours = new int[24];
        foreach (var minute in rows.Select(r => r.Time).Where(t => t.Date == day.Date).Select(t => t.Hour * 60 + t.Minute).Distinct())
            hours[minute / 60]++;

        return new DayTally(day, rows.Count, defeated, deaths, magic, used, pickups, songs, places, collected, spends, hours);
    }
}

public static class Spending
{
    static readonly TimeSpan Taken = TimeSpan.FromSeconds(10);
    static readonly TimeSpan ClockStep = TimeSpan.FromSeconds(2);

    public static IReadOnlyList<Spend> Match(IReadOnlyList<Spend> spends, IEnumerable<Deposit> deposits)
    {
        var paid = new HashSet<Spend>();
        foreach (var deposit in deposits)
        {
            var spend = spends.Where(s => s.Reason == DayTally.EventChange && s.Rupees == deposit.Amount && !paid.Contains(s)
                    && s.Time >= deposit.Time - ClockStep && s.Time <= deposit.Time + Taken)
                .OrderBy(s => s.Time)
                .FirstOrDefault();
            if (spend is not null)
                paid.Add(spend);
        }
        return spends.Where(s => !paid.Contains(s)).ToList();
    }
}

public static class HistoryTally
{
    sealed record Cached(string Path, long Length, DateTime Written, object Names, DayTally? Tally);

    static readonly Dictionary<DateTime, Cached> Cache = new();

    public static DayTally? For(DateTime day, HistoryNames history, Logger log)
    {
        var path = DailyHistory.FileFor(day);
        var file = new FileInfo(path);
        if (!file.Exists)
            return null;
        var names = history.Version;
        var (length, written) = (file.Length, file.LastWriteTimeUtc);
        lock (Cache)
            if (Cache.TryGetValue(day.Date, out var cached) && cached.Path == path && cached.Length == length && cached.Written == written && ReferenceEquals(cached.Names, names))
                return cached.Tally;
        var rows = DailyHistory.Read(day, out var skipped);
        if (skipped > 0)
            HistoryWords.Tell(log, $"skipped-{day:yyyyMMdd}-{skipped}", $"History: {skipped} line(s) of {day:yyyy-MM-dd}'s record could not be read and are not counted");
        var tally = rows.Count == 0 ? null : DayTally.Of(day.Date, rows, history);
        lock (Cache)
            Cache[day.Date] = new Cached(path, length, written, names, tally);
        return tally;
    }
}
