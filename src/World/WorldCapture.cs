using System.Globalization;
using Google.Protobuf;
using OcarinaNotes.Play;

namespace OcarinaNotes;

public sealed class WorldCapture : IDisposable
{
    static readonly string[] HallPrefixes = { "DreamWorld_", "DreamBossStage_" };
    static readonly TimeSpan ReadsKept = TimeSpan.FromHours(24);
    static readonly TimeSpan ScoresHeld = TimeSpan.FromSeconds(25);
    static readonly uint Museum = Murmur3.Hash("EnemyMuseum");
    const int StageChange = 25;

    readonly Logger _log;
    readonly Func<bool> _on;
    readonly MapSync _sync;
    readonly NplnServices _services;
    readonly GameData _data;
    readonly WorldOutbox _outbox;
    readonly Func<RunInfo?> _run;
    readonly Func<IReadOnlyList<SaveSlot>> _states;
    readonly object _lock = new();
    readonly List<DateTime> _reads = new();
    readonly List<(DateTime Time, ByteString Body)> _held = new();
    (long Id, DateTime Time, IReadOnlyDictionary<string, string> After)? _last;
    string? _checkedSlot;
    bool _failed;

    public event Action? Queued;

    public WorldCapture(Logger log, Func<bool> on, MapSync sync, NplnServices services, GameData data, WorldOutbox outbox, Func<RunInfo?> run, Func<IReadOnlyList<SaveSlot>> states)
    {
        _log = log;
        _on = on;
        _sync = sync;
        _services = services;
        _data = data;
        _outbox = outbox;
        _run = run;
        _states = states;
        services.GameSettingsServed += SettingsRead;
        services.ScoreRegistered += ScoreRegistered;
        sync.Game.RecordsLog.Logged += RecordLogged;
        sync.Game.Changed += GameChanged;
    }

    public WorldOutbox Outbox => _outbox;

    public IReadOnlyList<SaveSlot> States() => _states();

    public void Start()
    {
        lock (_lock)
            _checkedSlot = null;
        Guard("turning on", Follow);
    }

    public void RunDecided()
    {
        if (!_on())
            return;
        Guard("following the run's kind", Follow);
    }

    void Follow()
    {
        if (_run() is null)
            return;
        Snapshot();
        SaveRows();
        Backfill();
    }

    bool Open => _run() is not null;

    void Backfill()
    {
        if (_data.Current is not { } table)
            return;
        var states = _states().Where(s => s.Saved is not null).ToList();
        if (states.Count == 0)
            return;
        var readings = states
            .Select(s => (Slot: s, Lists: SaveProgress.Of(s, table)))
            .Select(r => (r.Slot, r.Lists, Reading: GameProgress.Of(r.Slot.Saved!.Value, key => r.Lists.Lists.GetValueOrDefault(key))))
            .ToList();
        var top = readings.MaxBy(r => r.Slot.Saved!.Value).Reading.Percent;
        var queued = new List<int>();
        foreach (var group in readings.Where(r => r.Reading.Percent < top && r.Reading.Categories.Any(c => c.Done > 0)).GroupBy(r => r.Reading.Percent).OrderBy(g => g.Key))
        {
            var (slot, lists, reading) = group.MinBy(r => r.Slot.Saved!.Value);
            var raw = MapSync.ListKeys.Where(lists.Lists.ContainsKey).Select(key => new KeyValuePair<string, byte[]>(key, lists.Lists[key])).ToList();
            var totals = slot.Totals() is { } values ? new TotalsReading(slot.Saved!.Value, slot.Name, values) : null;
            if (_outbox.QueueEarlier(PlayRecord.Snapshot(reading.Percent, slot.Saved!.Value, slot.Hash, false, raw, totals)))
                queued.Add(reading.Percent);
        }
        _log.Write($"World: backfill over {states.Count} state(s) of this playthrough below {top}%: {(queued.Count == 0 ? "nothing new" : $"{string.Join(", ", queued.Select(p => $"{p}%"))} queued, each at its own save time")}");
        if (queued.Count > 0)
            Queued?.Invoke();
    }

    public void Stop()
    {
        lock (_lock)
        {
            _reads.Clear();
            _held.Clear();
            _last = null;
            _checkedSlot = null;
        }
    }

    void GameChanged()
    {
        if (!_on())
            return;
        Guard("following the game", () =>
        {
            Snapshot();
            SaveRows();
        });
    }

    void Snapshot()
    {
        if (!Open || GameProgress.Lists(_sync) is not { } lists || _sync.Game.Slot is not { } slot)
            return;
        var reading = GameProgress.Of(lists.Time, lists.List);
        if (reading.Categories.All(c => c.Done == 0))
            return;
        var percent = reading.Percent;
        if (_outbox.Highest is { } highest && percent <= highest)
            return;
        var raw = new List<KeyValuePair<string, byte[]>>();
        foreach (var key in MapSync.ListKeys)
            if (lists.List(key) is { } bytes)
                raw.Add(new KeyValuePair<string, byte[]>(key, bytes));
        var snapshot = PlayRecord.Snapshot(percent, lists.Kept ? slot.Saved ?? DateTime.Now : DateTime.Now, slot.Hash, !lists.Kept, raw, _sync.Game.Totals);
        if (!_outbox.QueueSnapshot(snapshot))
            return;
        _log.Write($"World: a snapshot at {percent}% is queued ({(lists.Kept ? "from the save" : "from the session")}, {slot.Name})");
        Queued?.Invoke();
    }

