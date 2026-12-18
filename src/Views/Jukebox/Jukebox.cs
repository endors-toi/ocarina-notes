namespace OcarinaNotes;

public sealed record JukeboxAlbum(string Title, string Initials, string? Area, string? Age, string? Floor);

public sealed record JukeboxOption(string Label, IReadOnlyList<BgmSet> Set);

public enum JukeboxControlKind
{
    Choice,
    Fader,
    Step
}

public sealed record JukeboxControl(JukeboxControlKind Kind, string Label, IReadOnlyList<JukeboxOption> Options, int Local, IReadOnlyList<IReadOnlyList<BgmSet>> Stages, bool Once)
{
    public static JukeboxControl Choice(string label, JukeboxOption[] options, bool once = false) => new(JukeboxControlKind.Choice, label, options, -1, Array.Empty<IReadOnlyList<BgmSet>>(), once);

    public static JukeboxControl Fader(string label, int local) => new(JukeboxControlKind.Fader, label, Array.Empty<JukeboxOption>(), local, Array.Empty<IReadOnlyList<BgmSet>>(), false);

    public static JukeboxControl Step(string label, BgmSet[][] stages) => new(JukeboxControlKind.Step, label, Array.Empty<JukeboxOption>(), -1, stages, false);
}

public sealed record JukeboxValues(IReadOnlyList<BgmSet> Start, IReadOnlyList<BgmSet> Then)
{
    public static readonly JukeboxValues None = new(Array.Empty<BgmSet>(), Array.Empty<BgmSet>());
}

public sealed record JukeboxTrack(string Title, int Album, string? Piece, string? Stream, IReadOnlyList<BgmSet> Start, IReadOnlyList<BgmSet> Then, IReadOnlyList<JukeboxControl> Controls)
{
    public JukeboxAlbum AlbumOf => JukeboxTable.Albums[Album];
}

public enum JukeboxSpotKind
{
    Area,
    Battle,
    Moment
}

public sealed record JukeboxSpot(string Title, string? Piece, string? Stream, string Layer, JukeboxSpotKind Kind)
{
    public string Ident => Stream ?? Piece ?? "";
}

public sealed record JukeboxPlaceAge(string Location, string? Music, bool Resting, bool Middle, IReadOnlyList<JukeboxSpot> Spots);

public sealed record JukeboxPlace(string Button, int X, int Y, bool Dungeon, JukeboxPlaceAge? Child, JukeboxPlaceAge? Adult)
{
    public JukeboxPlaceAge? At(JukeboxAge age) => age == JukeboxAge.Child ? Child : Adult;

    public bool Offers(JukeboxAge age) => At(age) is not null;
}

public sealed class Jukebox : IDisposable, IAudioSource
{
    public const int Rate = BgmPlayer.Rate;
    public const long Step = 10L * Rate;
    const long RestCheck = Rate / 50;
    const int ClockKept = 600;
    const float RampPerSample = 1f / (AudioOut.Rate * 30 / 1000);
    const float SwapPerSample = 1f / (AudioOut.Rate * 120 / 1000);

    sealed class Outgoing
    {
        public required JukeboxScene Scene;
        public bool Ramp;
        public float Level = 1;
    }

    readonly Config _config;
    readonly Logger _log;
    readonly BgmGraph _graph;
    readonly SynchronizationContext _ui;
    readonly Action _saveConfig;
    readonly AudioOut _out;
    readonly object _lock = new();
    readonly List<Outgoing> _outgoing = new();
    readonly List<JukeboxAction> _actions = new();
    readonly List<Action> _queued = new();
    JukeboxState _state;
    JukeboxState _origin;
    JukeboxScene? _scene;
    int _seed;
    int _cursor;
    bool _playing;
    float _ramp;
    bool _seeking;
    long _seekTarget;
    bool _waiting;
    bool _posted;
    int _frontVersion = -1;
    bool _closed;
    float[] _scratch = Array.Empty<float>();

    public event Action? Changed;
    public event Action? FrontChanged;

    public Jukebox(Config config, Logger log, BgmGraph graph, SynchronizationContext ui, Action saveConfig)
    {
        _config = config;
        _log = log;
        _graph = graph;
        _ui = ui;
        _saveConfig = saveConfig;
        _out = new AudioOut(log, "Jukebox", why => $"Jukebox: Windows' audio output failed ({why}); the music pauses", this);
        _state = _origin = Remembered(config);
        graph.Ready += () => _ui.Post(_ => ScoreReady(), null);
    }

