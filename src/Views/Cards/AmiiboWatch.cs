using System.Globalization;
using OcarinaNotes.Npln.Common;

namespace OcarinaNotes;

public sealed class AmiiboWatch : IDisposable
{
    const int PollMs = 50;
    static readonly TimeSpan DetectedAfter = TimeSpan.FromSeconds(1.5);
    static readonly TimeSpan OutcomeWait = TimeSpan.FromSeconds(4);
    static readonly TimeSpan HeardBefore = TimeSpan.FromSeconds(4);
    static readonly TimeSpan ProcessEvery = TimeSpan.FromSeconds(1);

    sealed class Wait
    {
        public required int Model { get; init; }
        public required DateTime Until { get; init; }
        public bool Read { get; set; }
        public MapValue? Commit { get; set; }
    }

    readonly Config _config;
    readonly Installer _installer;
    readonly Standin _standin;
    readonly Figures _figures;
    readonly Logger _log;
    readonly Notices _notices;
    readonly Action<int> _open;
    readonly Func<StudioAssets?> _art;
    readonly SynchronizationContext _ui;
    readonly AmiiboBlock? _block;
    readonly System.Windows.Forms.Timer _timer;
    int? _pending;
    int? _pendingModel;
    int _seenSequence;
    int _status;
    DateTime _statusSince = DateTime.UtcNow;
    bool _detectPending;
    bool _armed;
    bool _unlockHeard;
    int? _handedModel;
    Wait? _wait;
    readonly List<(int Model, DateTime At, MapValue? Fields)> _heard = new();
    DateTime _processChecked = DateTime.MinValue;
    (int Id, DateTime Started)? _process;
    DateTime _liveChecked = DateTime.MinValue;
    string? _live;
    readonly object _cache = new();

    public event Action? Changed;

    public AmiiboWatch(Config config, Installer installer, Standin standin, Logger log, Notices notices, Action<int> open, Func<StudioAssets?> art, SynchronizationContext ui)
    {
        _art = art;
        _config = config;
        _installer = installer;
        _standin = standin;
        _figures = standin.Figures;
        _log = log;
        _notices = notices;
        _open = open;
        _ui = ui;
        _block = AmiiboBlock.Open(config.StandinPort, log);
        if (_block is { } block)
        {
            var state = block.Read();
            _seenSequence = state.StatusSequence;
            _status = state.Status;
            _log.Write($"Amiibo: the reader block {AmiiboBlock.Name(config.StandinPort)} is ready (handed {state.Handed}, status {state.Status})");
        }
        standin.Services.FigureRead += (model, found) => _ui.Post(_ => Heard(model, null), null);
        standin.Services.FigureCommitted += (model, fields) => _ui.Post(_ => Heard(model, fields), null);
        _unlockHeard = _figures.Unlocked;
        _figures.UnlockedLive += () => _ui.Post(_ =>
        {
            if (_unlockHeard)
                return;
            _unlockHeard = true;
            AnnounceUnlocked();
        }, null);
        _timer = new System.Windows.Forms.Timer { Interval = PollMs };
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
    }

    public bool Unlocked => _figures.Unlocked;

    public string? NotLive()
    {
        lock (_cache)
        {
            var now = DateTime.UtcNow;
            if (now - _liveChecked < ProcessEvery)
                return _live;
            _liveChecked = now;
            _live = Liveness();
            return _live;
        }
    }

    string? Liveness()
    {
        if (!_figures.Unlocked)
            return "Cards unlock when Link first steps into Hyrule Field";
        if (!_config.OnTriforce)
            return "Cards are read on Triforce only for now.";
        if (_block is null)
            return "The touchpoint could not be set up; see the log";
        if (_installer.Installed() is null)
            return "Install the bridge to use the touchpoint";
        if (!_config.Revival)
            return "Turn revival on to use the touchpoint";
        if (PortSupport.Read(_config).Of(ProxyGroups.Reader) == Support.Unavailable)
            return "The card reader isn't available on this Triforce version";
        if (Process() is null)
            return "Start the game to use the touchpoint";
        return null;
    }

    public int? OnTouchpoint => _figures.Placed is { } placed && Process() is { } process && placed.Process == process.Id && placed.Started == process.Started ? placed.Model : null;

    (int Id, DateTime Started)? Process()
    {
        lock (_cache)
        {
            var now = DateTime.UtcNow;
            if (now - _processChecked >= ProcessEvery)
            {
                _processChecked = now;
                _process = _installer.GameProcess(_config.GameFolder);
            }
            return _process;
        }
    }

    public string? Put(int model)
    {
        if (NotLive() is { } why)
            return why;
        if (!_figures.Owns(model) || FigureTable.Find(model) is not { } figure)
            return "That card is not in your deck yet";
        var placed = _installer.PlaceFigure(model, figure.IdBytes);
        if (!placed.Ok)
            return placed.Message;
        var process = Process()!.Value;
        _pending = _block!.Hand(placed.Message);
        _pendingModel = model;
        _figures.Place(new PlacedFigure(model, process.Id, process.Started));
        _log.Write($"Amiibo: {figure.Name} ({model}) is put on the touchpoint as {placed.Message} (request {_pending})");
        Changed?.Invoke();
        return null;
    }

