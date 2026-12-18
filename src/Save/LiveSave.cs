namespace OcarinaNotes;

public sealed class LiveSave : IDisposable
{
    static readonly TimeSpan Debounce = TimeSpan.FromSeconds(2);

    readonly Logger _log;
    readonly GameData _table;
    readonly object _lock = new();
    readonly object _reading = new();
    readonly HashSet<string> _findings = new(StringComparer.Ordinal);
    readonly System.Threading.Timer _timer;
    FileSystemWatcher? _watcher;
    FileSystemWatcher? _filesWatcher;
    string? _watchedRoot;
    string _folder;
    SaveSet? _current;
    bool _typed;
    bool _disposed;

    public event Action<SaveSet>? Changed;

    public LiveSave(Logger log, string folder, GameData table)
    {
        _log = log;
        _table = table;
        _folder = folder;
        _timer = new System.Threading.Timer(_ => Read(), null, Timeout.Infinite, Timeout.Infinite);
        table.Ready += Refresh;
        Refresh();
    }

    public SaveSet? Current
    {
        get
        {
            lock (_lock)
                return _current;
        }
    }

    public string Folder
    {
        get
        {
            lock (_lock)
                return _folder;
        }
    }

    public static string SaveRoot(string folder) => string.IsNullOrEmpty(folder) ? "" : Path.Combine(TriforceFiles.EffectiveRoot(folder), "save");

    public void SetFolder(string folder)
    {
        lock (_lock)
        {
            if (string.Equals(folder, _folder, StringComparison.OrdinalIgnoreCase))
                return;
            _folder = folder;
            _current = null;
            StopWatching();
        }
        Refresh();
    }

    public void Refresh()
    {
        lock (_lock)
            if (!_disposed)
                _timer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    void Soon()
    {
        lock (_lock)
            if (!_disposed)
                _timer.Change(Debounce, Timeout.InfiniteTimeSpan);
    }

    void SoonUnder(string root, string path)
    {
        if (path.Equals(root, StringComparison.OrdinalIgnoreCase) || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            Soon();
    }

    void Read()
    {
        lock (_reading)
        {
            try
            {
                string folder;
                lock (_lock)
                {
                    if (_disposed)
                        return;
                    folder = _folder;
                }
                var root = SaveRoot(folder);
                Watch(root, folder);
                if (root.Length == 0 || !Directory.Exists(root))
                {
                    Finding("no-folder:" + root, $"no save folder at {root}; the game's save is not read");
                    return;
                }
                if (SaveSet.ProfileIn(root) is not { } profile)
                {
                    Finding("no-profile:" + root, $"no save under {root} yet");
                    return;
                }
                var table = _table.Current;
                var set = SaveSet.Read(profile, table);
                foreach (var problem in set.Problems)
                    Finding("problem:" + problem, $"{Path.GetFileName(profile)}: {problem}; it is read again at the next change");
                bool changed;
                lock (_lock)
                {
                    if (_disposed || !string.Equals(folder, _folder, StringComparison.OrdinalIgnoreCase))
                        return;
                    changed = _current is null || !SaveSet.SameFiles(_current.Files, set.Files)
                        || !string.Equals(_current.Folder, set.Folder, StringComparison.OrdinalIgnoreCase)
                        || table is not null && !_typed;
                    _current = set;
                    _typed = table is not null;
                }
                if (changed)
                    Changed?.Invoke(set);
            }
            catch (Exception e)
            {
                Finding("read:" + e.Message, $"the save could not be read: {e.GetType().Name}: {e.Message}");
            }
        }
    }

    void Watch(string root, string folder)
    {
        lock (_lock)
        {
            if (_filesWatcher is null && folder.Length > 0 && Directory.Exists(folder))
            {
                try
                {
                    var files = new FileSystemWatcher(folder, "triforce_files.txt")
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName
                    };
                    files.Created += (_, _) => Soon();
                    files.Changed += (_, _) => Soon();
                    files.Renamed += (_, _) => Soon();
                    files.Deleted += (_, _) => Soon();
                    files.EnableRaisingEvents = true;
                    _filesWatcher = files;
                }
                catch (Exception e)
                {
                    Finding("files-watch", $"the save files list {folder} cannot be watched: {e.Message}");
                }
            }
            if (string.Equals(root, _watchedRoot, StringComparison.OrdinalIgnoreCase))
                return;
            StopWatchingSave();
            if (root.Length == 0 || !Directory.Exists(root))
                return;
            try
            {
                root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
                if (Path.GetDirectoryName(root) is not { } parent)
                    return;
                var watcher = new FileSystemWatcher(parent)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.DirectoryName
                };
                watcher.Changed += (_, e) => SoonUnder(root, e.FullPath);
                watcher.Created += (_, e) => SoonUnder(root, e.FullPath);
                watcher.Deleted += (_, e) => SoonUnder(root, e.FullPath);
                watcher.Renamed += (_, e) =>
                {
                    SoonUnder(root, e.FullPath);
                    SoonUnder(root, e.OldFullPath);
                };
                watcher.Error += (_, e) =>
                {
                    Finding("watch-error", $"the save folder's watcher failed: {e.GetException().Message}; it is started again at the next read");
                    lock (_lock)
                        StopWatching();
                    Soon();
                };
                watcher.EnableRaisingEvents = true;
                _watcher = watcher;
                _watchedRoot = root;
            }
            catch (Exception e)
            {
                Finding("watch", $"the save folder {root} cannot be watched: {e.Message}");
            }
        }
    }

    void StopWatchingSave()
    {
        _watcher?.Dispose();
        _watcher = null;
        _watchedRoot = null;
    }

    void StopWatching()
    {
        StopWatchingSave();
        _filesWatcher?.Dispose();
        _filesWatcher = null;
    }

    void Finding(string key, string what)
    {
        lock (_findings)
            if (!_findings.Add(key))
                return;
        _log.Write($"Save: {what}");
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            StopWatching();
        }
        _table.Ready -= Refresh;
        _timer.Dispose();
    }
}
