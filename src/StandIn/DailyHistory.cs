using System.Globalization;
using System.Text;
using System.Text.Json;
using OcarinaNotes.Npln.Common;

namespace OcarinaNotes;

public sealed record HistoryRow(DateTime Time, int Type, uint H1, uint H2, long I1, long I2, long Secs);

public sealed class DailyHistory
{
    const string Clock = "ShortPeriodExperienceSec";
    const string Times = "SPExHistoryTimeSecs";
    const string Types = "SPExHistoryTypes";
    const string Names1 = "SPExHistoryNameHashes1";
    const string Names2 = "SPExHistoryNameHashes2";
    const string Values1 = "SPExHistoryValueInt1";
    const string Values2 = "SPExHistoryValueInt2";
    const string DayFormat = "yyyy-MM-dd";

    readonly Logger _log;
    readonly object _lock = new();
    readonly HashSet<string> _findings = new(StringComparer.Ordinal);
    long _kept;

    public event Action<DateTime>? Changed;

    public DailyHistory(Logger log) => _log = log;

    public long Kept => Interlocked.Read(ref _kept);

    public static string FileFor(DateTime day) => Path.Combine(DataDir.History, day.ToString(DayFormat, CultureInfo.InvariantCulture) + ".jsonl");

    public static IReadOnlyList<DateTime> Days()
    {
        try
        {
            if (!Directory.Exists(DataDir.History))
                return Array.Empty<DateTime>();
            return Directory.EnumerateFiles(DataDir.History, "*.jsonl")
                .Select(f => DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : (DateTime?)null)
                .OfType<DateTime>()
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<DateTime>();
        }
    }

    public static IReadOnlyList<HistoryRow> Read(DateTime day, out int skipped)
    {
        var rows = new List<HistoryRow>();
        skipped = 0;
        var path = FileFor(day);
        if (!File.Exists(path))
            return rows;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0)
                continue;
            try
            {
                using var json = JsonDocument.Parse(line);
                var root = json.RootElement;
                rows.Add(new HistoryRow(
                    DateTime.Parse(root.GetProperty("time").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime(),
                    root.GetProperty("type").GetInt32(),
                    root.GetProperty("h1").GetUInt32(),
                    root.GetProperty("h2").GetUInt32(),
                    root.GetProperty("i1").GetInt64(),
                    root.GetProperty("i2").GetInt64(),
                    root.GetProperty("secs").GetInt64()));
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
            {
                skipped++;
            }
        }
        return rows;
    }

    public void Take(MapValue fields, DateTime arrival)
    {
        try
        {
            if (!fields.Fields.ContainsKey(Types))
                return;
            if (Integer(fields, Clock) is not { } clock)
            {
                Finding("clock", $"a history frame carries no integer {Clock}; its entries are not kept");
                return;
            }
            var lists = new[] { Times, Types, Names1, Names2, Values1, Values2 }.Select(k => Integers(fields, k)).ToArray();
            if (lists.Any(l => l is null))
            {
                Finding("lists", $"a history frame lacks one of its six integer lists; its entries are not kept");
                return;
            }
            var count = lists[1]!.Count;
            if (lists.Any(l => l!.Count != count))
            {
                Finding("lengths", $"a history frame's six lists differ in length ({string.Join(", ", lists.Select(l => l!.Count))}); its entries are not kept");
                return;
            }
            var rows = new List<HistoryRow>(count);
            for (var i = 0; i < count; i++)
            {
                var secs = lists[0]![i];
                rows.Add(new HistoryRow(
                    arrival - TimeSpan.FromSeconds(clock - secs),
                    (int)lists[1]![i],
                    unchecked((uint)lists[2]![i]),
                    unchecked((uint)lists[3]![i]),
                    lists[4]![i],
                    lists[5]![i],
                    secs));
            }
            Write(rows);
        }
        catch (Exception e)
        {
            Finding("take", $"a history frame could not be kept: {e.GetType().Name}: {e.Message}");
        }
    }

    void Write(List<HistoryRow> rows)
    {
        var days = new HashSet<DateTime>();
        lock (_lock)
        {
            try
            {
                Directory.CreateDirectory(DataDir.History);
                foreach (var day in rows.GroupBy(r => r.Time.Date))
                {
                    var text = new StringBuilder();
                    foreach (var row in day)
                        text.Append(JsonSerializer.Serialize(new
                        {
                            time = row.Time.ToString("O", CultureInfo.InvariantCulture),
                            type = row.Type,
                            h1 = row.H1,
                            h2 = row.H2,
                            i1 = row.I1,
                            i2 = row.I2,
                            secs = row.Secs
                        })).Append('\n');
                    File.AppendAllText(FileFor(day.Key), text.ToString());
                    days.Add(day.Key);
                    if (Interlocked.Add(ref _kept, day.Count()) == day.Count())
                        _log.Write($"History: the first {day.Count()} live entr{(day.Count() == 1 ? "y" : "ies")} of this run kept under {day.Key.ToString(DayFormat, CultureInfo.InvariantCulture)}");
                }
            }
            catch (Exception e)
            {
                Finding("write", $"the day's history could not be written ({e.GetType().Name}: {e.Message}); entries that cannot be written are dropped");
            }
        }
        foreach (var day in days)
        {
            try
            {
                Changed?.Invoke(day);
            }
            catch (Exception e)
            {
                Finding("changed", $"showing the day's history failed: {e.GetType().Name}: {e.Message}");
            }
        }
    }

    static long? Integer(MapValue fields, string key) =>
        fields.Fields.TryGetValue(key, out var value) && value.ValueTypeCase == Value.ValueTypeOneofCase.IntegerValue ? value.IntegerValue : null;

    static List<long>? Integers(MapValue fields, string key)
    {
        if (!fields.Fields.TryGetValue(key, out var value) || value.ValueTypeCase != Value.ValueTypeOneofCase.ArrayValue)
            return null;
        var list = new List<long>(value.ArrayValue.Values.Count);
        foreach (var item in value.ArrayValue.Values)
        {
            if (item.ValueTypeCase != Value.ValueTypeOneofCase.IntegerValue)
                return null;
            list.Add(item.IntegerValue);
        }
        return list;
    }

    void Finding(string key, string what)
    {
        lock (_findings)
            if (!_findings.Add(key))
                return;
        _log.Write($"History: {what}");
    }
}
