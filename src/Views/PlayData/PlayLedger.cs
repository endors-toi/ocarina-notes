using System.Globalization;

namespace OcarinaNotes;

public enum LedgerTone
{
    Name,
    Now,
    Faint,
    Change
}

public sealed record LedgerColumn(string Label, LedgerTone Tone, Func<LedgerRow, string> Text, Func<LedgerRow, double?> Key);

public sealed record LedgerRow(string Key, string? Group, string Name)
{
    public double? Now { get; init; }
    public double? Was { get; init; }
    public Func<double, string> Format { get; init; } = PlayLedger.N;
    public string? NowText { get; init; }
    public double? Total { get; init; }
    public string? TotalText { get; init; }
    public double? Next { get; init; }
    public string? NextText { get; init; }
    public string? Tag { get; init; }
    public Func<TimeBucket, double>? Series { get; init; }
    public TimeBucket? Bucket { get; init; }
    public DateTime? When { get; init; }
    public string? Note { get; init; }
}

public sealed record LedgerSection(string Id, string Name, IReadOnlyList<(string Text, bool Strong)> Said, IReadOnlyList<LedgerColumn> Columns, IReadOnlyList<LedgerRow> Rows, string Empty);

public sealed record StoryDoor(string Section, string Text, string? Pin = null);

public sealed record StoryFact(string Key, IReadOnlyList<(string Text, bool Strong)> Said, IReadOnlyList<FactBar> Bars, double Scale, StoryDoor Door);

public sealed record ReachRow(string Name, int Medals, double From, double To, double Value, double Gain, Func<double, string> Format);

public sealed record StoryGroup(string Name, IReadOnlyList<(string Text, bool Strong)> Said, IReadOnlyList<(string Label, string Tag, bool Have)> Chips, StoryDoor Door);

public sealed record StoryCount(string Label, double Now, double? Was, Func<double, string> Format);

public sealed record PlayStory(
    string Over,
    string Title,
    IReadOnlyList<(string Text, bool Strong)> Said,
    StoryDoor HeadDoor,
    IReadOnlyList<(string Text, bool Strong)> ReachSaid,
    IReadOnlyList<ReachRow> Reach,
    IReadOnlyList<StoryGroup> Groups,
    string CountsOver,
    IReadOnlyList<(string Text, bool Strong)> CountsSaid,
    IReadOnlyList<StoryCount> Counts,
    string? WasShort,
    IReadOnlyList<StoryFact> Facts);

public sealed record PlayLedgerModel(PlayReport Report, PlayStory Story, IReadOnlyList<LedgerSection> Sections, IReadOnlySet<DateTime> HistoryDays, string Slug);

public sealed class PlayLedger
{
    public const string Days = "days";
    const string Time = "time";
    const string Adventure = "adventure";
    const string Counters = "counters";
    const string Fighting = "fighting";
    const string Treasure = "treasure";
    const string Songs = "songs";
    const string Places = "places";
    const string Hall = "hall";
    const double Reachable = 0.25;
    const int ReachShown = 3;
    const int Chips = 8;
    const int FactBars = 5;

    static readonly string[] SectionOrder = { Days, Time, Adventure, Counters, Fighting, Treasure, Songs, Places, Hall };

    readonly MessageNames _names;
    readonly Logger _log;
    readonly bool _hallVeiled;

    PlayLedger(MessageNames names, Logger log, bool hallVeiled)
    {
        _names = names;
        _log = log;
        _hallVeiled = hallVeiled;
    }

    public static PlayLedgerModel Of(PlayReport report, MessageNames names, Logger log, bool hallVeiled, IReadOnlySet<DateTime> historyDays)
    {
        var ledger = new PlayLedger(names, log, hallVeiled);
        var sections = ledger.Sections(report);
        var period = report.Period;
        var slug = period.Kind switch
        {
            PeriodKind.Month => period.Start.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            PeriodKind.Week => $"week-{period.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}",
            _ => "all-time"
        };
        return new PlayLedgerModel(report, ledger.Story(report, sections), sections, historyDays, slug);
    }

    public static string N(double value) => ((long)Math.Round(value)).ToString("#,0", CultureInfo.CurrentCulture);

    public static string Hours(double seconds) => PlayClock.Text(TimeSpan.FromSeconds(Math.Max(0, seconds)));

    static string Plural(double count, string one, string many) => $"{N(count)} {(Math.Round(count) == 1 ? one : many)}";

    public static string Day(DateTime time) => When.Long(time);

    static string Share(double ratio) => $"{Math.Round(ratio * 100).ToString("0", CultureInfo.CurrentCulture)}%";

    static string Clean(string text) => text.Replace("*", "");

    static string Lower(string label) =>
        label.Length > 1 && char.IsUpper(label[0]) && !char.IsUpper(label[1]) ? char.ToLower(label[0], CultureInfo.CurrentCulture) + label[1..] : label;

    static IReadOnlyList<(string, bool)> Said(string text) => HeroFacts.Runs(text);

    public static string NowLabel(PlayPeriod period) => period.Kind switch
    {
        PeriodKind.Month => When.Month(period.Start),
        PeriodKind.Week => $"Week of {When.Short(period.Start)}",
        _ => "All time"
    };

    static string In(PlayPeriod period) => period.Kind switch
    {
        PeriodKind.Month => $"in {When.Month(period.Start)}",
        PeriodKind.Week => "this week",
        _ => "so far"
    };

    static string Than(PlayPeriod previous) => previous.Kind == PeriodKind.Month
        ? $"in {When.Month(previous.Start)}"
        : "the week before";

    public static string BucketLabel(PlayReport report, TimeBucket bucket) => report.Time.Unit switch
    {
        BucketUnit.Month => When.ShortMonth(bucket.Start),
        BucketUnit.Week => When.Short(bucket.Start),
        _ => report.Period.Kind == PeriodKind.Week ? When.Weekday(bucket.Start) : When.Short(bucket.Start)
    };

    public static string BucketName(PlayReport report, TimeBucket bucket) => report.Time.Unit switch
    {
        BucketUnit.Month => When.Month(bucket.Start),
        BucketUnit.Week => $"Week of {When.Short(bucket.Start)}",
        _ => Day(bucket.Start)
    };

    static long FoundIn(TimeBucket bucket) => bucket.Found.Sum(f => (long)f.Found + f.Late);

    string Named(string key) => HistoryWords.Name(key, _names);

