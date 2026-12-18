namespace OcarinaNotes;

public sealed class InstallLoad<T> where T : class
{
    readonly Func<string, T?> _load;
    readonly Action<Exception> _failed;
    readonly object _lock = new();
    string _folder;
    Task<T?> _loading;

    public event Action? Ready;

    public InstallLoad(string folder, Func<string, T?> load, Action<Exception> failed)
    {
        _load = load;
        _failed = failed;
        _folder = folder;
        _loading = Start(folder);
    }

    public T? Current
    {
        get
        {
            Task<T?> loading;
            lock (_lock)
                loading = _loading;
            return loading.IsCompletedSuccessfully ? loading.Result : null;
        }
    }

    public Task<T?> Loading
    {
        get
        {
            lock (_lock)
                return _loading;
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

    public void SetFolder(string folder)
    {
        lock (_lock)
        {
            if (string.Equals(_folder, folder, StringComparison.OrdinalIgnoreCase))
                return;
            _folder = folder;
            _loading = Start(folder);
        }
    }

    Task<T?> Start(string folder)
    {
        var loading = Task.Run(() => _load(folder));
        loading.ContinueWith(done =>
        {
            if (done.Result is null)
                return;
            try
            {
                Ready?.Invoke();
            }
            catch (Exception e)
            {
                _failed(e);
            }
        }, TaskContinuationOptions.OnlyOnRanToCompletion);
        return loading;
    }
}
