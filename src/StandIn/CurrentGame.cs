using System.Globalization;
using OcarinaNotes.Npln.Common;

namespace OcarinaNotes;

public sealed class CurrentGame
{
    static readonly TimeSpan NamingWait = TimeSpan.FromSeconds(20);
    static readonly TimeSpan SavedAfterLoad = TimeSpan.FromSeconds(5);
    const string Visited = "location";

    readonly Logger _log;
    readonly AngelService _angel;
    readonly LiveSave _live;
    readonly GameData _data;
    readonly KeptState _kept;
    readonly SaveTrail? _trail;
    readonly object _lock = new();
    readonly Dictionary<string, SlotLists> _slotLists = new(StringComparer.Ordinal);
    (string Slot, object Asked, ItemFlags Flags)? _slotFlags;
    (string Slot, IReadOnlyDictionary<string, string> Values)? _slotRecords;
    (string Slot, TotalsReading? Reading)? _slotTotals;
    readonly System.Threading.Timer _wait;
    SaveSet? _set;
    SaveSlot? _named;
    SaveSlot? _last;
    DateTime? _placeAt;
    DateTime? _begun;
    List<TotalsReading> _bases = [];
    DateTime? _loadedAt;
    bool _dropped;
    KeptProgress? _report;
    bool _playing;
    long _reportSequence;
    ItemFlags? _flags;
    IReadOnlyDictionary<string, string>? _records;
    DateTime _recordsTime;
    long _recordsSession;
    long _takenSession;
    DateTime _since = DateTime.MinValue;
    long _version;

    public event Action? Changed;

    public event Action<SaveSlot>? Took;

    public Func<bool>? NewGame { get; set; }

    Func<SaveSet, SaveSlot?>? _played;

    public Func<SaveSet, SaveSlot?>? Played
    {
        get => _played;
        set
        {
            _played = value;
            SaveChanged(_live.Current);
        }
    }

    public CurrentGame(Logger log, AngelService angel, LiveSave live, GameData data, KeptState kept, SaveTrail? trail, DateTime? begun, string progressLog, string recordsLog)
    {
        _trail = trail;
        _begun = begun;
        _log = log;
        _angel = angel;
        _live = live;
        _data = data;
        _kept = kept;
        ProgressLog = new ProgressLog(log, progressLog);
        RecordsLog = new RecordsLog(log, recordsLog);
        _wait = new System.Threading.Timer(_ => Unnamed(), null, Timeout.Infinite, Timeout.Infinite);
        live.Changed += SaveChanged;
        data.Ready += () => SaveChanged(_live.Current);
        angel.Changed += SessionChanged;
        if (trail is not null)
            trail.Touched += Touched;
        SaveChanged(live.Current);
    }

    public ProgressLog ProgressLog { get; }

    public GameDataTable? Table => _data.Current;

    public RecordsLog RecordsLog { get; }

    public long Version => Interlocked.Read(ref _version);

    public SaveSet? Save
    {
        get
        {
            lock (_lock)
                return _set;
        }
    }

    public SaveSlot? Slot
    {
        get
        {
            lock (_lock)
                return SlotLocked();
        }
    }

    public DateTime? LoadedAt
    {
        get
        {
            lock (_lock)
                return _loadedAt;
        }
    }

    public SaveSlot? Loaded
    {
        get
        {
            lock (_lock)
                return _named;
        }
    }

    public TotalsReading? Totals
    {
        get
        {
            lock (_lock)
            {
                if (SlotLocked() is not { } slot)
                    return null;
                if (_slotTotals is not { } cached || cached.Slot != slot.Hash)
                    _slotTotals = cached = (slot.Hash, ReadingOf(slot));
                return cached.Reading;
            }
        }
    }

    SaveSlot? SlotLocked() => _named ?? (_dropped || _begun is not null ? null : _last ?? _set?.Newest);

    bool Heard => _trail?.Hears() == true;