    static string Scaled(double value, PlayCounter counter)
    {
        var text = counter.Factor == 1 ? value.ToString("#,0", CultureInfo.CurrentCulture) : value.ToString("#,0.#", CultureInfo.CurrentCulture);
        return counter.Unit.Length == 0 ? text : $"{text} {counter.Unit}";
    }

    string HallName(string row) => row.StartsWith(HallRows.RushPrefix, StringComparison.Ordinal)
        ? $"Boss rush · slot {row[HallRows.RushPrefix.Length..]}"
        : HistoryWords.FoeName(row.StartsWith(HallRows.FoePrefix, StringComparison.Ordinal) ? row[HallRows.FoePrefix.Length..] : row, _names);

    string CauseName((string Cause, long Reason, long Sub) key) => $"{HistoryWords.Cause(key.Cause, _names)} — {HistoryWords.Reason(key.Reason, key.Sub, _log)}";

    string PlaceName(string? stage) => stage is { } known ? HistoryWords.PlaceName(known, _names) : "Somewhere unknown";

    IReadOnlyList<LedgerSection> Sections(PlayReport report)
    {
        var now = Rows(report);
        var previous = report.Previous is { } before ? Rows(before) : null;
        var all = report.Period.Kind == PeriodKind.All;
        var compared = previous is not null;
        var nowLabel = NowLabel(report.Period);
        var wasLabel = report.Previous is { } was ? NowLabel(was.Period) : null;
        var sections = new List<LedgerSection>();
        foreach (var id in SectionOrder)
        {
            var (name, rows, groups, merge, said, empty) = now[id];
            if (previous is not null && previous.TryGetValue(id, out var older))
                rows = Join(rows, older.Rows, groups, merge);
            sections.Add(new LedgerSection(id, name, said, Columns(id, report, nowLabel, wasLabel, compared, all), rows, empty));
        }
        return sections;
    }

