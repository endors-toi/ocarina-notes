namespace OcarinaNotes;

public sealed record BgmSound(string Key, bool Tail, float Level, int Layer);

public sealed record BgmRequest(string Scene, string Area, string Battle);

public sealed class BgmPlayer
{
    public const int Rate = 48000;
    const float Scale = 1f / 32768;
    const int Declick = Rate * 5 / 1000;
    const int MaxDepth = 64;
    const int MaxPasses = 16;
    const int LookDepth = 8;
    const int HistoryKept = 4;
    const int MaxPerInstant = 512;
    const double ShortestStop = 0.5;

    sealed class Slot
    {
        public BwavInfo? Info;
        public short[]? Left;
        public short[]? Right;
        public bool Loading;
        public bool Failed;
    }

    sealed class Voice
    {
        public string Key = "";
        public Slot? Slot;
        public long Position;
        public bool Wrap;
        public bool Tail;
        public bool Done;
        public float Volume = 1;
        public int VolumeLocal = -1;
        public float Gain = -1;
        public BgmCurve FadeInCurve;
        public int FadeInLength;
        public long Age;
        public BgmCurve FadeCurve;
        public int FadeLength;
        public int FadeDone;
        public long StopAt = -1;

        public long Length => Slot?.Info?.Samples ?? 0;

        public void Fade(BgmCurve curve, double seconds)
        {
            if (curve == BgmCurve.None && seconds > 0)
            {
                StopAfter((long)Math.Round(seconds * Rate));
                return;
            }
            var length = Math.Max((int)Math.Round(seconds * Rate), Declick);
            if (FadeLength > 0 && FadeLength - FadeDone <= length)
                return;
            FadeCurve = curve == BgmCurve.None ? BgmCurve.Linear : curve;
            FadeLength = length;
            FadeDone = 0;
        }

        public void StopAfter(long samples)
        {
            var at = Age + Math.Max(samples - Declick, 0);
            if (StopAt < 0 || at < StopAt)
                StopAt = at;
            Declicking();
        }

        public void Declicking()
        {
            if (FadeLength == 0 && StopAt >= 0 && Age >= StopAt)
            {
                FadeCurve = BgmCurve.Linear;
                FadeLength = Declick;
                FadeDone = 0;
            }
        }

        public void Wrapped()
        {
            if (!Wrap || Slot?.Info is not { LoopEnd: { } end } info)
                return;
            var start = info.LoopStart ?? 0;
            if (end > start && Position >= end)
                Position = start + (Position - start) % (end - start);
        }

        public bool Ended()
        {
            if (!Wrap && Position >= Length || FadeLength > 0 && FadeDone >= FadeLength)
                Done = true;
            return Done;
        }

        public void Skip(long samples)
        {
            while (samples > 0 && !Ended())
            {
                var step = samples;
                if (!Wrap)
                    step = Math.Min(step, Length - Position);
                if (FadeLength > 0)
                    step = Math.Min(step, FadeLength - FadeDone);
                else if (StopAt >= 0)
                    step = Math.Min(step, Math.Max(StopAt - Age, 1));
                Position += step;
                Wrapped();
                Age += step;
                if (FadeLength > 0)
                    FadeDone += (int)step;
                else
                    Declicking();
                samples -= step;
            }
        }
    }

    sealed class Activation
    {
        public int Node;
        public long Start;
        public long? End;
        public Voice? Voice;
        public BgmTransition? Leaving;
    }

    enum EventKind
    {
        End,
        Leave,
        Enter
    }

    sealed record Event(long At, long Order, EventKind Kind, Activation? Activation, int Node, BgmParam? Param);