    static JukeboxState Remembered(Config config)
    {
        var place = Array.FindIndex(JukeboxTable.Places, p => p.Button == config.JukeboxPlace);
        if (place < 0)
            place = Math.Max(0, Array.FindIndex(JukeboxTable.Places, p => p.Button == "KokiriForest"));
        var age = Enum.TryParse<JukeboxAge>(config.JukeboxAge, out var a) ? a : JukeboxAge.Child;
        var p = JukeboxTable.Places.Length > 0 ? JukeboxTable.Places[place] : null;
        if (p is not null && !p.Offers(age))
            age = age == JukeboxAge.Child ? JukeboxAge.Adult : JukeboxAge.Child;
        var spot = -1;
        if (p?.At(age) is { } here && config.JukeboxSpot.Length > 0)
            spot = here.Spots.ToList().FindIndex(s => s.Ident == config.JukeboxSpot);
        var link = Enum.TryParse<JukeboxLink>(config.JukeboxLink, out var l) ? l : JukeboxLink.Running;
        return new JukeboxState(JukeboxMode.Place, place, spot, -1, age, JukeboxClock.Ticks(config.JukeboxClock), link);
    }

    public JukeboxState State
    {
        get
        {
            lock (_lock)
                return _state;
        }
    }

    public bool Playing => _playing;

#if DEBUG
    public BgmScore? Score => _graph.Current;
#endif

    public bool HasPlayed { get; private set; }

    public bool Started
    {
        get
        {
            lock (_lock)
                return _scene is not null;
        }
    }

    public bool Loading
    {
        get
        {
            lock (_lock)
                return _playing && (_scene is null || _scene.Holding) || _seeking;
        }
    }

    public double Clock
    {
        get
        {
            lock (_lock)
                return (_seeking ? _seekTarget : _scene?.Clock ?? 0) / (double)Rate;
        }
    }

    public double End
    {
        get
        {
            lock (_lock)
            {
                var end = _scene?.Clock ?? 0;
                if (_seeking)
                    end = Math.Max(end, _seekTarget);
                if (_actions.Count > 0)
                    end = Math.Max(end, _actions[^1].At);
                return end / (double)Rate;
            }
        }
    }

    public IReadOnlyList<double> Marks
    {
        get
        {
            lock (_lock)
                return _actions.Select(a => a.At / (double)Rate).ToList();
        }
    }

    public int Seconds
    {
        get
        {
            lock (_lock)
                return _scene?.Seconds ?? JukeboxClock.Seconds(_state.Clock);
        }
    }

    public string? FrontPiece
    {
        get
        {
            lock (_lock)
                return _scene?.FrontPiece;
        }
    }

    public JukeboxTrack? FrontTrack
    {
        get
        {
            lock (_lock)
                return _scene?.FrontTrack ?? (_state.Mode == JukeboxMode.Track ? _state.TrackOf : null);
        }
    }

    public IReadOnlyList<BgmSound> Sounding()
    {
        lock (_lock)
            return _scene?.Sounding() ?? Array.Empty<BgmSound>();
    }

    public bool Reads(int global)
    {
        lock (_lock)
            return _scene?.Reads(global) ?? false;
    }

    public int Choice(int control)
    {
        lock (_lock)
            return _scene?.Choice(control) ?? -1;
    }

    public float FaderValue(int control)
    {
        lock (_lock)
            return _scene?.FaderValue(control) ?? float.NaN;
    }

    public int StepsTaken(int control)
    {
        lock (_lock)
            return _scene?.StepsTaken(control) ?? 0;
    }

    void ScoreReady()
    {
        if (_waiting)
        {
            _waiting = false;
            Play();
        }
    }

    public void PlayPause()
    {
        if (_playing)
            Pause();
        else
            Play();
    }

    public void Play()
    {
        if (_closed)
            return;
        if (!Started)
        {
            if (_graph.Current is not { } score)
            {
                if (!_waiting)
                    _log.Write("Jukebox: the game's score is not read yet; the music starts once it is");
                _waiting = true;
                return;
            }
            Origin(score);
        }
        lock (_lock)
            _playing = true;
        HasPlayed = true;
        _out.Open();
        _out.Wake();
        Raise();
    }

    public void Pause()
    {
        if (!_playing)
            return;
        lock (_lock)
            _playing = false;
        Raise();
        Persist(true);
    }