    SaveSlot? LastOf(SaveSet? set)
    {
        try
        {
            return set is null ? null : Played?.Invoke(set);
        }
        catch (Exception e)
        {
            _log.Write($"Game: the slot the game played last could not be worked out: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    public ProgressLists? Lists(bool syncing)
    {
        lock (_lock)
        {
            if (_report is { } report)
                return new ProgressLists(report.Time, key => report.Lists.GetValueOrDefault(key), !syncing);
            if (SlotLocked() is not { } slot || ListsOf(slot) is not { } lists)
                return null;
            return new ProgressLists(slot.Saved ?? DateTime.Now, key => lists.Lists.GetValueOrDefault(key), true);
        }
    }

    public ItemFlags? Flags()
    {
        lock (_lock)
        {
            if (_flags is not null)
                return _flags;
            if (SlotLocked() is not { } slot || _data.Current is not { } table || _angel.ItemFlags?.Invoke() is not { } asked)
                return null;
            if (_slotFlags is { } cached && cached.Slot == slot.Hash && ReferenceEquals(cached.Asked, asked.Bools))
                return cached.Flags;
            var flags = SaveProgress.Items(slot, table, asked.Bools, asked.Keys);
            _slotFlags = (slot.Hash, asked.Bools, flags);
            return flags;
        }
    }

    public bool? Flag(uint hash)
    {
        lock (_lock)
            return SlotLocked() is { } slot && _data.Current is { } table ? new SaveFlags(slot, table).Flag(hash) : null;
    }

    public KeptRecords? Records()
    {
        var open = _angel.Current is { IsOpen: true } session ? session.Id : 0;
        IReadOnlyDictionary<string, string> values;
        KeptRecords records;
        lock (_lock)
        {
            if (_records is not null)
            {
                values = _records;
                records = new KeptRecords(_recordsTime, values, true, open != 0 && _recordsSession == open && _takenSession == open);
            }
            else if (SlotLocked() is { } slot && _data.Current is { } table)
            {
                if (_slotRecords is not { } cached || cached.Slot != slot.Hash)
                    _slotRecords = cached = (slot.Hash, SaveProgress.Records(slot, table));
                values = cached.Values;
                records = new KeptRecords(slot.Saved ?? DateTime.Now, values, false, false);
            }
            else
                return null;
        }
        var key = $"{HallRecords.Total} ({KeptRecords.CountedList})";
        if (!values.ContainsKey(key) && _kept.Counted is { } counted)
            records = records with { Values = new Dictionary<string, string>(values, StringComparer.Ordinal) { [key] = counted.ToString(CultureInfo.InvariantCulture) } };
        return records;
    }

    public TotalsReading? ParentOf(SaveSlot written, IReadOnlyDictionary<string, long> values)
    {
        TotalsReading? parent;
        int tied;
        DateTime at;
        lock (_lock)
        {
            if (_named is null || _bases.Count == 0 || _loadedAt is not { } loaded || written.Saved is not { } saved)
                return null;
            if (_bases.Any(b => b.Slot == written.Name && b.Saved == saved))
                return null;
            if (Heard ? !_trail!.WroteSince(written, loaded) : saved < loaded - SavedAfterLoad)
                return null;
            tied = _bases.Count;
            at = saved;
            parent = _bases
                .Where(b => b.Values.All(v => values.TryGetValue(v.Key, out var mine) && v.Value <= mine))
                .MaxBy(b => b.Saved);
            _bases = [new TotalsReading(saved, written.Name, values)];
        }
        if (parent is null)
            _log.Write($"Game: {written.Name} saved {Stamp(at)} is below every slot the game could have loaded; its parent is left to the log");
        else if (tied > 1)
            _log.Write($"Game: {written.Name} saved {Stamp(at)} continues {parent.Slot} (saved {Stamp(parent.Saved)}), the newest at or below it of the {tied} slots that matched the load");
        return parent;
    }

    internal void Closed()
    {
        lock (_lock)
            _playing = false;
    }

    internal void Stage(string? stage)
    {
        if (MapSync.IsPlace(stage))
        {
            lock (_lock)
                if (!_dropped)
                    _placeAt = DateTime.Now;
            return;
        }
        if (stage != MapSync.LoadingStage)
            return;
        lock (_lock)
        {
            if (_dropped && _named is null)
                return;
            _dropped = true;
            _named = null;
            _bases = [];
            _loadedAt = DateTime.Now;
            _report = null;
            _playing = false;
            _flags = null;
            _records = null;
            _since = DateTime.Now;
            _wait.Change(NamingWait, Timeout.InfiniteTimeSpan);
        }
        _log.Write("Game: the game is loading a save; what it showed is dropped until the game's first report names the slot");
        Bump();
    }

    internal void Report(PorterEntry entry)
    {
        var lists = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (key, value) in entry.Fields.Fields)
            if (value.ValueTypeCase == Value.ValueTypeOneofCase.BytesValue)
                lists[key] = value.BytesValue.ToByteArray();
        if (lists.Count == 0 || lists.Values.All(b => b.All(x => x == 0)))
            return;
        var progress = new KeptProgress(entry.Time, lists, true);
        var heard = Heard;
        KeptProgress? before;
        string? named = null;
        SaveSlot? took;
        bool began;
        lock (_lock)
        {
            if (entry.Sequence <= _reportSequence)
                return;
            _reportSequence = entry.Sequence;
            before = _report;
            var lacks = _named is not null && ListsOf(_named) is { } mine && mine.Lacks(Visited, key => lists.GetValueOrDefault(key));
            if (heard)
            {
                if (_named is null || lacks || _begun is not null)
                    named = NameByTrail(progress, lacks);
            }
            else
            {
                if (lacks)
                    _named = null;
                if (_named is null && _begun is null)
                    named = NameByReport(progress);
            }
            if (named is not null)
                before = null;
            _report = progress;
            _playing = true;
            took = named is null ? null : _named;
            began = named is not null && _begun is not null;
        }
        if (named is not null)
            _log.Write(named);
        if (began && NewGame?.Invoke() == true)
            return;
        if (took is not null)
            Took?.Invoke(took);
        ProgressLog.Take(before, progress);
        Bump();
    }

    string? NameByTrail(KeptProgress report, bool lacks)
    {
        if (_set is null || _data.Current is null)
            return null;
        var slot = StandingLocked(out var touch);
        if (_begun is not null)
        {
            if (touch is null || slot is null)
                return null;
            Settled();
            TakeLocked(slot, touch);
            return Told(slot, touch);
        }
        if (_dropped && _placeAt is { } left)
        {
            Settled();
            if (touch is { IsLoad: true } read && read.Time > left)
            {
                if (slot is null)
                {
                    _named = null;
                    return $"Game: the game read {read.Slot} when it loaded, and that save cannot be read; no slot is named";
                }
                TakeLocked(slot, read);
                return Told(slot, read);
            }
            return BeginLocked("Game: the game read no slot while it loaded, so it plays a new game");
        }
        if (touch is null)
        {
            Settled();
            return BeginLocked("Game: the game has read no slot since it started, so it plays a new game");
        }
        if (slot is null || report.Time <= touch.Time)
            return null;
        Settled();
        if (touch.IsLoad && ListsOf(slot) is { } kept && kept.Lacks(Visited, key => report.Lists.GetValueOrDefault(key)))
            return BeginLocked($"Game: the game has not visited a place {slot.Name} has, and read no other slot since, so it plays a new game");
        if (!lacks && _named is { } named && named.Hash == slot.Hash)
            return null;
        TakeLocked(slot, touch);
        return Told(slot, touch);
    }

    void Settled()
    {
        _wait.Change(Timeout.Infinite, Timeout.Infinite);
        _dropped = false;
    }

    string BeginLocked(string why)
    {
        _begun = DateTime.Now;
        _loadedAt = _begun;
        _named = null;
        _bases = [];
        _flags = null;
        _records = null;
        return why;
    }

    string NameByReport(KeptProgress report)
    {
        _wait.Change(Timeout.Infinite, Timeout.Infinite);
        var wasDropped = _dropped;
        _dropped = false;
        _loadedAt ??= DateTime.Now;
        if (_set is null || _data.Current is null)
            return "Game: the game reported its progress before the save could be read; no slot is named";
        var candidates = _set.Slots
            .Select(slot => (Slot: slot, Lists: ListsOf(slot)))
            .Where(c => c.Lists is not null)
            .Select(c => (c.Slot, Differences: c.Lists!.Differences(key => report.Lists.GetValueOrDefault(key))))
            .ToList();
        var matching = candidates.Where(c => c.Differences == 0).OrderByDescending(c => c.Slot.Saved).ToList();
        if (matching.Count > 0)
        {
            Name(matching[0].Slot, matching.Select(c => c.Slot));
            return $"Game: the game {(wasDropped ? "loaded" : "plays")} {matching[0].Slot.Name} (saved {Stamp(matching[0].Slot.Saved)}){(matching.Count > 1 ? $", the newest of {matching.Count} slots that match" : "")}";
        }
        if (_set.Newest is { } newest)
            Name(newest);
        var closest = candidates.OrderBy(c => c.Differences).FirstOrDefault();
        return $"Game: no slot matches the game's load; the newest slot, {_set.Newest?.Name ?? "none"}, stands for it"
            + (closest.Slot is not null ? $" (the closest, {closest.Slot.Name}, differs by {closest.Differences} bit(s))" : "");
    }

    static string Told(SaveSlot slot, SaveTouch touch) => touch.IsLoad
        ? $"Game: the game loaded {slot.Name} (saved {Stamp(slot.Saved)}), which it read at {touch.Time:HH:mm:ss}"
        : $"Game: the game plays {slot.Name} (saved {Stamp(slot.Saved)}), which it wrote at {touch.Time:HH:mm:ss}";

    void TakeLocked(SaveSlot slot, SaveTouch touch)
    {
        Name(slot);
        _begun = null;
        _dropped = false;
        _loadedAt = touch.Time;
    }

    SaveSlot? StandingLocked(out SaveTouch? touch)
    {
        touch = _trail?.Standing(_begun);
        if (touch is null || _set is null)
            return null;
        if (touch.Slot == SaveTouch.Temporary)
        {
            try
            {
                return TriforceFiles.TemporarySave(_live.Folder) is { } path ? SaveSlot.ReadTemporary(path, _data.Current) : null;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return null;
            }
        }
        return touch.In(_set);
    }

    void Touched(SaveTouch touch)
    {
        var last = LastOf(_live.Current);
        string told;
        SaveSlot slot;
        lock (_lock)
        {
            _last = last;
            if (!touch.IsLoad || _angel.Current is { IsOpen: true } || StandingLocked(out var standing) is not { } read || !ReferenceEquals(standing, touch))
                return;
            slot = read;
            TakeLocked(slot, touch);
            _wait.Change(Timeout.Infinite, Timeout.Infinite);
            _report = null;
            _playing = false;
            _flags = null;
            _records = null;
            _since = DateTime.Now;
            told = Told(slot, touch);
        }
        _log.Write(told);
        Took?.Invoke(slot);
        Bump();
    }

    void Name(SaveSlot slot, IEnumerable<SaveSlot>? tied = null)
    {
        _named = slot;
        _bases = (tied ?? [slot]).Select(ReadingOf).OfType<TotalsReading>().ToList();
    }

    static TotalsReading? ReadingOf(SaveSlot slot) =>
        slot.Totals() is { } totals && slot.Saved is { } saved ? new TotalsReading(saved, slot.Name, totals) : null;

    void Unnamed()
    {
        var heard = Heard;
        SaveSlot? slot;
        SaveTouch? touch;
        lock (_lock)
        {
            if (!_dropped || _named is not null)
                return;
            slot = StandingLocked(out touch);
            if (heard && (touch is not { IsLoad: true } read || (_placeAt is { } left && read.Time <= left)))
                slot = null;
            else
                _dropped = false;
            if (slot is not null)
                TakeLocked(slot, touch!);
        }
        if (slot is not null)
        {
            _log.Write(Told(slot, touch!));
            Took?.Invoke(slot);
            Bump();
            return;
        }
        _log.Write(heard
            ? $"Game: no progress report came within {NamingWait.TotalSeconds:0} s of the load, and the game read no slot while loading; the slot is named at the game's first report"
            : $"Game: no progress report named the loaded slot within {NamingWait.TotalSeconds:0} s; the newest slot stands for the game");
        Bump();
    }

    void SaveChanged(SaveSet? set)
    {
        if (set is null)
            return;
        var heard = Heard;
        var last = LastOf(set);
        SaveSlot? took = null;
        lock (_lock)
        {
            _set = set;
            _last = last;
            var hashes = set.Slots.Select(s => s.Hash).ToHashSet(StringComparer.Ordinal);
            foreach (var stale in _slotLists.Keys.Where(k => !hashes.Contains(k)).ToList())
                _slotLists.Remove(stale);
            if (_named is null && !_dropped && StandingLocked(out var touch) is { } standing)
            {
                TakeLocked(standing, touch!);
                took = standing;
            }
            else if (_named is not null)
            {
                var same = set.Slots.FirstOrDefault(s => s.Hash == _named.Hash);
                if (heard)
                {
                    if (StandingLocked(out var wrote) is { } written && wrote is { Write: true } && written.Hash != _named.Hash)
                        _named = written;
                    else if (same is not null)
                        _named = same;
                }
                else if (set.Newest is { } newest && _loadedAt is { } loaded && newest.Saved >= loaded - SavedAfterLoad && newest.Hash != _named.Hash)
                    _named = newest;
                else if (same is not null)
                    _named = same;
            }
        }
        if (took is not null)
            Took?.Invoke(took);
        Bump();
    }

    SlotLists? ListsOf(SaveSlot slot)
    {
        if (_slotLists.TryGetValue(slot.Hash, out var known))
            return known;
        if (_data.Current is not { } table)
            return null;
        try
        {
            var lists = SaveProgress.Of(slot, table);
            _slotLists[slot.Hash] = lists;
            return lists;
        }
        catch (Exception e)
        {
            _log.Write($"Game: {slot.Name}'s progress could not be worked out: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    void SessionChanged()
    {
        try
        {
            if (_angel.Current is not { IsOpen: true } session)
                return;
            var (stage, answered, bools, keys, read) = session.Items();
            var records = session.Records.Values();
            IReadOnlyDictionary<string, string>? recordsBefore = null;
            lock (_lock)
            {
                if (!answered || !(MapSync.IsPlace(stage) || _playing))
                {
                    if (_takenSession == session.Id)
                        _takenSession = 0;
                    return;
                }
                if (read <= _since)
                    return;
                _takenSession = session.Id;
                _flags = new ItemFlags(bools, keys, read);
                if (records.Count > 0)
                {
                    recordsBefore = _records;
                    _records = records;
                    _recordsTime = read;
                    _recordsSession = session.Id;
                }
            }
            if (records.Count > 0)
                _kept.TakeCounted(records);
            if (recordsBefore is not null)
                RecordsLog.Take(recordsBefore, records, DateTime.Now);
            Bump();
        }
        catch (Exception e)
        {
            _log.Write($"Game: keeping the session's answers failed: {e.GetType().Name}: {e.Message}");
        }
    }

    void Bump()
    {
        Interlocked.Increment(ref _version);
        try
        {
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            _log.Write($"Game: showing the game's state failed: {e.GetType().Name}: {e.Message}");
        }
    }

    public void Stop()
    {
        _angel.Changed -= SessionChanged;
        _live.Changed -= SaveChanged;
        if (_trail is not null)
            _trail.Touched -= Touched;
        _wait.Dispose();
    }

    static string Stamp(DateTime? time) => time?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "at an unknown time";
}
