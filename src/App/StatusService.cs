namespace OcarinaNotes;

public enum ConnectionKind
{
    Waiting,
    GameRunning,
    Connected,
    Attention
}

public sealed record Connection(ConnectionKind Kind, string? Problem = null)
{
    public static readonly Connection Starting = new(ConnectionKind.Waiting);

    public string Title => Kind switch
    {
        ConnectionKind.Connected => "Connected",
        ConnectionKind.GameRunning => "Game running",
        ConnectionKind.Attention => "Needs attention",
        _ => "Waiting for the game"
    };
}

public sealed class StatusService
{
    public const string GameRunning = "Game running — not connected";
    const string Connected = "Connected — ";

    readonly Config _config;
    readonly Logger _log;
    readonly Installer _installer;
    readonly Standin _standin;
    readonly ManualResetEventSlim _wake = new();
    volatile bool _stopping;
    string _status = "";
    string _logged = "";

    public event Action<string, Connection>? StatusChanged;

    public event Action<Port>? BridgePutBack;

    public event Action? Looked;

    public StatusService(Config config, Logger log, Installer installer, Standin standin)
    {
        _config = config;
        _log = log;
        _installer = installer;
        _standin = standin;
    }

    public void Refresh() => _wake.Set();

    public void Stop()
    {
        _stopping = true;
        _wake.Set();
    }

    public void Run()
    {
        while (!_stopping)
        {
            try
            {
                Tick();
            }
            catch (Exception e)
            {
                _log.Write($"Status check failed: {e.Message}");
            }
            _wake.Wait(TimeSpan.FromSeconds(Math.Max(1, _config.PollSeconds)));
            _wake.Reset();
        }
    }

    (string Text, Connection State) Compose()
    {
        var status = _installer.Status();
        if (status != GameRunning)
            return (status, Installed(status));
        var port = _config.Selected;
        if (ProxyLog.NewestSessionStoodDown(port))
            return ProxyLog.NewestSessionGroups(port)?.OtherGame == true
                ? ("Not the game version Ocarina Notes knows", new Connection(ConnectionKind.Attention, "Unknown game version"))
                : ($"Zelda Notes isn't available on this {port.Name} version", new Connection(ConnectionKind.Attention, $"ZELDA NOTES unavailable on this {port.Name} version"));
        if (_standin.Failure is not null)
            return ("Stand-in failed — see log", new Connection(ConnectionKind.Attention, "Stand-in failed to start"));
        if (_standin.Connected)
            return ($"{Connected}{_standin.Recorded} call{(_standin.Recorded == 1 ? "" : "s")} recorded", new Connection(ConnectionKind.Connected));
        return (status, new Connection(ConnectionKind.GameRunning));
    }

    static Connection Installed(string status) => status switch
    {
        Installer.NotInstalledStatus => new Connection(ConnectionKind.Attention, "Bridge not installed"),
        Installer.ProxyMissingStatus => new Connection(ConnectionKind.Attention, "Bridge missing"),
        Installer.ProxyStaleStatus => new Connection(ConnectionKind.Attention, "Bridge out of date"),
        Installer.OtherGameStatus => new Connection(ConnectionKind.Attention, "Unknown game version"),
        _ => new Connection(ConnectionKind.Waiting)
    };

    void Tick()
    {
        foreach (var port in _installer.PutBack())
            BridgePutBack?.Invoke(port);
        Looked?.Invoke();
        var (status, state) = Compose();
        if (status == _status)
            return;
        _status = status;
        var kind = status.StartsWith(Connected, StringComparison.Ordinal) ? Connected : status;
        if (kind != _logged)
        {
            _logged = kind;
            _log.Write($"Status: {status}");
        }
        StatusChanged?.Invoke(status, state);
    }
}