    void Origin(BgmScore score)
    {
        JukeboxScene scene;
        lock (_lock)
        {
            _origin = _state with { Clock = _scene is { } running ? running.State.At(running.Clock) : _state.Clock };
            _seed = Environment.TickCount & int.MaxValue;
            _actions.Clear();
            _cursor = 0;
            if (_scene is { } old)
            {
                old.StopAll();
                _outgoing.Add(new Outgoing { Scene = old });
            }
            scene = new JukeboxScene(score, _log, _seed, _origin);
            scene.Start();
            _scene = scene;
            _state = scene.State;
        }
        _log.Write($"Jukebox: listening begins at {Describe(_origin)}: {scene.Describe()}, seed {_seed}");
    }

    static string Describe(JukeboxState s) => s.Mode == JukeboxMode.Track
        ? $"the track {s.TrackOf?.Title ?? "none"}"
        : $"{s.PlaceOf?.Button ?? "nowhere"}, {s.SpotOf?.Title ?? "outdoors"}, {s.Age}, {JukeboxClock.Text(JukeboxClock.Seconds(s.Clock))}, {s.Link}";

    void Act(Func<long, JukeboxAction> make, JukeboxState next)
    {
        if (_closed)
            return;
        if (_seeking)
        {
            _queued.Add(() => Act(make, next));
            return;
        }
        string? line = null;
        lock (_lock)
        {
            if (_scene is not { } scene)
                _state = next;
            else
            {
                var action = make(scene.Clock);
                if (_cursor < _actions.Count)
                    _actions.RemoveRange(_cursor, _actions.Count - _cursor);
                _actions.Add(action);
                _cursor = _actions.Count;
                scene.Apply(action);
                _state = scene.State;
                line = $"Jukebox: {action} at {scene.Clock / (double)Rate:0.000} s, the clock at {JukeboxClock.Text(scene.Seconds)}: {scene.Describe()}";
            }
        }
        if (line is not null)
            _log.Write(line);
        Raise();
    }

    public void Move(int place, int spot, JukeboxAge age)
    {
        if (place < 0 || place >= JukeboxTable.Places.Length || !JukeboxTable.Places[place].Offers(age))
            return;
        var next = _state with { Mode = JukeboxMode.Place, Place = place, Spot = spot, Age = age };
        if (_state.Mode == JukeboxMode.Track)
        {
            _state = next;
            Restart();
            return;
        }
        if (next == _state)
            return;
        Act(at => new JukeboxMove(at, place, spot, age, false), next);
    }

    public void SetAge(JukeboxAge age)
    {
        var s = _state;
        if (s.Mode != JukeboxMode.Place || s.Age == age || s.PlaceOf is not { } place || !place.Offers(age))
            return;
        Move(s.Place, -1, age);
    }

    public void SunSong()
    {
        var s = _state;
        var middle = s.Mode == JukeboxMode.Place && s.Here is { Middle: true };
        Act(at => new JukeboxSunSong(at), s with { Clock = JukeboxClock.Ticks(JukeboxClock.SunSong(JukeboxClock.Seconds(s.Clock), middle)) });
    }

    public void SetClock(int seconds) => Act(at => new JukeboxClockSet(at, seconds), _state with { Clock = JukeboxClock.Ticks(seconds) });

    public void SetLink(JukeboxLink link)
    {
        if (link == _state.Link)
            return;
        Act(at => new JukeboxLinkChange(at, link), _state with { Link = link });
    }

    public void Choose(int control, int option) => Act(at => new JukeboxChoose(at, control, option), _state);

    public void Fade(int control, float value) => Act(at => new JukeboxFaderMove(at, control, value), _state);

    public void Advance(int control) => Act(at => new JukeboxStepTaken(at, control), _state);

    public void PlayTrack(int track)
    {
        if (track < 0 || track >= JukeboxTable.Tracks.Length || _closed)
            return;
        _state = _state with { Mode = JukeboxMode.Track, Track = track };
        Restart();
        Play();
    }

    void Restart()
    {
        if (_seeking)
        {
            var wanted = _state;
            _queued.Add(() =>
            {
                _state = wanted;
                Restart();
            });
            return;
        }
        if (Started && _graph.Current is { } score)
            Origin(score);
        Raise();
    }

    public void Rewind() => Seek(Math.Max(0, (long)Math.Round(Clock * Rate) - Step));

    public void FastForward() => Seek((long)Math.Round(Clock * Rate) + Step);