    readonly BgmPiece _piece;
    readonly string _folder;
    readonly Logger _log;
    readonly Random _random;
    readonly object _lock = new();
    readonly BgmValue[] _globals;
    readonly BgmValue[] _locals;
    readonly Dictionary<string, Slot> _slots = new(StringComparer.Ordinal);
    readonly List<Activation> _active = new();
    readonly List<(int Node, BgmParam? Param)> _pending = new();
    readonly List<Event> _events = new();
    readonly List<Voice> _voices = new();
    readonly Dictionary<int, long> _continued = new();
    readonly Dictionary<int, List<int>> _history = new();
    readonly HashSet<string> _reported = new(StringComparer.Ordinal);
    long _clock;
    long _order;
    bool _begun;
    bool _holding;
    bool _stopping;
    bool _released;
    bool _dirty;
    bool _quiet;

    public BgmPlayer(BgmPiece piece, BgmScore score, int seed, Logger log)
    {
        _piece = piece;
        _folder = score.Folder;
        _log = log;
        _random = new Random(seed);
        _globals = score.Globals.Select(g => g.Initial).ToArray();
        _locals = piece.Locals.Select(l => l.Initial).ToArray();
        foreach (var key in piece.Keys)
        {
            var info = score.Header(key);
            var slot = new Slot { Info = info is { Rate: Rate } ? info : null };
            if (slot.Info is null)
            {
                slot.Failed = true;
                Report(key, info is null ? new FileNotFoundException() : new InvalidDataException($"it runs at {info.Rate} Hz, not {Rate}"));
            }
            _slots[key] = slot;
        }
    }

    public string Piece => _piece.Name;

    public double Seconds => Interlocked.Read(ref _clock) / (double)Rate;

    public bool Rested
    {
        get
        {
            lock (_lock)
                return _begun && !_stopping && _active.Count == 0 && _pending.Count == 0 && _events.Count == 0 && _voices.Count == 0;
        }
    }

    public bool Finished
    {
        get
        {
            lock (_lock)
                return _stopping && _voices.Count == 0;
        }
    }

    public bool Holding
    {
        get
        {
            lock (_lock)
            {
                if (_holding && !_slots.Values.Any(s => s.Loading))
                    _holding = false;
                return _holding;
            }
        }
    }

    public bool Quiet
    {
        get
        {
            lock (_lock)
                return _quiet;
        }
        set
        {
            lock (_lock)
                _quiet = value;
        }
    }

    public bool Reads(int global) => _piece.Reads(new[] { global });

    string StreamPath(string key) => Path.Combine(_folder, "romfs", BgmGraph.Streams, key + ".bwav");

    void Report(string key, Exception e)
    {
        lock (_reported)
            if (!_reported.Add(key))
                return;
        var why = e is FileNotFoundException or DirectoryNotFoundException ? "it is missing" : $"{e.GetType().Name}: {e.Message}";
        _log.Write($"Jukebox: the stream {key} could not be read ({why}); its part of {_piece.Name} runs silent");
    }

    public static readonly int[] ClockGlobals = { 5, 6, 7 };

