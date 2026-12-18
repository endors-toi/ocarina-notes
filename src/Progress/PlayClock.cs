using System.Globalization;
using System.Text.Json;

namespace OcarinaNotes;

public sealed record PlaySession(DateTime Start, DateTime End, double Seconds);

public sealed class PlayClock : IDisposable
{
    static readonly TimeSpan Fresh = TimeSpan.FromSeconds(5);
    static readonly TimeSpan Cap = TimeSpan.FromSeconds(5);
    static readonly TimeSpan WriteEvery = TimeSpan.FromSeconds(60);
    static readonly TimeSpan SessionGap = TimeSpan.FromMinutes(5);
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    readonly Logger _log;
    readonly MapSync? _sync;
    readonly string _path;
    readonly string _sessionsPath;
    readonly object _lock = new();
    readonly SortedDictionary<string, double> _days = new(StringComparer.Ordinal);
    readonly List<PlaySession> _sessions = new();
    System.Threading.Timer? _timer;
    DateTime? _last;
    DateTime _written = DateTime.MinValue;
    bool _dirty;
    bool _failed;
    bool _sessionsFailed;

    public PlayClock(Logger log, MapSync? sync, string path, string? sessions = null)
    {
        _log = log;
        _sync = sync;
        _path = path;
        _sessionsPath = sessions ?? Path.Combine(Path.GetDirectoryName(path) ?? "", "sessions.json");
        Load();
        LoadSessions();
    }

    void LoadSessions()
    {
        try
        {
            if (!File.Exists(_sessionsPath))
                return;
            using var json = JsonDocument.Parse(File.ReadAllText(_sessionsPath));
            foreach (var span in json.RootElement.EnumerateArray())
            {
                if (!DateTime.TryParse(span.GetProperty("start").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var start)
                    || !DateTime.TryParse(span.GetProperty("end").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var end))
                    continue;
                var seconds = span.GetProperty("seconds").GetDouble();
                if (seconds > 0)
                    _sessions.Add(new PlaySession(start.ToLocalTime(), end.ToLocalTime(), seconds));
            }
            _sessions.Sort((a, b) => a.Start.CompareTo(b.Start));
        }
        catch (Exception e)
        {
            _log.Write($"Play time: could not read {_sessionsPath}: {e.Message}");
        }
    }

    void Load()
    {
        try
        {
            if (!File.Exists(_path))
                return;
            var kept = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(_path));
            if (kept is null)
                return;
            foreach (var (day, seconds) in kept)
                if (DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) && seconds > 0)
                    _days[day] = seconds;
        }
        catch (Exception e)
        {
            _log.Write($"Play time: could not read {_path}: {e.Message}");
        }
    }

    public void Start() => _timer ??= new System.Threading.Timer(_ => Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

    void Tick()
    {
        var now = DateTime.Now;
        var report = _sync?.Last(MapSync.PlayerInfo);
        var live = report is not null && now - report.Time < Fresh && MapSync.IsPlace(LinkWatch.Field(report.Fields, "stage_id"));
        Credit(now, live);
    }

    public void Credit(DateTime now, bool live)
    {
        lock (_lock)
        {
            if (live && _last is { } last && now > last)
            {
                var gap = now - last;
                if (gap > Cap)
                    gap = Cap;
                var today = now - now.Date;
                var after = gap < today ? gap : today;
                Add(now, after);
                if (gap > after)
                    Add(now.Date.AddTicks(-1), gap - after);
                Session(now, gap);
                _dirty = true;
            }
            _last = now;
            if (_dirty && now - _written >= WriteEvery)
                WriteLocked(now);
        }
    }

    void Add(DateTime day, TimeSpan played)
    {
        if (played <= TimeSpan.Zero)
            return;
        var key = Key(day);
        _days[key] = _days.GetValueOrDefault(key) + played.TotalSeconds;
    }

    void Session(DateTime now, TimeSpan gap)
    {
        if (_sessions.Count > 0 && now - _sessions[^1].End <= SessionGap)
        {
            var current = _sessions[^1];
            _sessions[^1] = current with { End = now, Seconds = current.Seconds + gap.TotalSeconds };
        }
        else
            _sessions.Add(new PlaySession(now - gap, now, gap.TotalSeconds));
    }

    public IReadOnlyDictionary<DateTime, TimeSpan> Days()
    {
        lock (_lock)
            return _days.ToDictionary(
                d => DateTime.ParseExact(d.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                d => TimeSpan.FromSeconds(d.Value));
    }

    public IReadOnlyList<PlaySession> Sessions()
    {
        lock (_lock)
            return _sessions.ToArray();
    }

    public TimeSpan Today() => On(DateTime.Now);

    public TimeSpan On(DateTime day)
    {
        lock (_lock)
            return TimeSpan.FromSeconds(_days.GetValueOrDefault(Key(day)));
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
        lock (_lock)
            if (_dirty)
                WriteLocked(DateTime.Now);
    }

    void WriteLocked(DateTime now)
    {
        _written = now;
        try
        {
            var rounded = _days.ToDictionary(d => d.Key, d => Math.Round(d.Value, 1));
            AtomicFile.Write(_path, JsonSerializer.Serialize(rounded, Options));
            _dirty = false;
        }
        catch (Exception e)
        {
            if (!_failed)
            {
                _failed = true;
                _log.Write($"Play time: could not keep {_path}: {e.Message}");
            }
        }
        WriteSessions();
    }

    void WriteSessions()
    {
        try
        {
            var spans = _sessions.Select(s => new
            {
                start = s.Start.ToString("O", CultureInfo.InvariantCulture),
                end = s.End.ToString("O", CultureInfo.InvariantCulture),
                seconds = Math.Round(s.Seconds, 1)
            });
            AtomicFile.Write(_sessionsPath, JsonSerializer.Serialize(spans, Options));
        }
        catch (Exception e)
        {
            if (_sessionsFailed)
                return;
            _sessionsFailed = true;
            _log.Write($"Play time: could not keep {_sessionsPath}: {e.Message}");
        }
    }

    static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Text(TimeSpan played)
    {
        if (played.TotalMinutes < 1)
            return "0 min";
        if (played.TotalHours < 1)
            return $"{(int)played.TotalMinutes} min";
        return $"{(int)played.TotalHours} h {played.Minutes:00} min";
    }

    public void Dispose() => Stop();
}
