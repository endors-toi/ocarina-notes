using System.Text;

namespace OcarinaNotes;

public sealed class CaptureFile : IDisposable
{
    public const long RollAt = 32L * 1024 * 1024;
    public const string RollText = "32 MB";
    static readonly UTF8Encoding Utf8 = new(false);

    readonly object _lock = new();
    readonly string _prefix;
    readonly List<string> _paths = new();
    FileStream? _file;
    long _bytes;
    bool _disposed;

    public CaptureFile(string prefix) => _prefix = prefix;

    public event Action<string, string>? Rolled;

    public string? Current
    {
        get
        {
            lock (_lock)
                return _disposed || _paths.Count == 0 ? null : _paths[^1];
        }
    }

    public IReadOnlyList<string> Paths
    {
        get
        {
            lock (_lock)
                return _paths.ToList();
        }
    }

    public string Open()
    {
        lock (_lock)
        {
            if (_file is null)
                OpenLocked();
            return _paths[^1];
        }
    }

    public void Write(string line)
    {
        var bytes = Utf8.GetBytes(line + "\n");
        (string Old, string New)? rolled = null;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_file is null)
                OpenLocked();
            else if (_bytes > 0 && _bytes + bytes.Length > RollAt)
            {
                var old = _paths[^1];
                _file.Dispose();
                _file = null;
                OpenLocked();
                rolled = (old, _paths[^1]);
            }
            _file!.Write(bytes);
            _file.Flush();
            _bytes += bytes.Length;
        }
        if (rolled is { } r)
            Rolled?.Invoke(r.Old, r.New);
    }

    void OpenLocked()
    {
        Directory.CreateDirectory(DataDir.Captures);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(DataDir.Captures, n == 1 ? $"{_prefix}-{stamp}.jsonl" : $"{_prefix}-{stamp}-{n}.jsonl");
            try
            {
                _file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            }
            catch (IOException) when (File.Exists(path))
            {
                continue;
            }
            _paths.Add(path);
            _bytes = 0;
            return;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _file?.Dispose();
            _file = null;
        }
    }
}
