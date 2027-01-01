namespace OcarinaNotes;

public sealed class InstallLoad<T> where T : class
{
    readonly Func<GameSource, T?> _load;
    readonly Action<Exception> _failed;
    readonly object _lock = new();
    GameSource _source;
    Task<T?> _loading;

    public event Action? Ready;

    public InstallLoad(GameSource source, Func<GameSource, T?> load, Action<Exception> failed)
    {
        _load = load;
        _failed = failed;
        _source = source;
        _loading = Start(source);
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

    public GameSource Source
    {
        get
        {
            lock (_lock)
                return _source;
        }
    }

    public void SetSource(GameSource source)
    {
        lock (_lock)
        {
            if (_source.Same(source))
                return;
            _source = source;
            _loading = Start(source);
        }
    }

    Task<T?> Start(GameSource source)
    {
        var loading = Task.Run(() => _load(source));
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
