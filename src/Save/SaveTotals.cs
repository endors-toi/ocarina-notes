using System.Globalization;
using System.Text;
using System.Text.Json;

namespace OcarinaNotes;

public sealed record TotalsReading(DateTime Saved, string Slot, IReadOnlyDictionary<string, long> Values)
{
    public TotalsReading? Parent { get; init; }
}

public sealed class SaveTotals : IDisposable
{
    readonly Logger _log;
    readonly LiveSave _live;
    readonly string _path;
    readonly object _lock = new();
    readonly Func<DateTime, bool>? _behind;
    readonly HashSet<string> _findings = new(StringComparer.Ordinal);
    TotalsReading? _current;
    List<TotalsReading>? _logged;

    public event Action? Changed;

    public Func<SaveSlot, IReadOnlyDictionary<string, long>, TotalsReading?>? ParentOf { get; set; }

    public Func<uint?>? PlayId { get; }

    public SaveTotals(Logger log, LiveSave live, string? path = null, Func<uint?>? playId = null, Func<DateTime, bool>? behind = null)
    {
        PlayId = playId;
        _behind = behind;
        _log = log;
        _live = live;
        _path = path ?? DataDir.Totals;
        live.Changed += Take;
        if (live.Current is { } set)
            Take(set);
    }

    public TotalsReading? Current
    {
        get
        {
            lock (_lock)
                return _current;
        }
    }

    public IReadOnlyList<TotalsReading> Log()
    {
        lock (_lock)
            return Loaded().ToArray();
    }

    public void Refresh() => _live.Refresh();

    void Take(SaveSet set)
    {
        try
        {
            if (Newest(set) is not { } reading)
                return;
            bool changed;
            lock (_lock)
            {
                changed = _current is null || _current.Saved != reading.Saved || _current.Slot != reading.Slot;
                _current = reading;
                var logged = Loaded();
                if (_behind?.Invoke(reading.Saved) != true && (logged.Count == 0 || logged[^1].Saved != reading.Saved))
                {
                    if (set.Slot(reading.Slot) is { } slot && ParentOf?.Invoke(slot, reading.Values) is { } parent)
                        reading = reading with { Parent = parent with { Parent = null } };
                    Append(reading);
                    logged.Add(reading);
                    changed = true;
                }
            }
            if (changed)
                Changed?.Invoke();
        }
        catch (Exception e)
        {
            Finding("read", $"the saves could not be read: {e.GetType().Name}: {e.Message}");
        }
    }

    TotalsReading? Newest(SaveSet set)
    {
        var mine = PlayId?.Invoke();
        var dated = set.Slots.Where(s => s.Saved is not null && (mine is null || s.PlayId == mine)).OrderByDescending(s => s.Saved).ToList();
        if (dated.Count == 0)
        {
            Finding("no-slot:" + set.Folder, $"no save slot under {set.Folder} has a readable caption; the game's totals are not read");
            return null;
        }
        foreach (var slot in dated)
        {
            if (slot.Totals() is { } values)
                return new TotalsReading(slot.Saved!.Value, slot.Name, values);
            Finding("leaf:" + slot.Name + slot.MissingTotal(), $"{slot.Name}{Path.DirectorySeparatorChar}{SaveSlot.ProgressFile} holds no {slot.MissingTotal()}; its slot is skipped");
        }
        return null;
    }

    List<TotalsReading> Loaded()
    {
        if (_logged is not null)
            return _logged;
        _logged = new List<TotalsReading>();
        var skipped = 0;
        try
        {
            if (File.Exists(_path))
                foreach (var line in File.ReadLines(_path))
                {
                    if (line.Length == 0)
                        continue;
                    try
                    {
                        using var json = JsonDocument.Parse(line);
                        var root = json.RootElement;
                        var values = new Dictionary<string, long>(StringComparer.Ordinal);
                        foreach (var value in root.GetProperty("values").EnumerateObject())
                            values[value.Name] = value.Value.GetInt64();
                        _logged.Add(Reading(root) with { Parent = root.TryGetProperty("parent", out var parent) ? Reading(parent) : null });
                    }
                    catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
                    {
                        skipped++;
                    }
                }
        }
        catch (Exception e)
        {
            Finding("log-read", $"{_path} could not be read: {e.Message}");
        }
        if (skipped > 0)
            _log.Write($"Save totals: {skipped} line{(skipped == 1 ? "" : "s")} of {_path} could not be read and {(skipped == 1 ? "is" : "are")} skipped");
        _logged.Sort((a, b) => a.Saved.CompareTo(b.Saved));
        return _logged;
    }

    static TotalsReading Reading(JsonElement element)
    {
        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var value in element.GetProperty("values").EnumerateObject())
            values[value.Name] = value.Value.GetInt64();
        return new TotalsReading(
            DateTime.Parse(element.GetProperty("saved").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime(),
            element.GetProperty("slot").GetString() ?? "",
            values);
    }

    void Append(TotalsReading reading)
    {
        try
        {
            var folder = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);
            var line = reading.Parent is { } parent
                ? JsonSerializer.Serialize(new
                {
                    saved = reading.Saved.ToString("O", CultureInfo.InvariantCulture),
                    slot = reading.Slot,
                    values = reading.Values,
                    parent = new { saved = parent.Saved.ToString("O", CultureInfo.InvariantCulture), slot = parent.Slot, values = parent.Values }
                })
                : JsonSerializer.Serialize(new
                {
                    saved = reading.Saved.ToString("O", CultureInfo.InvariantCulture),
                    slot = reading.Slot,
                    values = reading.Values
                });
            File.AppendAllText(_path, line + "\n", Encoding.UTF8);
            _log.Write($"Save totals: {reading.Slot} saved {reading.Saved.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} read and logged"
                + (reading.Parent is { } from ? $", continuing {from.Slot} saved {from.Saved.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}" : ", its parent unknown"));
        }
        catch (Exception e)
        {
            Finding("log-write", $"{_path} could not be written: {e.Message}");
        }
    }

    public static long Increase(IReadOnlyList<TotalsReading> log, string counter, DateTime start, DateTime end)
    {
        long sum = 0;
        for (var i = 0; i < log.Count; i++)
        {
            if (log[i].Saved < start || log[i].Saved >= end || ParentAt(log, i) is not { } parent)
                continue;
            if (parent.Values.TryGetValue(counter, out var a) && log[i].Values.TryGetValue(counter, out var b) && b > a)
                sum += b - a;
        }
        return sum;
    }

    public static TotalsReading? ParentAt(IReadOnlyList<TotalsReading> log, int index)
    {
        var reading = log[index];
        if (reading.Parent is { } parent)
            return parent;
        for (var j = index - 1; j >= 0; j--)
            if (log[j].Values.All(v => reading.Values.TryGetValue(v.Key, out var mine) && v.Value <= mine))
                return log[j];
        return null;
    }

    public static bool Covers(IReadOnlyList<TotalsReading> log, DateTime start, DateTime end)
    {
        for (var i = 0; i < log.Count; i++)
            if (log[i].Saved >= start && log[i].Saved < end && ParentAt(log, i) is not null)
                return true;
        return false;
    }

    void Finding(string key, string what)
    {
        lock (_findings)
            if (!_findings.Add(key))
                return;
        _log.Write($"Save totals: {what}");
    }

    public void Dispose() => _live.Changed -= Take;
}