    static List<LedgerRow> Join(List<LedgerRow> rows, List<LedgerRow> older, IReadOnlyList<string>? groups, bool merge)
    {
        var before = older.GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.First());
        var joined = rows.Select(r => before.TryGetValue(r.Key, out var o) ? r with { Was = o.Now } : r).ToList();
        if (!merge)
            return joined;
        var seen = joined.Select(r => r.Key).ToHashSet();
        joined.AddRange(older.Where(o => !seen.Contains(o.Key)).Select(o => o with { Was = o.Now, Now = 0, NowText = null, Tag = null, Note = null }));
        if (groups is null)
            return joined.OrderByDescending(r => r.Now ?? 0).ThenByDescending(r => r.Was ?? 0).ToList();
        return joined.OrderBy(r => groups.ToList().IndexOf(r.Group ?? "")).ThenByDescending(r => r.Now ?? 0).ThenByDescending(r => r.Was ?? 0).ToList();
    }

    static string Change(LedgerRow row)
    {
        if (row.Now is not { } now || row.Was is not { } was)
            return "—";
        var difference = now - was;
        if (Math.Abs(difference) < 0.5)
            return "same";
        return $"{(difference > 0 ? "+" : "−")}{row.Format(Math.Abs(difference))}";
    }

    static string Value(LedgerRow row) => row.NowText ?? (row.Now is { } now ? row.Format(now) : "—");

    static IReadOnlyList<LedgerColumn> Columns(string id, PlayReport report, string nowLabel, string? wasLabel, bool compared, bool all)
    {
        var name = new LedgerColumn(id switch { Days => report.Time.Unit switch { BucketUnit.Week => "Week", BucketUnit.Month => "Month", _ => "Day" }, Hall => "Foe", Counters => "Counter", Places => "Place", _ => "Figure" },
            LedgerTone.Name, r => r.Name, r => null);
        if (id == Days)
            return new[]
            {
                name with { Key = r => r.Bucket?.Start.Ticks },
                new LedgerColumn("Time", LedgerTone.Now, r => Hours(r.Bucket!.Seconds), r => r.Bucket!.Seconds),
                new LedgerColumn("Foes", LedgerTone.Faint, r => N(r.Bucket!.Foes), r => r.Bucket!.Foes),
                new LedgerColumn("Deaths", LedgerTone.Faint, r => N(r.Bucket!.Deaths), r => r.Bucket!.Deaths),
                new LedgerColumn("Rupees", LedgerTone.Faint, r => N(r.Bucket!.Rupees), r => r.Bucket!.Rupees),
                new LedgerColumn("Finds", LedgerTone.Faint, r => N(FoundIn(r.Bucket!)), r => FoundIn(r.Bucket!)),
                new LedgerColumn("Medals", LedgerTone.Faint, r => N(r.Bucket!.Medals), r => r.Bucket!.Medals)
            };
        if (id == Hall)
            return new[]
            {
                name,
                new LedgerColumn("Best", LedgerTone.Now, r => r.Now is { } t ? HallRecords.Time((long)t) : "none", r => r.Now),
                new LedgerColumn("Before", LedgerTone.Faint, r => r.Total is { } t ? HallRecords.Time((long)t) : "—", r => r.Total),
                new LedgerColumn("Gained", LedgerTone.Change, r => r.Now is { } a && r.Total is { } b ? $"{(a <= b ? "−" : "+")}{(Math.Abs(b - a) / 100).ToString("0.00", CultureInfo.CurrentCulture)} s" : r.When is null ? "" : "new", r => r.Now is { } a && r.Total is { } b ? b - a : null),
                new LedgerColumn("Set on", LedgerTone.Faint, r => r.When is { } at ? When.Short(at) : "", r => r.When?.Ticks)
            };
        var columns = new List<LedgerColumn>
        {
            name,
            new(id == Adventure ? all ? "Done" : "Found" : nowLabel, LedgerTone.Now, Value, r => r.Now)
        };
        if (compared && wasLabel is not null)
        {
            columns.Add(new LedgerColumn(id == Adventure ? $"Found · {wasLabel}" : wasLabel, LedgerTone.Faint, r => r.Was is { } was ? r.Format(was) : "—", r => r.Was));
            columns.Add(new LedgerColumn("Change", LedgerTone.Change, Change, r => r.Now is { } a && r.Was is { } b ? a - b : null));
        }
        if (id == Adventure)
            columns.Add(new LedgerColumn(all ? "Out of" : "Now", LedgerTone.Faint, r => r.TotalText ?? "", r => r.Total));
        else if (id == Counters && !all)
            columns.Add(new LedgerColumn("All time", LedgerTone.Faint, r => r.TotalText ?? "—", r => r.Total));
        if (id == Counters)
            columns.Add(new LedgerColumn("Next medal", LedgerTone.Faint, r => r.NextText ?? "—", r => r.Next));
        return columns;
    }

    Dictionary<string, (string Name, List<LedgerRow> Rows, IReadOnlyList<string>? Groups, bool Merge, IReadOnlyList<(string, bool)> Said, string Empty)> Rows(PlayReport report)
    {
        var period = report.Period;
        var all = period.Kind == PeriodKind.All;
        var h = report.Headline;
        var time = report.Time;
        var map = new Dictionary<string, (string, List<LedgerRow>, IReadOnlyList<string>?, bool, IReadOnlyList<(string, bool)>, string)>();

        var days = time.Buckets.Where(b => b.Seconds >= 60 || b.Foes > 0 || b.Deaths > 0 || b.Rupees > 0 || FoundIn(b) > 0 || b.Medals > 0)
            .Select(b => new LedgerRow($"day:{b.Start.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}", null, BucketName(report, b))
            {
                Now = b.Seconds,
                Format = Hours,
                Bucket = b,
                Note = $"*{BucketName(report, b)}* · {Hours(b.Seconds)} played: {Plural(b.Foes, "foe", "foes")}, {Plural(b.Deaths, "death", "deaths")}, {Plural(b.Rupees, "rupee", "rupees")}, {Plural(FoundIn(b), "find", "finds")} and {Plural(b.Medals, "medal", "medals")}."
            }).ToList();
        var unitName = time.Unit switch { BucketUnit.Week => "Weeks", BucketUnit.Month => "Months", _ => "Days" };
        var daysSaid = days.Count == 0
            ? Said($"No play {In(period)}.")
            : time.Unit == BucketUnit.Day && time.BusiestDay is { } busiest
                ? Said($"*{Plural(time.DaysPlayed, "day", "days")}* played. The busiest was *{Day(busiest)}*, with *{Hours(time.BusiestSeconds)}*.")
                : Said($"*{Plural(days.Count, unitName.TrimEnd('s').ToLower(CultureInfo.CurrentCulture), unitName.ToLower(CultureInfo.CurrentCulture))}* with play, *{Plural(time.DaysPlayed, "day", "days")}* played in all.");
        map[Days] = (unitName, days, null, false, daysSaid, $"No play {In(period)}.");

        var timeRows = new List<LedgerRow>
        {
            new("time:played", null, "Time played") { Now = h.Time.Value, Format = Hours, Series = b => b.Seconds },
            new("time:days", null, "Days played") { Now = time.DaysPlayed, Series = time.Unit == BucketUnit.Day ? b => b.Seconds >= 1 ? 1 : 0 : null },
            new("time:sessions", null, "Sessions") { Now = time.Sessions },
            new("time:average", null, "Average per day played") { Now = time.AveragePerDay, Format = Hours },
            new("time:longest", null, "Longest session")
            {
                Now = time.Longest?.Seconds,
                Format = Hours,
                Note = time.Longest is { } longest ? $"On *{Day(longest.Start)}*, from {When.Time(longest.Start)} to {When.Time(longest.End)}." : null
            },
            new("time:streak", null, "Longest streak")
            {
                Now = time.LongestStreak,
                Format = v => Plural(v, "day", "days"),
                Note = time.StreakEnd is { } streakEnd && time.LongestStreak > 0 ? $"*{Plural(time.LongestStreak, "day", "days")}* in a row, ending *{Day(streakEnd)}*." : null
            },
            new("time:busiest", null, "Busiest day")
            {
                Now = time.BusiestDay is null ? null : time.BusiestSeconds,
                Format = Hours,
                NowText = time.BusiestDay is { } day ? $"{When.Short(day)} · {Hours(time.BusiestSeconds)}" : null
            },
            new("time:medals", null, "Medals earned") { Now = h.Medals.Value, Series = b => b.Medals }
        };
        var timeSaid = time.Total < 60
            ? Said($"No play {In(period)}.")
            : Said($"*{Hours(h.Time.Value)}* over *{Plural(time.Sessions, "session", "sessions")}* on *{Plural(time.DaysPlayed, "day", "days")}*{(time.Longest is { } l ? $", the longest *{Hours(l.Seconds)}* on {Day(l.Start)}" : "")}.");
        map[Time] = ("Time and sessions", timeRows, null, false, timeSaid, $"No play {In(period)}.");

        var reading = report.Reading;
        var samples = report.Finds.Samples;
        var gained = samples.Count > 0 ? Math.Max(0, (int)Math.Floor(samples[^1].Completion * 100 + 1e-9) - (int)Math.Floor(samples[0].Completion * 100 + 1e-9)) : 0;
        var adventure = new List<LedgerRow>
        {
            new("adventure:completion", null, "Game completion")
            {
                Now = all ? reading?.Percent : gained,
                Format = all ? v => $"{N(v)}%" : v => $"{N(v)} pts",
                Total = reading?.Percent,
                TotalText = all ? "100%" : reading is { } r ? $"{r.Percent}%" : null
            },
            new("adventure:finds", null, "Everything found")
            {
                Now = all ? reading?.Categories.Sum(c => c.Done) : h.Finds.Value,
                Series = all ? null : b => FoundIn(b),
                Total = reading?.Categories.Sum(c => c.Done),
                TotalText = reading is { } total ? all ? N(total.Categories.Sum(c => c.Total)) : $"{N(total.Categories.Sum(c => c.Done))} / {N(total.Categories.Sum(c => c.Total))}" : null
            }
        };
        foreach (var label in GameProgress.Labels)
        {
            var category = reading?.Categories.FirstOrDefault(c => c.Label == label);
            var found = report.Finds.Counts.Where(c => c.Label == label).Sum(c => (long)c.Found + c.Late);
            adventure.Add(new LedgerRow($"adventure:{label}", null, label)
            {
                Now = all ? category?.Done : found,
                Series = all ? null : b => b.Found.Where(c => c.Label == label).Sum(c => (long)c.Found + c.Late),
                Total = category?.Done,
                TotalText = category is { } c2 ? all ? N(c2.Total) : $"{N(c2.Done)} / {N(c2.Total)}" : null
            });
        }
        var adventureSaid = all
            ? Said(reading is { } now ? $"*{now.Percent}%* of the adventure is done, with *{Plural(now.Categories.Sum(c => c.Done), "find", "finds")}* across the lists." : "No progress read yet.")
            : Said(samples.Count > 1
                ? $"Completion rose *{Plural(gained, "point", "points")}*, from *{(int)Math.Floor(samples[0].Completion * 100 + 1e-9)}%* to *{(int)Math.Floor(samples[^1].Completion * 100 + 1e-9)}%*, with *{Plural(h.Finds.Value, "find", "finds")}*."
                : $"*{Plural(h.Finds.Value, "find", "finds")}* {In(period)}.");
        map[Adventure] = ("Adventure", adventure, null, false, adventureSaid, "No progress read yet.");

        var counters = new List<LedgerRow>();
        foreach (var row in report.Counters)
        {
            var counter = row.Counter;
            var ladder = report.Ladders.FirstOrDefault(l => l.Counter.Id == counter.Id);
            var factor = (double)counter.Factor;
            var id = counter.Id;
            counters.Add(new LedgerRow($"counter:{id}", null, TodaysRecord.CounterLabel(id) ?? id)
            {
                Now = row.Value / factor,
                Format = v => Scaled(v, counter),
                NowText = row.Value is null ? "Not known" : null,
                Total = ladder?.Value / factor,
                TotalText = ladder?.Value is { } whole ? Scaled(whole / factor, counter) : null,
                Next = ladder?.Next is { } rung && ladder.ToGo is { } toGo ? toGo / rung : null,
                NextText = ladder?.Next is { } next && ladder.ToGo is { } left ? $"{Scaled(next, counter)} · {Scaled(left, counter)} to go" : ladder?.Value is not null ? "Every medal" : null,
                Tag = !all && row.Medals.Count > 0 ? row.Medals.Count == 1 ? "MEDAL" : $"{row.Medals.Count} MEDALS" : null,
                Series = b => b.Counters.GetValueOrDefault(id) / factor
            });
        }
        var closest = Closest(report).FirstOrDefault();
        var countersSaid = Said($"*{Plural(h.Medals.Value, "medal", "medals")}* earned {In(period)}, *{N(report.Ladders.Sum(l => l.Medals.Count))}* on the save."
            + (closest is { } c3 ? $" *{c3.Name}* is the closest to its next, *{c3.Format(c3.To - c3.Value)}* to go." : ""));
        map[Counters] = ("Counters", counters, null, false, countersSaid, "No save read yet.");

        var fighting = new List<LedgerRow>();
        foreach (var boss in report.Bosses.GroupBy(b => Named(b.Key)))
        {
            var keys = boss.Select(b => b.Key).ToHashSet(StringComparer.Ordinal);
            fighting.Add(new LedgerRow($"boss:{boss.Key}", "Bosses", boss.Key) { Now = boss.Sum(b => b.Count), Series = b => b.Held.Sum(t => t.Defeated.Where(d => keys.Contains(d.Key)).Sum(d => d.Value)) });
        }
        foreach (var foe in report.Foes.GroupBy(f => Named(f.Key)))
        {
            var keys = foe.Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
            fighting.Add(new LedgerRow($"foe:{foe.Key}", "Foes", foe.Key) { Now = foe.Sum(f => f.Count), Series = b => b.Held.Sum(t => t.Defeated.Where(d => keys.Contains(d.Key)).Sum(d => d.Value)) });
        }
        foreach (var cause in report.DeathCauses.GroupBy(d => CauseName(d.Key)))
        {
            var keys = cause.Select(d => d.Key).ToHashSet();
            fighting.Add(new LedgerRow($"death:{cause.Key}", "Deaths", cause.Key) { Now = cause.Sum(d => d.Count), Series = b => b.Held.Sum(t => t.Deaths.Where(d => keys.Contains((d.Key.Cause, d.Key.Reason, d.Key.Sub))).Sum(d => d.Value)) });
        }
        foreach (var place in report.DeathPlaces.GroupBy(d => PlaceName(d.Key)))
        {
            var keys = place.Select(d => d.Key).ToHashSet();
            fighting.Add(new LedgerRow($"fell:{place.Key}", "Where Link fell", place.Key) { Now = place.Sum(d => d.Count), Series = b => b.Held.Sum(t => t.Deaths.Where(d => keys.Contains(d.Key.Stage)).Sum(d => d.Value)) });
        }
        var fightingGroups = new[] { "Bosses", "Foes", "Deaths", "Where Link fell" };
        fighting = fighting.OrderBy(r => Array.IndexOf(fightingGroups, r.Group)).ThenByDescending(r => r.Now).ToList();
        var kinds = fighting.Count(r => r.Group is "Bosses" or "Foes");
        var topFoe = fighting.Where(r => r.Group == "Foes").MaxBy(r => r.Now);
        var foesCovered = fighting.Where(r => r.Group is "Bosses" or "Foes").Sum(r => r.Now ?? 0) == h.Foes.Value;
        var deathsCovered = fighting.Where(r => r.Group == "Deaths").Sum(r => r.Now ?? 0) == h.Deaths.Value;
        var fate = deathsCovered ? LeadingFate(report) : null;
        var foesSaid = !foesCovered ? $"*{Plural(h.Foes.Value, "foe", "foes")}* fell."
            : $"*{Plural(h.Foes.Value, "foe", "foes")}* fell in *{Plural(kinds, "kind", "kinds")}*{(topFoe is { } top ? $", {top.Name} the most at *{N(top.Now ?? 0)}*" : "")}.";
        var fightingSaid = h.Foes.Value == 0 && h.Deaths.Value == 0
            ? Said($"No foes defeated {In(period)}.")
            : Said($"{foesSaid} *{Plural(h.Deaths.Value, "death", "deaths")}*{(fate is { } f ? $", most often *{f}*" : "")}.");
        map[Fighting] = ("Fighting", fighting, fightingGroups, true, fightingSaid, $"No foes defeated {In(period)}.");

        var rupees = report.Rupees;
        var treasure = new List<LedgerRow>
        {
            new("rupee:collected", "Rupees", "Rupees collected") { Now = h.Rupees.Value, Series = b => b.Rupees },
            new("rupee:spent", "Rupees", "Rupees spent") { Now = rupees.Spent },
            new("rupee:deposited", "Rupees", "Deposited with ZELDA NOTES Co.") { Now = rupees.Deposited },
            new("rupee:net", "Rupees", "Net") { Now = rupees.Net, Format = v => $"{(v < 0 ? "−" : "")}{N(Math.Abs(v))}" }
        };
        foreach (var item in rupees.Items.GroupBy(i => i.Item is { } key ? Named(key) : HistoryWords.Unnamed))
            treasure.Add(new LedgerRow($"spent:{item.Key}", "Spent on", item.Key) { Now = item.Sum(i => i.Rupees), Note = $"*{N(item.Sum(i => i.Rupees))} rupees* on *{item.Key}*, over *{Plural(item.Sum(i => i.Count), "purchase", "purchases")}*." });
        foreach (var item in report.Items.GroupBy(i => HistoryWords.ItemKind(i.Key, _log)))
        {
            var keys = item.Select(i => i.Key).ToHashSet();
            treasure.Add(new LedgerRow($"item:{item.Key}", "Items used", item.Key) { Now = item.Sum(i => i.Count), Series = b => b.Held.Sum(t => t.ItemsUsed.Where(u => keys.Contains(u.Key)).Sum(u => u.Value)) });
        }
        var treasureGroups = new[] { "Rupees", "Spent on", "Items used" };
        treasure = treasure.Take(4).Concat(treasure.Skip(4).OrderBy(r => Array.IndexOf(treasureGroups, r.Group)).ThenByDescending(r => r.Now)).ToList();
        var treasureSaid = Said($"*{Plural(h.Rupees.Value, "rupee", "rupees")}* collected and *{N(rupees.Spent)}* spent{(rupees.Deposited > 0 ? $", *{N(rupees.Deposited)}* deposited" : "")}.");
        map[Treasure] = ("Treasure", treasure, treasureGroups, true, treasureSaid, $"Nothing collected {In(period)}.");

        var music = new List<LedgerRow>();
        foreach (var song in report.Songs.GroupBy(s => Named(s.Key)))
        {
            var keys = song.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
            music.Add(new LedgerRow($"song:{song.Key}", "Songs", song.Key) { Now = song.Sum(s => s.Count), Series = b => b.Held.Sum(t => t.Songs.Where(s => keys.Contains(s.Key)).Sum(s => s.Value)) });
        }
        foreach (var magic in report.Magic)
        {
            var kind = magic.Kind;
            music.Add(new LedgerRow($"magic:{kind}", "Magic", HistoryWords.MagicKind(kind, _log))
            {
                Now = magic.Amount,
                Note = $"*{N(magic.Amount)}* magic over *{Plural(magic.Count, "use", "uses")}*, {Share(magic.Share)} of the magic spent.",
                Series = b => b.Held.Sum(t => t.Magic.TryGetValue(kind, out var use) ? use.Amount : 0)
            });
        }
        var musicGroups = new[] { "Songs", "Magic" };
        music = music.OrderBy(r => Array.IndexOf(musicGroups, r.Group)).ThenByDescending(r => r.Now).ToList();
        var topSong = music.Where(r => r.Group == "Songs").MaxBy(r => r.Now);
        var musicSaid = topSong is null && report.Magic.Count == 0
            ? Said($"No songs played and no magic spent {In(period)}.")
            : Said($"*{Plural(music.Where(r => r.Group == "Songs").Sum(r => r.Now ?? 0), "song", "songs")}* played{(topSong is { } ts ? $", *{ts.Name}* the most at *{N(ts.Now ?? 0)}*" : "")}, and *{N(report.Magic.Sum(m => m.Amount))}* magic spent.");
        map[Songs] = ("Songs and magic", music, musicGroups, true, musicSaid, $"No songs played {In(period)}.");

        var first = report.FirstEntered.Select(f => PlaceName(f.Stage)).ToHashSet();
        var places = report.Places.GroupBy(p => PlaceName(p.Key)).Select(place =>
        {
            var keys = place.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
            return new LedgerRow($"place:{place.Key}", null, place.Key)
            {
                Now = place.Sum(p => p.Count),
                Tag = first.Contains(place.Key) ? "NEW" : null,
                Series = b => b.Held.Sum(t => t.Places.Where(p => keys.Contains(p.Stage)).Sum(p => p.Entries))
            };
        }).OrderByDescending(r => r.Now).ToList();
        var placesSaid = places.Count == 0
            ? Said($"No places entered {In(period)}.")
            : Said($"*{Plural(places.Count, "place", "places")}* entered{(first.Count > 0 ? $", *{N(first.Count)}* for the first time" : "")}, *{places[0].Name}* most often.");
        map[Places] = ("Places", places, null, true, placesSaid, $"No places entered {In(period)}.");

        var hall = new List<LedgerRow>();
        if (!_hallVeiled)
        {
            foreach (var change in report.HallChanges.OrderByDescending(c => c.Time))
                hall.Add(new LedgerRow($"hall:{change.Row}:{change.Time.Ticks}", "Set and improved", HallName(change.Row))
                {
                    Now = change.After,
                    Total = change.Before,
                    When = change.Time,
                    Tag = change.Before is null ? "NEW" : null,
                    Note = change.Before is { } before && change.After is { } after
                        ? $"*{HallName(change.Row)}* went from *{HallRecords.Time(before)}* to *{HallRecords.Time(after)}* on {Day(change.Time)}."
                        : $"*{HallName(change.Row)}* first set at *{(change.After is { } set ? HallRecords.Time(set) : "none")}* on {Day(change.Time)}."
                });
            if (all && report.HallRows is { } best)
                foreach (var (row, value) in best.OrderBy(r => r.Key.StartsWith(HallRows.RushPrefix, StringComparison.Ordinal))
                    .ThenBy(r => Array.IndexOf(HallRecords.Order, r.Key.StartsWith(HallRows.FoePrefix, StringComparison.Ordinal) ? r.Key[HallRows.FoePrefix.Length..] : r.Key)))
                    hall.Add(new LedgerRow($"best:{row}", "Best times now", HallName(row)) { Now = value });
        }
        var improved = report.HallChanges.Where(c => c.Before is not null && c.After is not null).MaxBy(c => c.Before!.Value - c.After!.Value);
        var hallSaid = _hallVeiled
            ? Said("Hidden until Link enters the Hall of Fallen Foes.")
            : report.HallChanges.Count == 0
                ? Said($"No Hall records set or improved {In(period)}.")
                : Said($"*{Plural(report.HallChanges.Count, "Hall record", "Hall records")}* set or improved{(improved is { } best2 ? $", *{HallName(best2.Row)}* by *{((best2.Before!.Value - best2.After!.Value) / 100.0).ToString("0.00", CultureInfo.CurrentCulture)} s*" : "")}.");
        map[Hall] = ("Hall records", hall, new[] { "Set and improved", "Best times now" }, false, hallSaid, _hallVeiled ? "Hidden until Link enters the Hall of Fallen Foes." : $"No Hall records set or improved {In(period)}.");
        return map;
    }

    static List<ReachRow> Closest(PlayReport report)
    {
        var rows = new List<(ReachRow Row, double Left)>();
        foreach (var ladder in report.Ladders)
        {
            if (ladder.Next is not { } next || ladder.ToGo is not { } toGo || ladder.Value is not { } raw)
                continue;
            var counter = ladder.Counter;
            var from = (double)(ladder.Highest ?? 0);
            var span = next - from;
            if (span <= 0)
                continue;
            var left = toGo / span;
            if (left > Reachable)
                continue;
            var gain = report.Period.Kind == PeriodKind.All ? 0 : (report.Counters.FirstOrDefault(c => c.Counter.Id == counter.Id)?.Value ?? 0) / (double)counter.Factor;
            rows.Add((new ReachRow(TodaysRecord.CounterLabel(counter.Id) ?? counter.Id, ladder.Medals.Count, from, next, raw / (double)counter.Factor, gain, v => Scaled(v, counter)), left));
        }
        return rows.OrderBy(r => r.Left).Take(ReachShown).Select(r => r.Row).ToList();
    }

    PlayStory Story(PlayReport report, IReadOnlyList<LedgerSection> sections)
    {
        var period = report.Period;
        var all = period.Kind == PeriodKind.All;
        var h = report.Headline;
        var time = report.Time;
        var previous = report.Previous;
        var over = $"{period.Label} · {Plural(time.DaysPlayed, "day played", "days played")} · {Plural(time.Sessions, "session", "sessions")}";
        var title = h.Time.Value >= 60 ? $"{Hours(h.Time.Value)} in Hyrule" : $"No play {In(period)}";
        var samples = report.Finds.Samples;
        var from = samples.Count > 1 ? (int)Math.Floor(samples[0].Completion * 100 + 1e-9) : (int?)null;
        var to = samples.Count > 1 ? (int)Math.Floor(samples[^1].Completion * 100 + 1e-9) : (int?)null;
        var climb = from is { } a && to is { } b && b > a ? $" and carried the adventure from *{a}%* to *{b}%*" : "";
        string said;
        if (all)
            said = report.Reading is { } reading
                ? $"Over *{Hours(h.Time.Value)}* you carried the adventure to *{reading.Percent}%* and earned *{Plural(report.Ladders.Sum(l => l.Medals.Count), "medal", "medals")}*."
                : $"Over *{Hours(h.Time.Value)}* of play, with *{Plural(h.Medals.Value, "medal", "medals")}* earned.";
        else if (previous is not null)
        {
            var difference = h.Time.Value - previous.Headline.Time.Value;
            said = Math.Abs(difference) < 60
                ? $"You played about as long as {Than(previous.Period)}{climb}."
                : $"You played *{Hours(Math.Abs(difference))} {(difference > 0 ? "more" : "less")}* than {Than(previous.Period)}{climb}.";
        }
        else
            said = $"You played on *{Plural(time.DaysPlayed, "day", "days")}*{climb}.";

        var reach = Closest(report);
        var reachSaid = new List<(string, bool)>();
        for (var i = 0; i < reach.Count; i++)
        {
            var row = reach[i];
            if (i == 0)
            {
                reachSaid.Add((Clean(row.Name), true));
                reachSaid.Add((" needs ", false));
                reachSaid.Add((row.Format(row.To - row.Value), true));
                reachSaid.Add((" more for its next medal", false));
            }
            else
            {
                reachSaid.Add((", ", false));
                reachSaid.Add((Clean(row.Name), true));
                reachSaid.Add((" ", false));
                reachSaid.Add((row.Format(row.To - row.Value), true));
            }
        }
        if (reachSaid.Count > 0)
            reachSaid.Add((".", false));

        var section = sections.ToDictionary(s => s.Id);
        var groups = new List<StoryGroup>();
        var finds = all && report.Reading is { } now
            ? now.Categories.Select(c => (c.Label, $"{c.Done}/{c.Total}", c.Done > 0))
            : report.Finds.Counts.Where(c => c.Found + c.Late > 0).Select(c => (c.Label, $"+{c.Found + c.Late}", true));
        groups.Add(new StoryGroup("Adventure",
            all ? section[Adventure].Said : Said(h.Finds.Value > 0 ? $"You found *{Plural(h.Finds.Value, "new thing", "new things")}*{(from is { } f1 && to is { } t1 && t1 > f1 ? $", and completion went from *{f1}%* to *{t1}%*" : "")}." : $"Nothing new found {In(period)}."),
            finds.Take(Chips).ToList(), new StoryDoor(Adventure, "Every list and find")));
        var fighting = section[Fighting].Rows;
        var bosses = fighting.Where(r => r.Group == "Bosses").ToList();
        var foes = fighting.Where(r => r.Group == "Foes" && r.Now > 0).ToList();
        var topFoe = fighting.Where(r => r.Group is "Bosses" or "Foes").Sum(r => r.Now ?? 0) == h.Foes.Value ? foes.FirstOrDefault() : null;
        groups.Add(new StoryGroup("Fighting",
            h.Foes.Value == 0 ? Said($"No foes defeated {In(period)}.") : Said($"*{Plural(h.Foes.Value, "foe", "foes")}* fell{(bosses.Count > 0 ? $", *{Plural(bosses.Count, "boss", "bosses")}* among them" : "")}{(topFoe is { } top ? $", and {top.Name} were the most common" : "")}."),
            bosses.Where(r => r.Now > 0).Concat(foes).Take(Chips).Select(r => (r.Name, N(r.Now ?? 0), true)).ToList(),
            new StoryDoor(Fighting, "Every foe and every death")));
        var used = section[Treasure].Rows.Where(r => r.Group == "Items used" && r.Now > 0).Take(Chips - 1).Select(r => (r.Name, N(r.Now ?? 0), true));
        groups.Add(new StoryGroup("Treasure",
            Said($"*{Plural(h.Rupees.Value, "rupee", "rupees")}* came in and *{N(report.Rupees.Spent)}* went out."),
            new[] { ("Rupees collected", $"+{N(h.Rupees.Value)}", h.Rupees.Value > 0) }.Concat(used).ToList(),
            new StoryDoor(Treasure, "Every rupee and item")));
        var places = section[Places].Rows.Where(r => r.Now > 0).ToList();
        groups.Add(new StoryGroup("Places", section[Places].Said,
            places.OrderByDescending(r => r.Tag is not null).ThenByDescending(r => r.Now).Take(Chips).Select(r => (r.Name, r.Tag is not null ? "new" : $"× {N(r.Now ?? 0)}", true)).ToList(),
            new StoryDoor(Places, "Every place")));

        var counts = new List<StoryCount>
        {
            new("Time played", h.Time.Value, previous?.Headline.Time.Value, Hours),
            new("Foes defeated", h.Foes.Value, previous?.Headline.Foes.Value, N),
            new("Deaths", h.Deaths.Value, previous?.Headline.Deaths.Value, N),
            new("Rupees collected", h.Rupees.Value, previous?.Headline.Rupees.Value, N),
            new("Finds", h.Finds.Value, previous?.Headline.Finds.Value, N),
            new("Medals earned", h.Medals.Value, previous?.Headline.Medals.Value, N),
            new("Days played", time.DaysPlayed, previous?.Time.DaysPlayed, N),
            new("Sessions", time.Sessions, previous?.Time.Sessions, N)
        };
        string countsOver;
        IReadOnlyList<(string, bool)> countsSaid;
        string? wasShort = null;
        if (previous is not null)
        {
            wasShort = previous.Period.Kind == PeriodKind.Month ? When.ShortMonth(previous.Period.Start) : When.Short(previous.Period.Start);
            countsOver = $"Beside {NowLabel(previous.Period)}";
            var judged = counts.Where(c => c.Was is > 0).Select(c => (c.Label, Ratio: c.Now / c.Was!.Value - 1)).ToList();
            var up = judged.Where(j => j.Ratio >= 0.05).MaxBy(j => j.Ratio);
            var down = judged.Where(j => j.Ratio <= -0.05).MinBy(j => j.Ratio);
            var runs = new List<(string, bool)> { ($"Your counts beside {NowLabel(previous.Period)}'s", false) };
            if (up.Label is not null || down.Label is not null)
            {
                runs.Add((", with ", false));
                if (up.Label is not null)
                    runs.Add(($"{Share(up.Ratio)} more {Lower(up.Label)}", true));
                if (up.Label is not null && down.Label is not null)
                    runs.Add((" and ", false));
                if (down.Label is not null)
                    runs.Add(($"{Share(-down.Ratio)} fewer {Lower(down.Label)}", true));
            }
            runs.Add((".", false));
            countsSaid = runs;
        }
        else
        {
            countsOver = all ? "The counts so far" : $"The counts {In(period)}";
            countsSaid = Said($"*{Plural(h.Foes.Value, "foe", "foes")}*, *{Plural(h.Deaths.Value, "death", "deaths")}* and *{Plural(h.Rupees.Value, "rupee", "rupees")}*{(all ? "" : $" over *{Plural(time.DaysPlayed, "day", "days")}* of play")}.");
        }

        return new PlayStory(over, title, Said(said), new StoryDoor(Days, all && time.Unit != BucketUnit.Day ? "Every week or month you played" : "Every day you played"),
            reachSaid, reach, groups, countsOver, countsSaid, counts, wasShort, Facts(report, section));
    }

    IReadOnlyList<StoryFact> Facts(PlayReport report, IReadOnlyDictionary<string, LedgerSection> sections)
    {
        var facts = new List<StoryFact>();
        var period = report.Period;
        var time = report.Time;
        var whole = period.Kind switch { PeriodKind.Month => $"{When.Month(period.Start)}'s", PeriodKind.Week => "the week's", _ => "your" };

        if (time.Total >= 600 && time.DaysPlayed >= 3 && time.Total >= report.Headline.Time.Value - 60)
        {
            var format = CultureInfo.CurrentCulture.DateTimeFormat;
            var first = (int)format.FirstDayOfWeek;
            var order = Enumerable.Range(0, 7).Select(i => (first + i) % 7).ToList();
            var top = order.MaxBy(d => time.Weekdays[d]);
            var share = time.Weekdays[top] / time.Total;
            if (share >= 0.25)
                facts.Add(new StoryFact("weekday", Said($"*{format.DayNames[top]}s* were your adventure days: *{Share(share)}* of {whole} time."),
                    order.Select(d => new FactBar(format.AbbreviatedDayNames[d], time.Weekdays[d], time.Weekdays[d] < 60 ? "–" : Hours(time.Weekdays[d]), d == top, false)).ToList(),
                    time.Weekdays.Max(), new StoryDoor(Days, sections[Days].Name == "Days" ? "Every day you played" : $"Every {sections[Days].Name.TrimEnd('s').ToLower(CultureInfo.CurrentCulture)}")));
        }

        var fates = report.DeathCauses.GroupBy(d => Fate(d.Key.Cause, d.Key.Reason, d.Key.Sub))
            .Select(g => (Fate: g.Key, Count: g.Sum(d => d.Count))).OrderByDescending(f => f.Count).ToList();
        if (fates.Count > 0 && (fates.Count == 1 || fates[0].Count > fates[1].Count))
            facts.Add(new StoryFact("fate", Said($"*{fates[0].Fate}* took you *{Plural(fates[0].Count, "time", "times")}*, more than anything else."),
                fates.Take(FactBars).Select((f, i) => new FactBar(f.Fate, f.Count, N(f.Count), i == 0, false)).ToList(), fates[0].Count,
                new StoryDoor(Fighting, "Every death")));

        var foesCovered = sections[Fighting].Rows.Where(r => r.Group is "Bosses" or "Foes").Sum(r => r.Now ?? 0) == report.Headline.Foes.Value;
        var foes = sections[Fighting].Rows.Where(r => r.Group == "Foes" && r.Now > 0).Take(FactBars).ToList();
        if (foesCovered && foes.Count > 1)
            facts.Add(new StoryFact("foe", Said($"*{foes[0].Name}* fell most often: *{N(foes[0].Now ?? 0)}*."),
                foes.Select((r, i) => new FactBar(r.Name, r.Now ?? 0, N(r.Now ?? 0), i == 0, false)).ToList(), foes[0].Now ?? 1,
                new StoryDoor(Fighting, "Every foe", foes[0].Key)));

        var songs = sections[Songs].Rows.Where(r => r.Group == "Songs" && r.Now > 0).Take(FactBars).ToList();
        if (songs.Count > 0)
            facts.Add(new StoryFact("song", Said($"You played *{songs[0].Name}* *{Plural(songs[0].Now ?? 0, "time", "times")}*, more than any other song."),
                songs.Select((r, i) => new FactBar(r.Name, r.Now ?? 0, N(r.Now ?? 0), i == 0, false)).ToList(), songs[0].Now ?? 1,
                new StoryDoor(Songs, "Every song", songs[0].Key)));

        if (!_hallVeiled && report.HallChanges.Where(c => c.Before is not null && c.After is not null).MaxBy(c => c.Before!.Value - c.After!.Value) is { } change)
        {
            var row = sections[Hall].Rows.FirstOrDefault(r => r.Key == $"hall:{change.Row}:{change.Time.Ticks}");
            facts.Add(new StoryFact("hall", Said($"*{HallName(change.Row)}* fell *{((change.Before!.Value - change.After!.Value) / 100.0).ToString("0.00", CultureInfo.CurrentCulture)} s* faster in the Hall than your old best."),
                new[]
                {
                    new FactBar($"Now · {When.Short(change.Time)}", change.After!.Value, HallRecords.Time(change.After.Value), true, false),
                    new FactBar("Before", change.Before.Value, HallRecords.Time(change.Before.Value), false, false)
                }, change.Before.Value, new StoryDoor(Hall, "Every Hall record", row?.Key)));
        }

        if (time.Unit == BucketUnit.Day && time.BusiestDay is { } busiest && time.DaysPlayed >= 2)
        {
            var days = sections[Days].Rows.OrderByDescending(r => r.Now).Take(FactBars).ToList();
            facts.Add(new StoryFact("busiest", Said($"*{Day(busiest)}* was your busiest day, with *{Hours(time.BusiestSeconds)}* played."),
                days.Select((r, i) => new FactBar(When.Short(r.Bucket!.Start), r.Now ?? 0, Hours(r.Now ?? 0), i == 0, false)).ToList(), days[0].Now ?? 1,
                new StoryDoor(Days, "Every day you played", days[0].Key)));
        }

        var places = sections[Places].Rows.Where(r => r.Now > 0).Take(FactBars).ToList();
        if (places.Count > 1)
            facts.Add(new StoryFact("place", Said($"You entered *{places[0].Name}* most often: *{Plural(places[0].Now ?? 0, "time", "times")}*."),
                places.Select((r, i) => new FactBar(r.Name, r.Now ?? 0, N(r.Now ?? 0), i == 0, false)).ToList(), places[0].Now ?? 1,
                new StoryDoor(Places, "Every place", places[0].Key)));

        var hours = time.Hours;
        var seen = hours.Sum();
        if (seen > 0)
        {
            var peak = Enumerable.Range(0, hours.Count).MaxBy(i => hours[i]);
            var top = Enumerable.Range(0, hours.Count).Where(i => hours[i] > 0).OrderByDescending(i => hours[i]).Take(FactBars).OrderBy(i => i).ToList();
            if (top.Count > 1)
                facts.Add(new StoryFact("hour", Said($"You play most around *{peak.ToString("00", CultureInfo.CurrentCulture)}:00*: *{Share(hours[peak] / (double)seen)}* of the play seen."),
                    top.Select(i => new FactBar($"{i.ToString("00", CultureInfo.CurrentCulture)}:00", hours[i], Share(hours[i] / (double)seen), i == peak, false)).ToList(), hours[peak],
                    new StoryDoor(Time, "Time and sessions")));
        }

        var spent = sections[Treasure].Rows.Where(r => r.Group == "Spent on" && r.Now > 0).Take(FactBars).ToList();
        if (spent.Count > 0 && report.Rupees.Spent > 0)
            facts.Add(new StoryFact("spent", Said($"Most of your rupees went to *{spent[0].Name}*: *{N(spent[0].Now ?? 0)}* of *{N(report.Rupees.Spent)}*."),
                spent.Select((r, i) => new FactBar(r.Name, r.Now ?? 0, N(r.Now ?? 0), i == 0, false)).ToList(), spent[0].Now ?? 1,
                new StoryDoor(Treasure, "Every rupee and item", spent[0].Key)));
        return facts;
    }

    string? LeadingFate(PlayReport report)
    {
        var fates = report.DeathCauses
            .GroupBy(d => Fate(d.Key.Cause, d.Key.Reason, d.Key.Sub))
            .Select(g => (Fate: g.Key, Count: g.Sum(d => d.Count)))
            .OrderByDescending(f => f.Count)
            .ToList();
        return fates.Count > 0 && (fates.Count == 1 || fates[0].Count > fates[1].Count) ? fates[0].Fate : null;
    }

    static readonly Dictionary<string, (string Words, string? Joiner)> Fates = new(StringComparer.Ordinal)
    {
        ["defeated"] = ("Being Defeated", "by"),
        ["burned"] = ("Going Up in Flames", null),
        ["drowned"] = ("Drowning", null),
        ["eaten"] = ("Being Eaten", "by"),
        ["picked up"] = ("Being Carried Off", "by"),
        ["blown up"] = ("Getting Blown Up", null),
        ["caught in an explosion"] = ("Getting Caught in Explosions", null),
        ["unequipped"] = ("Losing Your Gear", "to"),
        ["fell"] = ("Falling", null),
        ["fell into lava"] = ("Falling into Lava", null),
        ["crushed"] = ("Getting Crushed", null),
        ["crushed from above"] = ("Getting Crushed from Above", null),
        ["lost all hearts"] = ("Losing All Your Hearts", "to"),
        ["froze"] = ("Freezing Solid", null),
        ["removed"] = ("Vanishing", null),
        ["struck by lightning"] = ("Being Struck by Lightning", null),
        ["struck by light"] = ("Being Struck by Light", null),
        ["pulled into a whirlpool"] = ("Getting Pulled into Whirlpools", null),
        ["poisoned"] = ("Being Poisoned", null),
        ["sank in quicksand"] = ("Sinking in Quicksand", null),
        ["scorched"] = ("Getting Scorched", null),
        ["struck down"] = ("Being Struck Down", "by")
    };

    static readonly Dictionary<string, string> Hazards = new(StringComparer.Ordinal)
    {
        ["Fire"] = "Fire",
        ["Bomb"] = "Bombs",
        ["Arrow"] = "Arrows",
        ["Beam"] = "Beams",
        ["Shockwave"] = "Shockwaves"
    };

    string Fate(string cause, long reason, long sub)
    {
        if (cause == "Spike")
            return "Falling Victim to Traps";
        var words = HistoryWords.Reason(reason, sub, _log);
        if (!Fates.TryGetValue(words, out var fate))
            return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(words);
        if (fate.Joiner is null)
            return fate.Words;
        if (Hazards.TryGetValue(cause, out var hazard))
            return $"{fate.Words} {fate.Joiner} {hazard}";
        if (HistoryWords.IsRaw(cause) || HistoryWords.AttackKinds.Contains(cause) || cause is HistoryWords.External or HistoryWords.Internal)
            return fate.Words;
        return $"{fate.Words} {fate.Joiner} {HistoryWords.FoeName(cause, _names)}";
    }
}