    void SaveRows()
    {
        if (!Open || _sync.Game.Slot is not { } slot || _data.Current is not { } table)
            return;
        lock (_lock)
        {
            if (_checkedSlot == slot.Hash)
                return;
            _checkedSlot = slot.Hash;
        }
        var values = SaveProgress.Records(slot, table);
        var rows = HallRows.Of(values);
        var sent = _outbox.SaveRows();
        var witnessed = _outbox.SessionRows();
        var fresh = rows.Where(r => (!sent.TryGetValue(r.Key, out var was) || r.Value < was)
            && !(witnessed.TryGetValue(r.Key, out var seen) && seen == r.Value)).Select(r => r.Key).ToList();
        if (_outbox.SaveSent && fresh.Count == 0)
            return;
        var merged = new Dictionary<string, long>(sent, StringComparer.Ordinal);
        foreach (var (row, value) in rows)
            if (!merged.TryGetValue(row, out var was) || value < was)
                merged[row] = value;
        if (rows.Count == 0 || fresh.Count == 0)
        {
            _outbox.QueueSave(null, merged);
            return;
        }
        var evidence = new HallEvidence
        {
            Time = PlayRecord.Stamp(DateTime.Now),
            SlotHash = slot.Hash,
            Source = Source.Save
        };
        foreach (var (name, value) in values)
            if (IsHall(name))
                evidence.After[name] = value;
        AddTotals(evidence);
        _outbox.QueueSave(evidence, merged);
        _log.Write($"World: the save's Hall records are queued as save-only evidence ({string.Join(", ", fresh)}; {slot.Name})");
        Queued?.Invoke();
    }

    void SettingsRead(DateTime time)
    {
        if (!_on())
            return;
        lock (_lock)
        {
            _reads.Add(time);
            _reads.RemoveAll(t => t < time - ReadsKept);
        }
    }

    void ScoreRegistered(DateTime time, ByteString body)
    {
        if (!_on())
            return;
        Guard("keeping the game's score", () =>
        {
            long? to = null;
            lock (_lock)
            {
                if (_last is { } last && time - last.Time <= ScoresHeld)
                    to = last.Id;
                else
                {
                    _held.Add((time, body));
                    _held.RemoveAll(h => h.Time < time - ScoresHeld);
                }
            }
            if (to is { } id && _outbox.Attach(id, [body]))
                _log.Write("World: the game's own score joins the Hall evidence it accompanies");
        });
    }

    void RecordLogged(HallChange change, IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after)
    {
        if (!_on() || !Open || change.After is not { } value)
            return;
        Guard("keeping a Hall record", () =>
        {
            List<ByteString> scores;
            lock (_lock)
            {
                if (_last is { } last && ReferenceEquals(last.After, after))
                {
                    _outbox.QueueSession(null, new Dictionary<string, long> { [change.Row] = value });
                    return;
                }
                _held.RemoveAll(h => h.Time < change.Time - ScoresHeld);
                scores = _held.Select(h => h.Body).ToList();
                _held.Clear();
            }
            var start = TrailStart(change.Time, _sync.Game.LoadedAt, out var rows);
            var evidence = new HallEvidence
            {
                Time = PlayRecord.Stamp(change.Time),
                SlotHash = _sync.Game.Slot?.Hash ?? "",
                Source = Source.Session
            };
            foreach (var (name, text) in before)
                if (IsHall(name))
                    evidence.Before[name] = text;
            foreach (var (name, text) in after)
                if (IsHall(name))
                    evidence.After[name] = text;
            evidence.History.AddRange(rows.Where(r => r.Time >= start && r.Time <= change.Time).Select(PlayRecord.History));
            lock (_lock)
                evidence.SettingsReads.AddRange(_reads.Where(t => t >= start && t <= change.Time).Select(PlayRecord.Stamp));
            evidence.Leaderboard.AddRange(scores);
            AddTotals(evidence);
            var id = _outbox.QueueSession(evidence, new Dictionary<string, long> { [change.Row] = value });
            lock (_lock)
                _last = (id, change.Time, after);
            _log.Write(string.Create(CultureInfo.InvariantCulture,
                $"World: the Hall record {change.Row} is queued as witnessed evidence, with {evidence.History.Count} history row(s), {evidence.SettingsReads.Count} settings read(s) and {evidence.Leaderboard.Count} of the game's own score(s) since {start:HH:mm:ss}"));
            Queued?.Invoke();
        });
    }

    static DateTime TrailStart(DateTime change, DateTime? loaded, out List<HistoryRow> rows)
    {
        rows = new List<HistoryRow>();
        foreach (var day in new[] { change.Date.AddDays(-1), change.Date })
            rows.AddRange(DailyHistory.Read(day, out _).Where(r => !r.FromSave));
        rows.Sort((a, b) => a.Time.CompareTo(b.Time));
        var left = rows.LastOrDefault(r => r.Type == StageChange && r.H1 == Museum && r.Time <= change);
        var bounds = new[] { left?.Time, loaded is { } load && load <= change ? load : null }.OfType<DateTime>().ToList();
        return bounds.Count > 0 ? bounds.Max() : rows.FirstOrDefault()?.Time ?? change;
    }

    static bool IsHall(string name) => HallPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal));

    void AddTotals(HallEvidence evidence)
    {
        if (_sync.Game.Totals is { } totals)
            foreach (var (key, value) in totals.Values)
                evidence.Totals[key] = value;
    }

    void Guard(string what, Action work)
    {
        try
        {
            work();
        }
        catch (Exception e)
        {
            if (_failed)
                return;
            _failed = true;
            _log.Write($"World: {what} failed: {e.GetType().Name}: {e.Message}");
        }
    }

    public void Dispose()
    {
        _services.GameSettingsServed -= SettingsRead;
        _services.ScoreRegistered -= ScoreRegistered;
        _sync.Game.RecordsLog.Logged -= RecordLogged;
        _sync.Game.Changed -= GameChanged;
    }
}
