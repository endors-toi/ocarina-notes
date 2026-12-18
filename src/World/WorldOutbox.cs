using System.Globalization;
using System.Text.Json.Nodes;
using Google.Protobuf;
using OcarinaNotes.Play;

namespace OcarinaNotes;

public sealed record WorldPending(IReadOnlyList<long> Ids, IReadOnlyList<Snapshot> Snapshots, IReadOnlyList<HallEvidence> Hall)
{
    public bool Empty => Ids.Count == 0;
}

public sealed class WorldOutbox
{
    readonly Logger _log;
    readonly string _path;
    readonly object _lock = new();
    readonly SortedSet<int> _percents = new();
    readonly Dictionary<string, long> _saveRows = new(StringComparer.Ordinal);
    readonly Dictionary<string, long> _sessionRows = new(StringComparer.Ordinal);
    readonly SortedDictionary<long, Snapshot> _snapshots = new();
    readonly SortedDictionary<long, HallEvidence> _hall = new();
    bool _saveSent;
    long _next = 1;

    public WorldOutbox(Logger log, string path)
    {
        _log = log;
        _path = path;
        Load();
    }

    public int? Highest
    {
        get
        {
            lock (_lock)
                return _percents.Count > 0 ? _percents.Max : null;
        }
    }

    public bool SaveSent
    {
        get
        {
            lock (_lock)
                return _saveSent;
        }
    }

    public IReadOnlyDictionary<string, long> SaveRows()
    {
        lock (_lock)
            return new Dictionary<string, long>(_saveRows, StringComparer.Ordinal);
    }

    public IReadOnlyDictionary<string, long> SessionRows()
    {
        lock (_lock)
            return new Dictionary<string, long>(_sessionRows, StringComparer.Ordinal);
    }

    public bool QueueSnapshot(Snapshot snapshot)
    {
        lock (_lock)
        {
            if (_percents.Count > 0 && snapshot.Percent <= _percents.Max)
                return false;
            _percents.Add((int)snapshot.Percent);
            _snapshots[_next++] = snapshot;
            Write();
        }
        return true;
    }

    public bool QueueEarlier(Snapshot snapshot)
    {
        lock (_lock)
        {
            if (!_percents.Add((int)snapshot.Percent))
                return false;
            _snapshots[_next++] = snapshot;
            Write();
        }
        return true;
    }

    public long QueueSession(HallEvidence? evidence, IReadOnlyDictionary<string, long> rows)
    {
        lock (_lock)
        {
            foreach (var (row, value) in rows)
                _sessionRows[row] = value;
            var id = 0L;
            if (evidence is not null)
                _hall[id = _next++] = evidence;
            Write();
            return id;
        }
    }

    public void QueueSave(HallEvidence? evidence, IReadOnlyDictionary<string, long> rows)
    {
        lock (_lock)
        {
            _saveSent = true;
            _saveRows.Clear();
            foreach (var (row, value) in rows)
                _saveRows[row] = value;
            if (evidence is not null)
                _hall[_next++] = evidence;
            Write();
        }
    }

    public bool Attach(long id, IEnumerable<ByteString> leaderboard)
    {
        lock (_lock)
        {
            if (!_hall.TryGetValue(id, out var evidence))
                return false;
            evidence.Leaderboard.AddRange(leaderboard);
            Write();
            return true;
        }
    }

    public WorldPending Pending()
    {
        lock (_lock)
            return new WorldPending(
                _snapshots.Keys.Concat(_hall.Keys).ToArray(),
                _snapshots.Values.Select(s => s.Clone()).ToArray(),
                _hall.Values.Select(h => h.Clone()).ToArray());
    }

    public void Sent(WorldPending pending)
    {
        lock (_lock)
        {
            foreach (var id in pending.Ids)
            {
                _snapshots.Remove(id);
                _hall.Remove(id);
            }
            Write();
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _percents.Clear();
            _saveRows.Clear();
            _sessionRows.Clear();
            _snapshots.Clear();
            _hall.Clear();
            _saveSent = false;
            Write();
        }
    }

    void Load()
    {
        try
        {
            if (!File.Exists(_path))
                return;
            var node = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
            foreach (var p in node["percents"]?.AsArray() ?? [])
                _percents.Add(p!.GetValue<int>());
            foreach (var (row, value) in node["save_rows"]?.AsObject() ?? [])
                _saveRows[row] = value!.GetValue<long>();
            foreach (var (row, value) in node["session_rows"]?.AsObject() ?? [])
                _sessionRows[row] = value!.GetValue<long>();
            _saveSent = node["save_sent"]?.GetValue<bool>() ?? false;
            _next = node["next"]?.GetValue<long>() ?? 1;
            foreach (var item in node["snapshots"]?.AsArray() ?? [])
                _snapshots[item!["id"]!.GetValue<long>()] = Snapshot.Parser.ParseFrom(Convert.FromBase64String(item["data"]!.GetValue<string>()));
            foreach (var item in node["hall"]?.AsArray() ?? [])
                _hall[item!["id"]!.GetValue<long>()] = HallEvidence.Parser.ParseFrom(Convert.FromBase64String(item["data"]!.GetValue<string>()));
            var known = _snapshots.Keys.Concat(_hall.Keys).DefaultIfEmpty(0).Max();
            if (_next <= known)
                _next = known + 1;
        }
        catch (Exception e)
        {
            _log.Write($"World: the outbox {_path} could not be read and starts empty: {e.Message}");
        }
    }

    void Write()
    {
        var record = new JsonObject
        {
            ["percents"] = new JsonArray(_percents.Select(p => (JsonNode)p).ToArray()),
            ["save_sent"] = _saveSent,
            ["save_rows"] = Rows(_saveRows),
            ["session_rows"] = Rows(_sessionRows),
            ["next"] = _next,
            ["snapshots"] = Items(_snapshots.Select(s => (s.Key, (IMessage)s.Value))),
            ["hall"] = Items(_hall.Select(h => (h.Key, (IMessage)h.Value)))
        };
        try
        {
            AtomicFile.WriteUnique(_path, record.ToJsonString());
        }
        catch (Exception e)
        {
            _log.Write($"World: the outbox could not be kept: {e.Message}");
        }
    }

    static JsonObject Rows(Dictionary<string, long> rows)
    {
        var o = new JsonObject();
        foreach (var (row, value) in rows.OrderBy(r => r.Key, StringComparer.Ordinal))
            o[row] = value;
        return o;
    }

    static JsonArray Items(IEnumerable<(long Id, IMessage Message)> items) =>
        new(items.Select(i => (JsonNode)new JsonObject
        {
            ["id"] = i.Id,
            ["data"] = Convert.ToBase64String(i.Message.ToByteArray())
        }).ToArray());

    public override string ToString()
    {
        lock (_lock)
            return string.Create(CultureInfo.InvariantCulture, $"{_snapshots.Count} snapshot(s) and {_hall.Count} piece(s) of Hall evidence pending");
    }
}
