using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public sealed record HallChange(DateTime Time, string Row, long? Before, long? After);

public static class HallRows
{
    public const string FoePrefix = "foe:";
    public const string RushPrefix = "rush:";

    public static IReadOnlyDictionary<string, long> Of(IReadOnlyDictionary<string, string> values)
    {
        var records = new KeptRecords(DateTime.MinValue, values, false, false);
        var rows = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var foe in HallRecords.Order)
            if (records.Flag($"{HallRecords.TimeTrial}.{foe}.HaveRecordedTime") == true
                && records.Number($"{HallRecords.TimeTrial}.{foe}.BestTimeFrame") is { } frames)
                rows[FoePrefix + foe] = frames / 600;
        for (var i = 0; i < HallRecords.Slots.Length; i++)
        {
            var slot = HallRecords.Slots[i];
            if (HallRecords.Recorded(records, slot.Best, slot.Have) == true
                && records.Number(slot.Minute) is { } m && records.Number(slot.Second) is { } s && records.Number(slot.Hundredths) is { } c)
                rows[RushPrefix + (i + 1).ToString(CultureInfo.InvariantCulture)] = m * 6000 + s * 100 + c;
        }
        return rows;
    }
}

public sealed class RecordsLog
{
    readonly Logger _log;
    readonly string _path;
    readonly object _lock = new();
    List<HallChange>? _changes;
    bool _failed;

    public event Action<HallChange, IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>>? Logged;

    public RecordsLog(Logger log, string path)
    {
        _log = log;
        _path = path;
    }

    public void Take(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after, DateTime time)
    {
        try
        {
            if (before.Count == 0)
                return;
            var was = HallRows.Of(before);
            var now = HallRows.Of(after);
            var changes = now.Keys.Union(was.Keys)
                .Where(row => was.GetValueOrDefault(row, -1) != now.GetValueOrDefault(row, -1))
                .OrderBy(row => row, StringComparer.Ordinal)
                .Select(row => new HallChange(time, row, was.TryGetValue(row, out var b) ? b : null, now.TryGetValue(row, out var a) ? a : null))
                .ToList();
            if (changes.Count == 0)
                return;
            lock (_lock)
            {
                var kept = Loaded();
                Append(changes);
                kept.AddRange(changes);
            }
            foreach (var change in changes)
                Logged?.Invoke(change, before, after);
        }
        catch (Exception e)
        {
            if (_failed)
                return;
            _failed = true;
            _log.Write($"Records log: a Hall record change could not be logged: {e.GetType().Name}: {e.Message}");
        }
    }

    public IReadOnlyList<HallChange> Changes()
    {
        lock (_lock)
            return Loaded().ToArray();
    }

    List<HallChange> Loaded()
    {
        if (_changes is not null)
            return _changes;
        _changes = new List<HallChange>();
        var skipped = 0;
        try
        {
            if (File.Exists(_path))
                foreach (var text in File.ReadLines(_path))
                {
                    if (text.Length == 0)
                        continue;
                    try
                    {
                        var node = JsonNode.Parse(text)!.AsObject();
                        _changes.Add(new HallChange(
                            DateTime.Parse(node["time"]!.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime(),
                            node["row"]!.GetValue<string>(),
                            node["before"]?.GetValue<long>(),
                            node["after"]?.GetValue<long>()));
                    }
                    catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException)
                    {
                        skipped++;
                    }
                }
        }
        catch (Exception e)
        {
            _log.Write($"Records log: {_path} could not be read: {e.Message}");
        }
        if (skipped > 0)
            _log.Write($"Records log: {skipped} line{(skipped == 1 ? "" : "s")} of {_path} could not be read and {(skipped == 1 ? "is" : "are")} skipped");
        return _changes;
    }

    void Append(List<HallChange> changes)
    {
        var text = new StringBuilder();
        foreach (var change in changes)
            text.Append(new JsonObject
            {
                ["time"] = change.Time.ToString("O", CultureInfo.InvariantCulture),
                ["row"] = change.Row,
                ["before"] = change.Before,
                ["after"] = change.After
            }.ToJsonString()).Append('\n');
        var folder = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);
        File.AppendAllText(_path, text.ToString(), Encoding.UTF8);
        foreach (var change in changes)
            _log.Write($"Records log: {change.Row} {(change.Before is { } b ? HallRecords.Time(b) : "none")} → {(change.After is { } a ? HallRecords.Time(a) : "none")}");
    }
}