    public void SeekTo(double seconds) => Seek((long)Math.Round(Math.Max(0, seconds) * Rate));

    void Seek(long target)
    {
        if (_closed || _seeking || _graph.Current is not { } score)
            return;
        JukeboxState origin;
        int seed;
        List<JukeboxAction> log;
        lock (_lock)
        {
            if (_scene is null)
                return;
            origin = _origin;
            seed = _seed;
            log = _actions.ToList();
            _seeking = true;
            _seekTarget = Math.Max(0, target);
        }
        target = _seekTarget;
        Raise();
        Task.Run(() =>
        {
            JukeboxScene? built = null;
            var added = new List<JukeboxAction>();
            var applied = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                built = Replay(score, _log, origin, seed, log, target, added, out applied);
                _log.Write($"Jukebox: replayed to {target / (double)Rate:0.000} s in {watch.ElapsedMilliseconds} ms ({applied} logged action(s){(added.Count > 0 ? $", {added.Count} taken past the log's end" : "")}): {built.Describe()}");
            }
            catch (Exception e)
            {
                _log.Write($"Jukebox: the replay to {target / (double)Rate:0.000} s failed ({e.GetType().Name}: {e.Message}); the music plays on");
                built?.Release();
                built = null;
            }
            _ui.Post(_ => Swap(built, log, added, applied), null);
        });
    }

    public static JukeboxScene Replay(BgmScore score, Logger log, JukeboxState origin, int seed, IReadOnlyList<JukeboxAction> actions, long target, List<JukeboxAction> added, out int applied)
    {
        var scene = new JukeboxScene(score, log, seed, origin) { Quiet = true };
        scene.Start();
        var i = 0;
        while (i < actions.Count && actions[i].At <= target)
        {
            scene.Advance(actions[i].At - scene.Clock);
            scene.Apply(actions[i]);
            i++;
        }
        applied = i;
        if (i < actions.Count)
        {
            scene.Advance(target - scene.Clock);
            return scene;
        }
        while (scene.Clock < target)
        {
            scene.Advance(Math.Min(RestCheck, target - scene.Clock));
            if (scene.Returning)
            {
                var back = Return(scene);
                added.Add(back);
                scene.Apply(back);
            }
        }
        return scene;
    }

    static JukeboxAction Return(JukeboxScene scene) => new JukeboxMove(scene.Clock, scene.State.Place, -1, scene.State.Age, true);

    void Swap(JukeboxScene? built, List<JukeboxAction> log, List<JukeboxAction> added, int applied)
    {
        lock (_lock)
        {
            if (built is not null && !_closed)
            {
                if (_scene is { } old)
                    _outgoing.Add(new Outgoing { Scene = old, Ramp = true });
                built.Wake();
                _scene = built;
                _actions.Clear();
                _actions.AddRange(log);
                _actions.AddRange(added);
                _cursor = applied + added.Count;
                _state = built.State;
            }
            else
                built?.Release();
            _seeking = false;
        }
        _out.Wake();
        Raise();
        var queued = _queued.ToList();
        _queued.Clear();
        foreach (var action in queued)
            action();
    }

    void Raise()
    {
        Persist();
        Safe(Changed);
        int version;
        lock (_lock)
            version = _scene?.FrontVersion ?? -1;
        if (version != _frontVersion)
        {
            _frontVersion = version;
            Safe(FrontChanged);
        }
    }

    void Persist(bool clock = false)
    {
        var s = _state;
        if (s.PlaceOf is not { } place)
            return;
        var spot = s.Mode == JukeboxMode.Place ? s.SpotOf?.Ident ?? "" : _config.JukeboxSpot;
        var seconds = Seconds;
        var drift = Math.Abs(seconds - _config.JukeboxClock);
        var moved = Math.Min(drift, JukeboxClock.DaySeconds - drift) >= (clock ? 1 : ClockKept);
        var changed = _config.JukeboxPlace != place.Button || _config.JukeboxSpot != spot || _config.JukeboxAge != s.Age.ToString() ||
            _config.JukeboxLink != s.Link.ToString() || moved;
        if (!changed)
            return;
        _config.JukeboxPlace = place.Button;
        _config.JukeboxSpot = spot;
        _config.JukeboxAge = s.Age.ToString();
        _config.JukeboxClock = seconds;
        _config.JukeboxLink = s.Link.ToString();
        _saveConfig();
    }

