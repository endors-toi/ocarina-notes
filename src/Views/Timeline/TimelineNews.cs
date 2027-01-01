namespace OcarinaNotes;

public sealed class TimelineNews : IDisposable
{
    const int GatherMs = 500;
    const int SettleCheckMs = 500;
    static readonly TimeSpan Settle = TimeSpan.FromSeconds(5);
    readonly DateTime _started = DateTime.Now;

    readonly Func<IReadOnlyList<RecordEntry>> _build;
    readonly SynchronizationContext _ui;
    readonly Logger _log;
    readonly System.Windows.Forms.Timer _gather;
    readonly System.Windows.Forms.Timer _settle;
    readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    readonly HashSet<string> _told = new(StringComparer.Ordinal);
    readonly HashSet<string> _toldUploads = new(StringComparer.Ordinal);
    readonly Dictionary<string, (RecordEntry Entry, DateTime Due)> _held = new(StringComparer.Ordinal);
    IReadOnlyList<RecordEntry> _latest = Array.Empty<RecordEntry>();
    bool _known;
    bool _building;
    bool _again;
    bool _disposed;

    public event Action<RecordEntry>? Arrived;

    public TimelineNews(Func<IReadOnlyList<RecordEntry>> build, SynchronizationContext ui, Logger log)
    {
        _build = build;
        _ui = ui;
        _log = log;
        _gather = new System.Windows.Forms.Timer { Interval = GatherMs };
        _gather.Tick += (_, _) =>
        {
            _gather.Stop();
            Build();
        };
        _settle = new System.Windows.Forms.Timer { Interval = SettleCheckMs };
        _settle.Tick += (_, _) => Release();
        Build();
    }

    public void Changed()
    {
        if (_disposed)
            return;
        _gather.Stop();
        _gather.Start();
    }

    void Build()
    {
        if (_building)
        {
            _again = true;
            return;
        }
        _building = true;
        Task.Run(_build).ContinueWith(built => _ui.Post(_ =>
        {
            _building = false;
            if (_disposed)
                return;
            if (built.IsCompletedSuccessfully)
                Take(built.Result);
            else
                _log.Write($"Notices: the Timeline could not be read: {built.Exception?.GetBaseException().Message}");
            if (_again)
            {
                _again = false;
                Build();
            }
        }, null));
    }

    void Take(IReadOnlyList<RecordEntry> entries)
    {
        _latest = entries;
        if (!_known)
        {
            foreach (var entry in entries)
            {
                _seen.Add(entry.Key);
                _told.Add(entry.Key);
                if (entry.Upload is { } upload)
                    _toldUploads.Add(upload);
            }
            _known = true;
            return;
        }
        foreach (var entry in entries.Where(e => e.Kind != EntryKind.Day).OrderBy(e => e.Time))
        {
            if (!_seen.Add(entry.Key))
                continue;
            if (entry.FromSave && entry.Time < _started)
                continue;
            if (entry.Upload is null)
                Tell(entry);
            else
                _held[entry.Key] = (entry, DateTime.UtcNow + Settle);
        }
        if (_held.Count > 0)
            _settle.Start();
    }

    void Release()
    {
        var now = DateTime.UtcNow;
        foreach (var (key, (entry, _)) in _held.Where(h => h.Value.Due <= now).OrderBy(h => h.Value.Entry.Time).ToList())
        {
            _held.Remove(key);
            var current = _latest.FirstOrDefault(e => e.Key == key) ?? _latest.FirstOrDefault(e => e.Kind != EntryKind.Day && e.Upload == entry.Upload);
            if (current is not null)
                Tell(current);
        }
        if (_held.Count == 0)
            _settle.Stop();
    }

    void Tell(RecordEntry entry)
    {
        if (_told.Contains(entry.Key) || entry.Upload is { } told && _toldUploads.Contains(told))
            return;
        _told.Add(entry.Key);
        if (entry.Upload is { } upload)
            _toldUploads.Add(upload);
        try
        {
            Arrived?.Invoke(entry);
        }
        catch (Exception e)
        {
            _log.Write($"Notices: could not show {entry.Key}: {e.GetType().Name}: {e.Message}");
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _gather.Dispose();
        _settle.Dispose();
    }
}
