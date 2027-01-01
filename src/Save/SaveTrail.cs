using System.Globalization;
using System.Text;

namespace OcarinaNotes;

public sealed record SaveTouch(DateTime Time, int Process, string Slot, bool Write)
{
    public const string Temporary = "temporary";

    static readonly TimeSpan Writing = TimeSpan.FromSeconds(10);

    public bool IsLoad => !Write;

    public SaveSlot? In(SaveSet set) => set.Slot(Slot) is { } slot && (IsLoad || slot.Saved >= Time - Writing) ? slot : null;

    public bool Wrote(SaveSlot slot) => Write && Slot == slot.Name && slot.Saved is { } saved && (Time - saved).Duration() <= Writing;
}

public sealed record ProxyRun(Port Port, int Process, DateTime Loaded, bool Hears, string? RunId, IReadOnlyList<SaveTouch> Touches);

public sealed class SaveTrail : IDisposable
{
    const long Window = 8L * 1024 * 1024;
    const string Stamp = "yyyy-MM-dd HH:mm:ss.fff";
    const string Loaded = "loaded,";
    const string Watch = "loaded, crash watch of ";
    const string Heard = "group saves: installed";
    const string Touch = "save: ";
    const string GroupsOf = "groups of ";
    const string Written = " written";
    const string Read = " read";
    static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    sealed class Run(int process, DateTime loaded)
    {
        public int Process { get; } = process;
        public DateTime Loaded { get; } = loaded;
        public bool Hears { get; set; }
        public string? RunId { get; set; }
        public Port? Port { get; set; }
        public List<SaveTouch> Touches { get; } = new();
    }

    readonly Logger _log;
    readonly string _path;
    readonly Port _port;
    readonly Func<int?> _playing;
    readonly object _lock = new();
    readonly List<Run> _runs = new();
    readonly StringBuilder _rest = new();
    readonly List<SaveTouch> _untold = new();
    readonly System.Threading.Timer _timer;
    long _at = -1;
    bool _failed;

    public SaveTrail(Logger log, string path, Port port, Func<int?> playing)
    {
        _port = port;
        _log = log;
        _path = path;
        _playing = playing;
        Refresh();
        _untold.Clear();
        _timer = new System.Threading.Timer(_ => Poll(), null, Every, Every);
    }

    public event Action<SaveTouch>? Touched;

    public IReadOnlyList<ProxyRun> Runs()
    {
        Refresh();
        lock (_lock)
            return _runs.Where(Followed).Select(Seen).ToArray();
    }

    bool Followed(Run run) => run.Port == _port || run.Port is null && _port == Port.Triforce;

    ProxyRun Seen(Run run) => new(run.Port ?? _port, run.Process, run.Loaded, run.Hears, run.RunId, run.Touches.ToArray());

    static bool Counts(SaveTouch touch) => touch.IsLoad || touch.Slot != SaveTouch.Temporary;

    public SaveTouch? Standing(DateTime? after = null)
    {
        Refresh();
        if (_playing() is not { } playing)
            return null;
        lock (_lock)
            return _runs.LastOrDefault(r => r.Process == playing)?.Touches
                .LastOrDefault(t => Counts(t) && (after is null || t.Time > after));
    }

    public bool Hears()
    {
        Refresh();
        if (_playing() is not { } playing)
            return false;
        lock (_lock)
            return _runs.LastOrDefault(r => r.Process == playing) is { Hears: true };
    }

    public string? RunIdOf(int process)
    {
        Refresh();
        lock (_lock)
            return _runs.LastOrDefault(r => r.Process == process)?.RunId;
    }

    public bool WroteSince(SaveSlot slot, DateTime since)
    {
        Refresh();
        if (_playing() is not { } playing)
            return false;
        lock (_lock)
            return _runs.LastOrDefault(r => r.Process == playing)?.Touches.Any(t => t.Time >= since && t.Wrote(slot)) == true;
    }

    public SaveTouch? Last(Func<ProxyRun, bool> tied, DateTime? placed)
    {
        Refresh();
        var playing = _playing();
        Run? run = null;
        SaveTouch? touch = null;
        bool current = false;
        lock (_lock)
        {
            for (var i = _runs.Count - 1; i >= 0 && touch is null; i--)
            {
                if (!Followed(_runs[i]))
                    continue;
                touch = _runs[i].Touches.LastOrDefault(Counts);
                run = _runs[i];
                current = run.Process == playing && _runs.FindLastIndex(r => r.Process == playing) == i;
            }
        }
        if (touch is null || run is null || (placed is { } put && touch.Time <= put))
            return null;
        if (current)
            return touch;
        return tied(Seen(run)) ? touch : null;
    }