    public void TakeOff()
    {
        if (_block is null || OnTouchpoint is not { } model)
            return;
        _pending = _block.Hand(null);
        _pendingModel = null;
        _figures.Place(null);
        _log.Write($"Amiibo: {FigureTable.Find(model)?.Name} ({model}) is taken off the touchpoint (request {_pending})");
        Changed?.Invoke();
    }

    void Poll()
    {
        if (_figures.Placed is { } placed && (Process() is not { } running || running.Id != placed.Process || running.Started != placed.Started))
        {
            _figures.Place(null);
            _handedModel = null;
            _wait = null;
            _detectPending = false;
            if (_pending is not null)
            {
                _block?.Withdraw();
                _pending = null;
            }
            _log.Write("Amiibo: the game closed, so the touchpoint is empty");
            Changed?.Invoke();
        }
        if (_block is null)
            return;
        var state = _block.Read();
        var now = DateTime.UtcNow;
        if (_pending is { } pending && state.Handed - pending >= 0)
        {
            _pending = null;
            _handedModel = _pendingModel;
            _detectPending = _pendingModel is not null;
            _armed = _pendingModel is not null;
        }
        if (state.StatusSequence != _seenSequence)
        {
            var jumps = state.StatusSequence - _seenSequence;
            _seenSequence = state.StatusSequence;
            var before = _status;
            _status = state.Status;
            _statusSince = now;
            Status(before, state.Status, jumps, now);
        }
        if (_detectPending && _status == 1 && now - _statusSince >= DetectedAfter && _handedModel is { } detected)
        {
            _detectPending = false;
            Announce(detected, "Card detected. Use the amiibo item!");
        }
        if (_wait is { } wait && now >= wait.Until)
        {
            _wait = null;
            Resolve(wait);
        }
    }

    void Status(int before, int now, int jumps, DateTime at)
    {
        if (now is 4 or 5)
        {
            _detectPending = false;
            if (_handedModel is { } refused)
                Announce(refused, "Triforce could not read this card.");
            return;
        }
        if (now is not (2 or 3))
            return;
        _detectPending = false;
        var fresh = _armed || before is not (2 or 3) || jumps > 1;
        _armed = false;
        if (!fresh || _wait is not null || _handedModel is not { } model)
            return;
        var wait = new Wait { Model = model, Until = at + OutcomeWait };
        _heard.RemoveAll(h => at - h.At > HeardBefore);
        foreach (var (_, _, fields) in _heard.Where(h => h.Model == model))
            Take(wait, fields);
        _heard.Clear();
        _wait = wait;
    }

    void Heard(int model, MapValue? fields)
    {
        if (_wait is { } wait && wait.Model == model)
        {
            Take(wait, fields);
            return;
        }
        var now = DateTime.UtcNow;
        _heard.RemoveAll(h => now - h.At > HeardBefore);
        _heard.Add((model, now, fields));
    }

    static void Take(Wait wait, MapValue? fields)
    {
        if (fields is not null)
            wait.Commit ??= fields;
        else
            wait.Read = true;
    }

    void Resolve(Wait wait)
    {
        string? text = null;
        if (wait.Commit is { } commit)
        {
            var usage = commit.Fields.TryGetValue("usage_count", out var u) && u.ValueTypeCase == Value.ValueTypeOneofCase.IntegerValue ? u.IntegerValue : (long?)null;
            text = FigureTable.Find(wait.Model) is { Limited: false }
                ? "The game gave its mask."
                : usage == 0 ? "The bonus was spent. The game dropped items." : "The game dropped items.";
        }
        else if (wait.Read)
            text = "Already used today. The game gave nothing.";
        else if (_standin.Connected)
            text = "The game read it and gave nothing.";
        _log.Write($"Amiibo: the scan of {wait.Model} heard {(wait.Commit is not null ? "a commit" : wait.Read ? "a read alone" : "nothing")}; {text ?? "no notice, the game is not connected"}");
        if (text is not null)
            Announce(wait.Model, text);
    }

    void AnnounceUnlocked()
    {
        _log.Write("Amiibo: Hyrule Field is discovered, so amiibo are unlocked");
        var figure = FigureTable.Find(FigureTable.First);
        Bitmap? card = null;
        if (figure is not null)
            try
            {
                card = CardArt.Notice(figure, _art());
            }
            catch (Exception e)
            {
                _log.Write($"Amiibo: the unlock notice's card could not be drawn: {e.GetType().Name}: {e.Message}");
            }
        _notices.Show(new Notice(
            $"Amiibo Cards · {When.Time(DateTime.Now)}",
            "amiibo have been unlocked!",
            figure?.Name,
            Kit.Gold,
            false,
            card is null ? null : () => card,
            () => _open(FigureTable.First)));
    }

    void Announce(int model, string title)
    {
        if (!_config.AmiiboNotices)
            return;
        var figure = FigureTable.Find(model);
        Bitmap? card = null;
        if (figure is not null)
        {
            try
            {
                card = CardArt.Notice(figure, _art());
            }
            catch (Exception e)
            {
                _log.Write($"Amiibo: the notice's card could not be drawn: {e.GetType().Name}: {e.Message}");
            }
        }
        _notices.Show(new Notice(
            $"Amiibo Cards · {When.Time(DateTime.Now)}",
            title,
            figure?.Name,
            Kit.Rim,
            false,
            card is null ? null : () => card,
            () => _open(model)));
    }

    public void Dispose()
    {
        _timer.Dispose();
        _block?.Dispose();
    }
}