    static (BgmValue[] Locals, BgmValue[] Globals) Requested(BgmPiece piece, BgmScore score, BgmRequest request, IEnumerable<BgmSet> start)
    {
        var globals = score.Globals.Select(g => g.Initial).ToArray();
        var locals = piece.Locals.Select(l => l.Initial).ToArray();
        if (globals.Length > 12)
        {
            globals[0] = BgmValue.Of("");
            globals[10] = BgmValue.Of(request.Scene);
            globals[11] = BgmValue.Of(request.Area);
            globals[12] = BgmValue.Of(request.Battle);
        }
        foreach (var set in start)
        {
            var list = set.Key.StartsWith('%') ? locals : globals;
            if (int.TryParse(set.Key.AsSpan(1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var index) && index >= 0 && index < list.Length)
                list[index] = set.Value.As(list[index].Kind);
        }
        return (locals, globals);
    }

    public static bool Starts(BgmPiece piece, BgmScore score, BgmRequest request, IEnumerable<BgmSet> start)
    {
        var (locals, globals) = Requested(piece, score, request, start);
        return piece.Start >= 0 && piece.Nodes[piece.Start].Transitions.Any(t => t.Playing && (t.Condition?.Holds(locals, globals) ?? true));
    }

    public static bool Allowed(BgmPiece piece, BgmScore score, BgmRequest request, IEnumerable<BgmSet> start)
    {
        var (locals, globals) = Requested(piece, score, request, start);
        return piece.Start >= 0 && piece.Nodes[piece.Start].Transitions.Any(t => t.Playing && (t.Condition?.Holds(locals, globals) ?? true))
            && piece.StopBin?.Holds(locals, globals) != true;
    }

    public bool Stops()
    {
        lock (_lock)
            return _begun && !_stopping && _piece.StopBin?.Holds(_locals, _globals) == true;
    }

    public bool Begin(BgmRequest? request, IEnumerable<BgmSet> start, IEnumerable<BgmSet> then, bool report)
    {
        lock (_lock)
        {
            if (_globals.Length > 0)
                _globals[0] = BgmValue.Of("");
            var asked = request ?? new BgmRequest(_piece.Name, _piece.Name, _piece.Name);
            if (_globals.Length > 12)
            {
                _globals[10] = BgmValue.Of(asked.Scene);
                _globals[11] = BgmValue.Of(asked.Area);
                _globals[12] = BgmValue.Of(asked.Battle);
            }
            foreach (var set in start)
                Write(set.Key, set.Value);
            _begun = true;
            var node = _piece.Nodes[_piece.Start];
            var taken = node.Transitions.FirstOrDefault(t => t.Playing && Holds(t));
            if (taken is null)
            {
                if (report)
                    _log.Write($"Jukebox: no Start transition of {_piece.Name} holds from its start values; it stays silent");
                _stopping = true;
                return false;
            }
            _holding = true;
            Follow(taken, null, 0);
            Settle();
            foreach (var set in then)
                Write(set.Key, set.Value);
            Settle();
            if (!_quiet)
                Look();
            return true;
        }
    }

    public void Set(IEnumerable<BgmSet> sets)
    {
        lock (_lock)
        {
            if (_stopping || !_begun)
                return;
            foreach (var set in sets)
                Write(set.Key, set.Value);
            Settle();
        }
    }

    void Settle()
    {
        Recheck();
        for (var pass = 0; pass < MaxPasses && Next() is { } at && at <= _clock; pass++)
        {
            Due();
            Recheck();
        }
        if (_dirty && !_quiet)
            Look();
    }

    public BgmValue? Get(string key)
    {
        lock (_lock)
            return Property(key) is var (list, index) && index < list.Length ? list[index] : null;
    }

    public int EventLocal(uint hash)
    {
        for (var i = 0; i < _piece.Locals.Count; i++)
            if (_piece.Locals[i].NameHash == hash)
                return i;
        return -1;
    }

    (BgmValue[] List, int Index)? Property(string key)
    {
        if (key.Length < 2 || !int.TryParse(key.AsSpan(1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var index) || index < 0)
            return null;
        return key[0] switch
        {
            '%' => (_locals, index),
            'G' => (_globals, index),
            _ => null
        };
    }

    void Write(string key, BgmValue value)
    {
        if (Property(key) is not var (list, index) || index >= list.Length)
        {
            if (_reported.Add("write:" + key))
                _log.Write($"Jukebox: {_piece.Name} has no property {key}; the write of {value} is skipped");
            return;
        }
        list[index] = value.As(list[index].Kind);
    }

    bool Holds(BgmTransition t) => t.Condition?.Holds(_locals, _globals) ?? true;

    public void Stop() => Stop(null);

    public void Stop(BgmFade? fade)
    {
        lock (_lock)
        {
            if (_stopping)
                return;
            _stopping = true;
            _holding = false;
            _active.Clear();
            _pending.Clear();
            _events.Clear();
            var f = fade ?? _piece.StopFade;
            foreach (var voice in _voices)
                voice.Fade(f.Curve == BgmCurve.None ? BgmCurve.Linear : f.Curve, Math.Max(f.Seconds, fade is null ? ShortestStop : 0));
        }
    }

    public void Release()
    {
        lock (_lock)
        {
            _released = true;
            _stopping = true;
            _voices.Clear();
            foreach (var slot in _slots.Values)
            {
                slot.Left = null;
                slot.Right = null;
            }
        }
        MemoryTrim.Soon();
    }

    public IReadOnlyList<BgmSound> Sounding()
    {
        lock (_lock)
            return _voices.Where(v => !v.Done).Select(v => new BgmSound(v.Key, v.Tail, Math.Max(v.Gain, 0), v.VolumeLocal)).ToList();
    }

    public void Mix(float[] mix, int offset, int frames, float from, float to)
    {
        lock (_lock)
        {
            if (_released || !_begun)
                return;
            if (_holding)
            {
                if (_slots.Values.Any(s => s.Loading))
                    return;
                _holding = false;
            }
            var done = 0;
            while (done < frames)
            {
                var next = Next();
                var span = frames - done;
                if (next is { } due && due - _clock < span)
                    span = (int)Math.Max(due - _clock, 0);
                if (span > 0)
                {
                    var a = from + (to - from) * (done / (float)frames);
                    var b = from + (to - from) * ((done + span) / (float)frames);
                    foreach (var voice in _voices)
                        Render(voice, mix, offset + done, span, a, b);
                    _voices.RemoveAll(v => v.Done);
                    Interlocked.Add(ref _clock, span);
                    done += span;
                }
                if (next is { } at && at <= _clock)
                {
                    Due();
                    Recheck();
                }
            }
            Recheck();
            if (_dirty)
                Look();
        }
    }

    public void Advance(long samples)
    {
        lock (_lock)
        {
            if (_released || !_begun)
                return;
            _holding = false;
            var was = _quiet;
            _quiet = true;
            var remaining = samples;
            while (remaining > 0)
            {
                var next = Next();
                var span = remaining;
                if (next is { } due && due - _clock < span)
                    span = Math.Max(due - _clock, 0);
                if (span > 0)
                {
                    foreach (var voice in _voices)
                    {
                        voice.Skip(span);
                        voice.Gain = Target(voice);
                    }
                    _voices.RemoveAll(v => v.Done);
                    Interlocked.Add(ref _clock, span);
                    remaining -= span;
                }
                if (next is { } at && at <= _clock)
                {
                    Due();
                    Recheck();
                }
            }
            Recheck();
            _quiet = was;
        }
    }

    public void Wake(bool hold)
    {
        lock (_lock)
        {
            _quiet = false;
            if (_released || _stopping)
                return;
            Look();
            _holding = hold && _slots.Values.Any(s => s.Loading);
        }
    }

    long? Next()
    {
        long? next = null;
        foreach (var e in _events)
            if (next is null || e.At < next)
                next = e.At;
        return next;
    }

    void Due()
    {
        for (var handled = 0; ; handled++)
        {
            if (handled >= MaxPerInstant)
            {
                Runaway();
                return;
            }
            Event? first = null;
            foreach (var e in _events)
                if (e.At <= _clock && (first is null || e.At < first.At || e.At == first.At && e.Order < first.Order))
                    first = e;
            if (first is null)
                return;
            _events.Remove(first);
            switch (first.Kind)
            {
                case EventKind.Enter:
                    Enter(first.Node, first.Param, 0);
                    break;
                case EventKind.End when first.Activation is { Leaving: null } a:
                    Finish(a, null);
                    break;
                case EventKind.Leave when first.Activation is { Leaving: { } t } a:
                    Finish(a, t);
                    break;
            }
        }
    }

    void Runaway()
    {
        if (_reported.Add("runaway"))
            _log.Write($"Jukebox: {_piece.Name} keeps moving without time passing at {_clock / (double)Rate:0.000} s; it stops there");
        _active.Clear();
        _pending.Clear();
        _events.Clear();
        foreach (var voice in _voices)
            voice.Fade(BgmCurve.Linear, ShortestStop);
    }

    void Schedule(long at, EventKind kind, Activation? activation, int node = -1, BgmParam? param = null) =>
        _events.Add(new Event(at, _order++, kind, activation, node, param));

    void Follow(BgmTransition t, BgmParam? carried, int depth) => Enter(t.Destination, t.Param ?? carried, depth + 1);

    void Enter(int index, BgmParam? param, int depth)
    {
        if (depth > MaxDepth)
        {
            if (_reported.Add("loop:" + index))
                _log.Write($"Jukebox: {_piece.Name} loops through its zero-time nodes at node {index}; that branch stops");
            return;
        }
        if (index < 0 || index >= _piece.Nodes.Count)
            return;
        _dirty = true;
        var node = _piece.Nodes[index];
        switch (node.Kind)
        {
            case BgmNodeKind.Start:
            case BgmNodeKind.Switch:
            {
                var hit = node.Transitions.FirstOrDefault(t => t.Playing && Holds(t));
                if (hit is not null)
                    Follow(hit, param, depth);
                else if (node.Transitions.Any(t => !t.Playing))
                {
                    foreach (var t in node.Transitions.Where(t => !t.Playing).ToList())
                        Follow(t, param, depth);
                }
                else
                    _pending.Add((index, param));
                break;
            }
            case BgmNodeKind.Random:
                if (Pick(index, node) is { } chosen)
                    Follow(chosen, param, depth);
                break;
            case BgmNodeKind.Fork:
                foreach (var t in node.Transitions.Where(t => !t.Playing || Holds(t)).ToList())
                    Follow(t, param, depth);
                break;
            case BgmNodeKind.WriteProperty:
            case BgmNodeKind.IncrementProperty:
            case BgmNodeKind.Callback:
                if (node.Kind == BgmNodeKind.WriteProperty && node.Target >= 0 && node.Target < _locals.Length)
                    _locals[node.Target] = node.Value.As(_locals[node.Target].Kind);
                else if (node.Kind == BgmNodeKind.IncrementProperty && node.Target >= 0 && node.Target < _locals.Length)
                {
                    var now = _locals[node.Target];
                    _locals[node.Target] = new BgmValue(now.Kind == BgmKind.String ? BgmKind.Int : now.Kind, now.Number + 1, "");
                }
                foreach (var t in node.Transitions.ToList())
                    Follow(t, param, depth);
                break;
            case BgmNodeKind.Asset:
                StartAsset(index, node, param);
                break;
            case BgmNodeKind.Wait:
                Activate(index, node.WaitForever ? null : _clock + (long)Math.Round(node.Wait * Rate), null);
                break;
        }
    }

    BgmTransition? Pick(int index, BgmNode node)
    {
        var all = node.Transitions;
        if (all.Count == 0)
            return null;
        if (!_history.TryGetValue(index, out var history))
            _history[index] = history = new List<int>();
        var recent = node.History > 0 ? history.TakeLast(node.History).ToHashSet() : new HashSet<int>();
        var open = Enumerable.Range(0, all.Count).Where(i => !recent.Contains(i)).ToList();
        if (open.Count == 0)
            open = Enumerable.Range(0, all.Count).ToList();
        var total = open.Sum(i => Math.Max(all[i].Weight, 0));
        var roll = total > 0 ? _random.NextDouble() * total : 0;
        var choice = open[^1];
        foreach (var i in open)
        {
            var w = Math.Max(all[i].Weight, 0);
            if (roll < w)
            {
                choice = i;
                break;
            }
            roll -= w;
        }
        history.Add(choice);
        if (history.Count > HistoryKept)
            history.RemoveRange(0, history.Count - HistoryKept);
        return all[choice];
    }

    void StartAsset(int index, BgmNode node, BgmParam? param)
    {
        _slots.TryGetValue(node.Key, out var slot);
        var info = slot?.Info;
        var offset = (long)Math.Round(node.StartOffset * Rate);
        if (param is { Continue: true } && _continued.TryGetValue(index, out var kept))
            offset = kept;
        var length = (long)(info?.Samples ?? 0);
        var loops = info?.LoopEnd is not null;
        long? end = node.DurationInfinite ? null
            : node.DurationAuto ? (loops ? null : _clock + Math.Max(length - offset, 0))
            : _clock + (long)Math.Round(node.Duration * Rate);
        var fade = param is { DestinationFade.Seconds: > 0 } ? param.DestinationFade : node.FadeIn;
        var voice = new Voice
        {
            Key = node.Key,
            Slot = slot,
            Position = offset,
            Wrap = loops,
            Volume = node.Volume,
            VolumeLocal = node.VolumeLocal,
            FadeInCurve = fade.Curve,
            FadeInLength = fade.Seconds > 0 ? (int)Math.Round(fade.Seconds * Rate) : 0
        };
        voice.Wrapped();
        _voices.Add(voice);
        Activate(index, end, voice);
    }

    void Activate(int index, long? end, Voice? voice)
    {
        var activation = new Activation { Node = index, Start = _clock, End = end, Voice = voice };
        _active.Add(activation);
        if (end is { } at)
            Schedule(at, EventKind.End, activation);
        Playing(activation);
    }

    bool Playing(Activation a)
    {
        if (a.Leaving is not null)
            return false;
        foreach (var t in _piece.Nodes[a.Node].Transitions)
            if (t.Playing && Holds(t))
            {
                Leave(a, t);
                return true;
            }
        return false;
    }

    void Leave(Activation a, BgmTransition t)
    {
        var when = _clock;
        if (t.Param is { SourceEnd: BgmSourceEnd.NextMeasure } p)
        {
            var bar = 4 * 60 / p.Tempo * Rate;
            var bars = Math.Ceiling((_clock - a.Start) / bar - 1e-9);
            when = a.Start + (long)Math.Round(bars * bar);
        }
        else if (t.Param is { SourceEnd: BgmSourceEnd.NextMarker })
            when = a.End ?? LoopEnd(a);
        a.Leaving = t;
        Schedule(Math.Max(when, _clock), EventKind.Leave, a);
    }

    long LoopEnd(Activation a)
    {
        if (a.Voice?.Slot?.Info is not { } info)
            return _clock;
        var position = a.Voice.Position;
        if (info.LoopEnd is { } end)
            return _clock + Math.Max(end - position, 0);
        return _clock + Math.Max(info.Samples - position, 0);
    }

    void Finish(Activation a, BgmTransition? by)
    {
        if (!_active.Remove(a))
            return;
        _dirty = true;
        var node = _piece.Nodes[a.Node];
        if (a.Voice is { } voice)
        {
            _continued[a.Node] = voice.Position;
            voice.Wrap = false;
            voice.Tail = true;
            var fadeOut = node.FadeOut.Seconds;
            if (voice.Slot is null or { Failed: true })
                voice.Done = true;
            else if (by?.Param is { } p)
                voice.Fade(p.SourceFade.Curve, p.SourceFade.Seconds);
            else if (by is not null)
                voice.Fade(BgmCurve.Linear, Math.Abs(fadeOut));
            else if (fadeOut < 0)
                voice.StopAfter((long)Math.Round(-fadeOut * Rate));
            else if (fadeOut > 0)
                voice.Fade(node.FadeOut.Curve, fadeOut);
            else
                voice.Fade(BgmCurve.Linear, 0);
        }
        if (by is not null)
        {
            var delay = by.Param is { } p ? (long)Math.Round(p.DestinationOffset * Rate) : 0;
            if (delay > 0)
                Schedule(_clock + delay, EventKind.Enter, null, by.Destination, by.Param);
            else
                Follow(by, null, 0);
        }
        else
            foreach (var t in node.Transitions.Where(t => !t.Playing && Holds(t)).ToList())
                Follow(t, null, 0);
    }

    void Recheck()
    {
        for (var pass = 0; pass < MaxPasses; pass++)
        {
            var changed = false;
            foreach (var a in _active.ToList())
                if (Playing(a))
                    changed = true;
            foreach (var pending in _pending.ToList())
            {
                if (!_piece.Nodes[pending.Node].Transitions.Any(t => t.Playing && Holds(t)))
                    continue;
                _pending.Remove(pending);
                Enter(pending.Node, pending.Param, 0);
                changed = true;
            }
            if (!changed)
                return;
        }
    }

    void Look()
    {
        _dirty = false;
        if (_released)
            return;
        var needed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var voice in _voices)
            needed.Add(voice.Key);
        var seen = new HashSet<int>();
        foreach (var a in _active)
            foreach (var t in _piece.Nodes[a.Node].Transitions)
                Reach(t.Destination, 0, needed, seen);
        foreach (var (node, _) in _pending)
            foreach (var t in _piece.Nodes[node].Transitions)
                Reach(t.Destination, 0, needed, seen);
        foreach (var e in _events)
            if (e.Kind == EventKind.Enter)
                Reach(e.Node, 0, needed, seen);
        foreach (var (key, slot) in _slots)
        {
            if (needed.Contains(key))
            {
                if (slot is { Left: null, Loading: false, Failed: false })
                    Load(key, slot);
            }
            else if (slot.Left is not null)
            {
                slot.Left = null;
                slot.Right = null;
            }
        }
    }

    void Reach(int index, int depth, HashSet<string> needed, HashSet<int> seen)
    {
        if (depth > LookDepth || index < 0 || index >= _piece.Nodes.Count || !seen.Add(index))
            return;
        var node = _piece.Nodes[index];
        if (node.Kind == BgmNodeKind.Asset)
        {
            needed.Add(node.Key);
            return;
        }
        foreach (var t in node.Transitions)
            Reach(t.Destination, depth + 1, needed, seen);
    }

    void Load(string key, Slot slot)
    {
        slot.Loading = true;
        Task.Run(() =>
        {
            short[]? left = null;
            short[]? right = null;
            try
            {
                var sound = Bwav.Read(File.ReadAllBytes(StreamPath(key)));
                if (sound.Rate != Rate)
                    throw new InvalidDataException($"it runs at {sound.Rate} Hz, not {Rate}");
                var length = sound.Length;
                left = sound.Channels[0].Length == length ? sound.Channels[0] : sound.Channels[0][..length];
                right = sound.Channels.Count > 1 ? (sound.Channels[1].Length == length ? sound.Channels[1] : sound.Channels[1][..length]) : left;
            }
            catch (Exception e)
            {
                Report(key, e);
            }
            lock (_lock)
            {
                slot.Loading = false;
                if (left is null)
                    slot.Failed = true;
                else if (!_released)
                {
                    slot.Left = left;
                    slot.Right = right;
                }
            }
        });
    }

    float Target(Voice v) => v.VolumeLocal >= 0 && v.VolumeLocal < _locals.Length
        ? (float)Math.Clamp(_locals[v.VolumeLocal].IsText ? 0 : _locals[v.VolumeLocal].Number, 0, 1)
        : v.Volume;

    void Render(Voice v, float[] mix, int from, int frames, float masterFrom, float masterTo)
    {
        if (v.Done)
            return;
        var target = Target(v);
        var start = v.Gain < 0 ? target : v.Gain;
        v.Gain = target;
        var left = v.Slot?.Left;
        var right = v.Slot?.Right ?? left;
        for (var i = 0; i < frames; i++)
        {
            if (v.Ended())
                return;
            var t = i / (float)frames;
            var gain = start + (target - start) * t;
            if (v.FadeInLength > 0 && v.Age < v.FadeInLength)
                gain *= BgmFade.Rise(v.FadeInCurve, v.Age / (float)v.FadeInLength);
            if (v.FadeLength > 0)
                gain *= BgmFade.Fall(v.FadeCurve, v.FadeDone / (float)v.FadeLength);
            if (left is not null && v.Position >= 0 && v.Position < left.Length)
            {
                var p = (int)v.Position;
                var g = gain * (masterFrom + (masterTo - masterFrom) * t) * Scale;
                mix[(from + i) * 2] += left[p] * g;
                mix[(from + i) * 2 + 1] += right![p] * g;
            }
            v.Position++;
            v.Wrapped();
            v.Age++;
            if (v.FadeLength > 0)
                v.FadeDone++;
            else
                v.Declicking();
        }
    }
}