    void Poll()
    {
        Refresh();
        SaveTouch[] untold;
        lock (_lock)
        {
            untold = _untold.ToArray();
            _untold.Clear();
        }
        foreach (var touch in untold)
            try
            {
                Touched?.Invoke(touch);
            }
            catch (Exception e)
            {
                _log.Write($"Save trail: following {touch.Slot} failed: {e.GetType().Name}: {e.Message}");
            }
    }

    void Refresh()
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(_path))
                    return;
                using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (_at < 0 || stream.Length < _at)
                {
                    _runs.Clear();
                    _rest.Clear();
                    _at = Math.Max(0, stream.Length - Window);
                }
                if (stream.Length == _at)
                    return;
                stream.Seek(_at, SeekOrigin.Begin);
                var bytes = new byte[stream.Length - _at];
                stream.ReadExactly(bytes);
                _at += bytes.Length;
                _rest.Append(Encoding.Latin1.GetString(bytes));
                var text = _rest.ToString();
                var end = text.LastIndexOf('\n');
                if (end < 0)
                    return;
                _rest.Clear();
                _rest.Append(text, end + 1, text.Length - end - 1);
                foreach (var line in text[..end].Split('\n'))
                    if (Take(line.TrimEnd('\r')) is { } touch && Followed(_runs.Last(r => r.Process == touch.Process)))
                        _untold.Add(touch);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (!_failed)
                    _log.Write($"Save trail: the bridge's log could not be read: {e.Message}");
                _failed = true;
            }
        }
    }

    SaveTouch? Take(string line)
    {
        if (!line.Contains(Loaded, StringComparison.Ordinal) && !line.Contains(Heard, StringComparison.Ordinal) && !line.Contains(Touch, StringComparison.Ordinal)
            && !line.Contains(GroupsOf, StringComparison.Ordinal))
            return null;
        if (line.Length < 30 || line[0] != '[' || line[24] != ']' || line[26] != '['
            || !DateTime.TryParseExact(line.AsSpan(1, 23), Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var time))
            return null;
        var colon = line.IndexOf(':', 27);
        var close = line.IndexOf("] ", 27, StringComparison.Ordinal);
        if (colon < 0 || close < colon || !int.TryParse(line.AsSpan(27, colon - 27), NumberStyles.None, CultureInfo.InvariantCulture, out var process))
            return null;
        var message = line[(close + 2)..];
        if (message.StartsWith(Watch, StringComparison.Ordinal))
        {
            var rest = message[Watch.Length..];
            var space = rest.IndexOf(' ');
            var open = rest.IndexOf("(run ", StringComparison.Ordinal);
            if (space > 0 && open > space && rest.EndsWith(')')
                && int.TryParse(rest.AsSpan(0, space), NumberStyles.None, CultureInfo.InvariantCulture, out var game)
                && _runs.LastOrDefault(r => r.Process == game) is { } watched)
            {
                var id = rest[(open + 5)..^1];
                watched.RunId = id.Length > 0 && id.All(char.IsAsciiHexDigitLower) ? id : null;
            }
            return null;
        }
        if (message.StartsWith(Loaded, StringComparison.Ordinal))
        {
            _runs.Add(new Run(process, time));
            return null;
        }
        if (_runs.LastOrDefault(r => r.Process == process) is not { } run)
            return null;
        if (message.StartsWith(GroupsOf, StringComparison.Ordinal))
        {
            run.Port = Port.All.FirstOrDefault(p => message[GroupsOf.Length..].StartsWith(p.ExeName, StringComparison.OrdinalIgnoreCase));
            return null;
        }
        if (message == Heard)
        {
            run.Hears = true;
            return null;
        }
        if (!message.StartsWith(Touch, StringComparison.Ordinal))
            return null;
        var write = message.EndsWith(Written, StringComparison.Ordinal);
        if (!write && !message.EndsWith(Read, StringComparison.Ordinal))
            return null;
        var touch = new SaveTouch(time, process, message[Touch.Length..^(write ? Written : Read).Length], write);
        run.Touches.Add(touch);
        return touch;
    }

    public void Dispose() => _timer.Dispose();
}