    void Safe(Action? handler)
    {
        if (handler is null)
            return;
        try
        {
            handler();
        }
        catch (Exception e)
        {
            _log.Write($"Jukebox: a view could not follow the player: {e.GetType().Name}: {e.Message}");
        }
    }

    public bool Busy
    {
        get
        {
            lock (_lock)
                return _outgoing.Count > 0 || _scene is not null && (_playing || _ramp > 0);
        }
    }

    public bool Mix(float[] mix, int frames)
    {
        var volume = Math.Clamp(_config.JukeboxVolume, 0, 100) / 100f;
        var gain = volume * volume;
        var silent = true;
        var changed = false;
        List<string>? lines = null;
        lock (_lock)
        {
            if (_scratch.Length < frames * AudioOut.Channels)
                _scratch = new float[frames * AudioOut.Channels];
            for (var o = _outgoing.Count - 1; o >= 0; o--)
            {
                var outgoing = _outgoing[o];
                Array.Clear(_scratch, 0, frames * AudioOut.Channels);
                outgoing.Scene.Mix(_scratch, 0, frames);
                for (var i = 0; i < frames; i++)
                {
                    var level = outgoing.Ramp ? (outgoing.Level = Math.Max(0, outgoing.Level - SwapPerSample)) : 1f;
                    var g = level * gain * _ramp;
                    mix[i * 2] += _scratch[i * 2] * g;
                    mix[i * 2 + 1] += _scratch[i * 2 + 1] * g;
                }
                silent = false;
                if (outgoing.Ramp && outgoing.Level <= 0 || outgoing.Scene.Silent)
                {
                    outgoing.Scene.Release();
                    _outgoing.RemoveAt(o);
                }
            }
            if (_scene is { } scene && (_playing || _ramp > 0))
            {
                Array.Clear(_scratch, 0, frames * AudioOut.Channels);
                var done = 0;
                while (done < frames)
                {
                    if (_cursor < _actions.Count && _actions[_cursor].At <= scene.Clock)
                    {
                        var action = _actions[_cursor++];
                        scene.Apply(action);
                        _state = scene.State;
                        (lines ??= new()).Add($"Jukebox: replays {action}, the clock at {JukeboxClock.Text(scene.Seconds)}: {scene.Describe()}");
                        changed = true;
                        continue;
                    }
                    var span = frames - done;
                    if (_cursor < _actions.Count)
                        span = (int)Math.Min(span, _actions[_cursor].At - scene.Clock);
                    if (!scene.Mix(_scratch, done, span))
                        break;
                    done += span;
                }
                if (!_seeking && _cursor == _actions.Count && scene.Returning)
                {
                    var back = Return(scene);
                    _actions.Add(back);
                    _cursor = _actions.Count;
                    scene.Apply(back);
                    _state = scene.State;
                    (lines ??= new()).Add($"Jukebox: {back} at {scene.Clock / (double)Rate:0.000} s, the piece came to rest: {scene.Describe()}");
                    changed = true;
                }
                var target = _playing ? 1f : 0f;
                for (var i = 0; i < frames; i++)
                {
                    _ramp = target > _ramp ? Math.Min(target, _ramp + RampPerSample) : Math.Max(target, _ramp - RampPerSample);
                    mix[i * 2] += _scratch[i * 2] * _ramp * gain;
                    mix[i * 2 + 1] += _scratch[i * 2 + 1] * _ramp * gain;
                }
                silent = false;
                if (scene.FrontVersion != _frontVersion)
                    changed = true;
            }
        }
        if (lines is not null)
            foreach (var line in lines)
                _log.Write(line);
        if (changed && !_posted)
        {
            _posted = true;
            _ui.Post(_ =>
            {
                _posted = false;
                Raise();
            }, null);
        }
        return silent;
    }

    public void Failed()
    {
        lock (_lock)
        {
            if (!_playing)
                return;
            _playing = false;
            _ramp = 0;
        }
        _ui.Post(_ => Raise(), null);
    }

    public void Dispose()
    {
        if (_closed)
            return;
        Persist(true);
        _closed = true;
        lock (_lock)
        {
            _playing = false;
            _ramp = 0;
        }
        _out.Dispose(TimeSpan.FromSeconds(2));
        lock (_lock)
        {
            _scene?.Release();
            _scene = null;
            foreach (var outgoing in _outgoing)
                outgoing.Scene.Release();
            _outgoing.Clear();
        }
    }
}
