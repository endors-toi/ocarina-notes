using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public sealed record FindCount(string Label, int Found, int Late);

public sealed class ProgressLog
{
    readonly Logger _log;
    readonly string _path;
    readonly object _lock = new();
    List<Line>? _lines;
    bool _failed;

    sealed record Line(DateTime Time, bool Snapshot, bool Late, IReadOnlyDictionary<string, byte[]>? Lists, IReadOnlyDictionary<string, int[]>? Bits);

    public ProgressLog(Logger log, string path)
    {
        _log = log;
        _path = path;
    }

    public void Take(KeptProgress? before, KeptProgress after)
    {
        try
        {
            lock (_lock)
            {
                var lines = Loaded();
                var line = lines.Count == 0 || before is null || Fell(before, after)
                    ? new Line(after.Time, true, false, after.Lists.ToDictionary(l => l.Key, l => l.Value, StringComparer.Ordinal), null)
                    : Newly(before, after) is { Count: > 0 } bits
                        ? new Line(after.Time, false, !before.ThisRun, null, bits)
                        : null;
                if (line is null)
                    return;
                Append(line);
                lines.Add(line);
            }
        }
        catch (Exception e)
        {
            if (_failed)
                return;
            _failed = true;
            _log.Write($"Progress log: a progress report could not be logged: {e.GetType().Name}: {e.Message}");
        }
    }

    static bool Fell(KeptProgress before, KeptProgress after)
    {
        foreach (var (key, now) in after.Lists)
        {
            if (!before.Lists.TryGetValue(key, out var was) || was.Length != now.Length)
                return true;
            for (var i = 0; i < now.Length; i++)
                if ((was[i] & ~now[i]) != 0)
                    return true;
        }
        return false;
    }

    static Dictionary<string, int[]> Newly(KeptProgress before, KeptProgress after)
    {
        var bits = new Dictionary<string, int[]>(StringComparer.Ordinal);
        foreach (var (key, now) in after.Lists)
        {
            var was = before.Lists[key];
            var set = new List<int>();
            for (var i = 0; i < now.Length; i++)
            {
                var added = now[i] & ~was[i];
                for (var b = 0; b < 8; b++)
                    if (((added >> b) & 1) == 1)
                        set.Add(i * 8 + b);
            }
            if (set.Count > 0)
                bits[key] = set.ToArray();
        }
        return bits;
    }

    public IEnumerable<(DateTime Time, IReadOnlyDictionary<string, byte[]> Lists)> Replay()
    {
        Line[] lines;
        lock (_lock)
            lines = Loaded().ToArray();
        var state = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            if (line.Snapshot)
            {
                state.Clear();
                foreach (var (key, bytes) in line.Lists!)
                    state[key] = (byte[])bytes.Clone();
            }
            else
                foreach (var (key, set) in line.Bits!)
                {
                    if (!state.TryGetValue(key, out var bytes))
                        continue;
                    foreach (var bit in set)
                        if (bit >> 3 < bytes.Length)
                            bytes[bit >> 3] |= (byte)(1 << (bit & 7));
                }
            yield return (line.Time, state.ToDictionary(s => s.Key, s => (byte[])s.Value.Clone(), StringComparer.Ordinal));
        }
    }

    public DateTime? First()
    {
        lock (_lock)
            return Loaded().Count > 0 ? Loaded()[0].Time : null;
    }

    public IReadOnlyList<FindCount> Finds(DateTime start, DateTime end)
    {
        var found = new int[GameProgress.Labels.Count];
        var late = new int[GameProgress.Labels.Count];
        var ever = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        lock (_lock)
            foreach (var line in Loaded())
            {
                if (line.Time >= end)
                    continue;
                if (line.Snapshot)
                {
                    foreach (var (key, bytes) in line.Lists!)
                    {
                        var known = Known(ever, key);
                        for (var bit = 0; bit < bytes.Length * 8; bit++)
                            if ((bytes[bit >> 3] >> (bit & 7) & 1) == 1)
                                known.Add(bit);
                    }
                    continue;
                }
                foreach (var (key, set) in line.Bits!)
                {
                    var known = Known(ever, key);
                    foreach (var bit in set)
                        if (known.Add(bit) && line.Time >= start && GameProgress.CategoryOf(key, bit) is >= 0 and var category)
                        {
                            if (line.Late)
                                late[category]++;
                            else
                                found[category]++;
                        }
                }
            }
        return GameProgress.Labels.Select((label, i) => new FindCount(label, found[i], late[i])).ToArray();
    }

    static HashSet<int> Known(Dictionary<string, HashSet<int>> ever, string key)
    {
        if (!ever.TryGetValue(key, out var known))
            ever[key] = known = new HashSet<int>();
        return known;
    }

    List<Line> Loaded()
    {
        if (_lines is not null)
            return _lines;
        _lines = new List<Line>();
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
                        var time = DateTime.Parse(node["time"]!.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime();
                        if (node["kind"]!.GetValue<string>() == "snapshot")
                        {
                            var lists = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                            foreach (var (key, value) in node["lists"]!.AsObject())
                                lists[key] = Convert.FromBase64String(value!.GetValue<string>());
                            _lines.Add(new Line(time, true, false, lists, null));
                        }
                        else
                        {
                            var bits = new Dictionary<string, int[]>(StringComparer.Ordinal);
                            foreach (var (key, value) in node["bits"]!.AsObject())
                                bits[key] = value!.AsArray().Select(b => b!.GetValue<int>()).ToArray();
                            _lines.Add(new Line(time, false, node["late"]?.GetValue<bool>() == true, null, bits));
                        }
                    }
                    catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException)
                    {
                        skipped++;
                    }
                }
        }
        catch (Exception e)
        {
            _log.Write($"Progress log: {_path} could not be read: {e.Message}");
        }
        if (skipped > 0)
            _log.Write($"Progress log: {skipped} line{(skipped == 1 ? "" : "s")} of {_path} could not be read and {(skipped == 1 ? "is" : "are")} skipped");
        return _lines;
    }

    void Append(Line line)
    {
        var node = new JsonObject { ["time"] = line.Time.ToString("O", CultureInfo.InvariantCulture), ["kind"] = line.Snapshot ? "snapshot" : "set" };
        if (line.Snapshot)
        {
            var lists = new JsonObject();
            foreach (var (key, bytes) in line.Lists!.OrderBy(l => l.Key, StringComparer.Ordinal))
                lists[key] = Convert.ToBase64String(bytes);
            node["lists"] = lists;
        }
        else
        {
            if (line.Late)
                node["late"] = true;
            var bits = new JsonObject();
            foreach (var (key, set) in line.Bits!.OrderBy(b => b.Key, StringComparer.Ordinal))
                bits[key] = new JsonArray(set.Select(b => (JsonNode)b).ToArray());
            node["bits"] = bits;
        }
        var folder = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);
        File.AppendAllText(_path, node.ToJsonString() + "\n", Encoding.UTF8);
    }
}
