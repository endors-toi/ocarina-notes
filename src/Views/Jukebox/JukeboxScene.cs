namespace OcarinaNotes;

public enum JukeboxMode
{
    Place,
    Track
}

public enum JukeboxAge
{
    Child,
    Adult
}

public enum JukeboxLink
{
    Running,
    StandingStill,
    EnemiesNear
}

public sealed record JukeboxState(JukeboxMode Mode, int Place, int Spot, int Track, JukeboxAge Age, long Clock, JukeboxLink Link)
{
    public long At(long master) => JukeboxClock.Wrap(Clock + master);

    public JukeboxPlace? PlaceOf => Place >= 0 && Place < JukeboxTable.Places.Length ? JukeboxTable.Places[Place] : null;

    public JukeboxPlaceAge? Here => PlaceOf?.At(Age);

    public JukeboxSpot? SpotOf => Spot >= 0 && Here is { } here && Spot < here.Spots.Count ? here.Spots[Spot] : null;

    public JukeboxTrack? TrackOf => Track >= 0 && Track < JukeboxTable.Tracks.Length ? JukeboxTable.Tracks[Track] : null;
}

public abstract record JukeboxAction(long At);

public sealed record JukeboxMove(long At, int Place, int Spot, JukeboxAge Age, bool Automatic) : JukeboxAction(At);

public sealed record JukeboxSunSong(long At) : JukeboxAction(At);

public sealed record JukeboxClockSet(long At, int Seconds) : JukeboxAction(At);

public sealed record JukeboxLinkChange(long At, JukeboxLink Link) : JukeboxAction(At);

public sealed record JukeboxChoose(long At, int Control, int Option) : JukeboxAction(At);

public sealed record JukeboxFaderMove(long At, int Control, float Value) : JukeboxAction(At);

public sealed record JukeboxStepTaken(long At, int Control) : JukeboxAction(At);

public static class JukeboxClock
{
    public const int Speed = 120;
    public const long PerSecond = BgmPlayer.Rate / Speed;
    public const int DaySeconds = 86400;
    public const long Day = DaySeconds * PerSecond;
    public const int DayStart = 6 * 3600;
    public const int DayLength = 14 * 3600;
    public const int NightStart = 20 * 3600;
    public const int NightLength = 10 * 3600;
    const double Scale = 1.0 / 120;
    const int Written = 120;

    public static long Wrap(long ticks) => (ticks % Day + Day) % Day;

    public static long Ticks(int seconds) => Wrap(seconds * PerSecond);

    public static int Seconds(long ticks) => (int)(Wrap(ticks) / PerSecond);

    public static bool Night(int seconds) => Span(seconds).Night;

    public static (bool Night, int Elapsed, int Length) Span(int seconds)
    {
        var day = Mod(seconds - DayStart);
        return day < DayLength ? (false, day, DayLength) : (true, Mod(seconds - NightStart), NightLength);
    }

    static int Mod(int seconds) => (seconds % DaySeconds + DaySeconds) % DaySeconds;

    public static string Division(int seconds) => Night(seconds) ? "Night" : "Day";

    public static BgmSet[] Values(int seconds)
    {
        var (night, elapsed, length) = Span(seconds);
        return new[]
        {
            new BgmSet("G5", BgmValue.Of(night ? "Night" : "Day")),
            new BgmSet("G6", BgmValue.Of(elapsed * Scale)),
            new BgmSet("G7", BgmValue.Of((length - elapsed) * Scale))
        };
    }

    public static long Next(long absolute)
    {
        var second = absolute / PerSecond + 1;
        var phase = second % Written;
        if (phase > 1)
            second += Written - phase;
        return second * PerSecond;
    }

    public static int SunSong(int seconds, bool middle) => Night(seconds) ? (middle ? 12 * 3600 : DayStart) : (middle ? 0 : NightStart);

    public static string Text(int seconds) => $"{Mod(seconds) / 3600:00}:{Mod(seconds) / 60 % 60:00}";
}

public sealed class JukeboxScene
{
    public const string Battle = "BGM_EnemyBattle";
    const string Area = "L_Area";
    const string Scene = "L_Scene";
    const string NormalBattle = "L_NormalBattle";
    const string PlayableEvent = "L_PlayableEvent";
    const uint EventHash = 2732807708;
    const float RestLevel = 0.708f;
    const double RestDown = 6.0;
    const double RestUp = 1.0;
    static readonly BgmFade EncoreFade = new(BgmCurve.Linear, 0.5);

    sealed record Source(string Piece, bool Stream, string Layer, string RealLayer, JukeboxSpotKind? Kind, bool Outdoor);

    sealed class Envelope
    {
        float _from = 1;
        float _to = 1;
        BgmCurve _curve;
        long _length;
        long _done;

        public float To => _to;

        public float Value => _length <= 0 || _done >= _length ? _to : _from + (_to - _from) * BgmFade.Rise(_curve, _done / (float)_length);

        public void Start(float to, BgmFade fade)
        {
            _from = Value;
            _to = to;
            _curve = fade.Curve == BgmCurve.None ? BgmCurve.Linear : fade.Curve;
            _length = (long)Math.Round(fade.Seconds * BgmPlayer.Rate);
            _done = 0;
        }

        public void Set(float value)
        {
            _from = _to = value;
            _length = 0;
        }

        public void Advance(long samples) => _done = Math.Min(_length, _done + samples);
    }

    sealed class Deck
    {
        public required BgmPlayer Player;
        public required Source Source;
        public bool Frozen;
        public long FreezeAt = -1;
        public readonly Envelope Level = new();
        public readonly Envelope Rest = new();

        public string Piece => Source.Piece;

        public float Gain => Level.Value * Rest.Value;
    }

    readonly BgmScore _score;
    readonly Logger _log;
    readonly int _seed;
    readonly List<Deck> _stack = new();
    readonly List<Deck> _leaving = new();
    JukeboxState _state;
    int _made;
    long _clock;
    long _nextWrite = long.MaxValue;
    bool _night;
    int[] _choices = Array.Empty<int>();
    int[] _firstChoices = Array.Empty<int>();
    float[] _faders = Array.Empty<float>();
    int[] _steps = Array.Empty<int>();
    string? _front;

    public JukeboxScene(BgmScore score, Logger log, int seed, JukeboxState state)
    {
        _score = score;
        _log = log;
        _seed = seed;
        _state = state;
    }

    public JukeboxState State => _state;

    public long Clock => _clock;

    public int Seed => _seed;

    public int Seconds => JukeboxClock.Seconds(_state.At(_clock));

    public int FrontVersion { get; private set; }

    public string? FrontPiece => _stack.Count > 0 ? _stack[^1].Piece : null;

    public JukeboxTrack? FrontTrack => _state.Mode == JukeboxMode.Track ? _state.TrackOf : FrontPiece is { } p ? TrackOf(p) : null;

    public bool Holding => _stack.Count > 0 && _stack[^1].Player.Holding;

    public bool Silent => _stack.Count == 0 && _leaving.Count == 0;

    public bool Returning =>
        _state.Mode == JukeboxMode.Place && _state.Spot >= 0 && _stack.Count > 0 &&
        _stack[^1].Source is { Outdoor: false } top && (top.Kind == JukeboxSpotKind.Moment || top.RealLayer == PlayableEvent) &&
        _stack[^1].Player.Rested;

    public int Choice(int control) => control < _choices.Length ? _choices[control] : -1;

    public float FaderValue(int control) => control < _faders.Length ? _faders[control] : float.NaN;

    public int StepsTaken(int control) => control < _steps.Length ? _steps[control] : 0;

    public IReadOnlyList<BgmSound> Sounding() => _stack.Count > 0 ? _stack[^1].Player.Sounding() : Array.Empty<BgmSound>();

    public bool Reads(int global) => _stack.Any(d => d.Player.Reads(global));

    public IReadOnlyList<string> Pieces => _stack.Select(d => d.Piece).ToList();

    static JukeboxTrack? TrackOf(string piece) => JukeboxTable.Tracks.FirstOrDefault(t => t.Piece == piece || t.Stream == piece);

    static JukeboxValues Values(string piece) =>
        TrackOf(piece) is { } track ? new JukeboxValues(track.Start, track.Then) : JukeboxTable.Pieces.GetValueOrDefault(piece) ?? JukeboxValues.None;

    int NextSeed() => unchecked(_seed * 486187739 + ++_made * 16777619);

    string LayerOf(string piece, bool stream) => stream ? "" : _score.LayerOf.GetValueOrDefault(piece) ?? "";

    static string Effective(string real) => real is Scene or "L_Area_NoBattle" or NormalBattle or PlayableEvent or "L_Silence" ? real : Area;

    Source SourceOf(string piece, bool stream, JukeboxSpotKind? kind, bool outdoor)
    {
        var real = LayerOf(piece, stream);
        return new Source(piece, stream, Effective(real), real, kind, outdoor);
    }

    BgmFade? SuspendFade(string lower, string upper) => lower == upper ? null : _score.Layers.GetValueOrDefault(lower)?.SuspendBy(upper)?.Fade;

    BgmFade ResumeFade(string lower, string upper) =>
        _score.Layers.GetValueOrDefault(lower)?.ResumeAfter(upper)?.Fade
        ?? _score.Layers.GetValueOrDefault(Scene)?.ResumeAfter(upper)?.Fade
        ?? new BgmFade(BgmCurve.Sin, 2.0);

    static string LinkValue(JukeboxLink link) => link switch
    {
        JukeboxLink.StandingStill => "Resting",
        JukeboxLink.EnemiesNear => "Battle",
        _ => "Normal"
    };

    BgmPiece? PieceOf(Source source) => source.Stream ? null : _score.Pieces.GetValueOrDefault(source.Piece);

    bool ReadsClock(Deck deck) => PieceOf(deck.Source) is { } piece && (piece.ReadsClock || piece.GatedByClock);

    bool Plays(Source source)
    {
        if (source.Piece == Battle || PieceOf(source) is not { GatedByClock: true } piece)
            return true;
        if (_stack.FirstOrDefault(d => d.Piece == source.Piece && !d.Frozen) is { } live)
            return !live.Player.Stops();
        return BgmPlayer.Allowed(piece, _score, new BgmRequest(source.Piece, source.Piece, source.Piece), StartOf(source.Piece));
    }

    List<Source> Desired(out BgmRequest? battle)
    {
        battle = null;
        var list = new List<Source>();
        if (_state.Mode == JukeboxMode.Track)
        {
            if (_state.TrackOf is { } track && SourceOf(track.Stream ?? track.Piece!, track.Stream is not null, null, false) is var only && Plays(only))
                list.Add(only);
            return list;
        }
        if (_state.Here is not { } here)
            return list;
        var asked = new List<Source>();
        if (here.Music is { } music)
            asked.Add(SourceOf(music, false, null, true));
        if (_state.SpotOf is { } spot)
        {
            var source = SourceOf(spot.Stream ?? spot.Piece!, spot.Stream is not null, spot.Kind, false);
            if (asked.Count > 0 && SuspendFade(asked[0].Layer, source.Layer) is null)
                asked.Clear();
            asked.Add(source);
        }
        list.AddRange(asked.Where(Plays));
        if (_state.Link != JukeboxLink.EnemiesNear || !_score.Pieces.TryGetValue(Battle, out var enemy))
            return list;
        if (asked.Count > 0 && SuspendFade(asked[^1].Layer, NormalBattle) is null)
            return list;
        var request = new BgmRequest(
            asked.LastOrDefault(s => s.RealLayer == Scene)?.Piece ?? "",
            asked.Count > 0 && asked[^1].RealLayer == Area ? asked[^1].Piece : "",
            Battle);
        if (!BgmPlayer.Starts(enemy, _score, request, StartOf(Battle)))
            return list;
        battle = request;
        list.Add(SourceOf(Battle, false, JukeboxSpotKind.Battle, false));
        return list;
    }

    List<BgmSet> StartOf(string piece)
    {
        var start = new List<BgmSet> { new("G1", BgmValue.Of(LinkValue(_state.Link))) };
        start.AddRange(JukeboxClock.Values(Seconds));
        start.AddRange(Values(piece).Start);
        return start;
    }

    Deck? Build(Source source, bool frozen, BgmRequest? request, IEnumerable<BgmSet>? extra = null)
    {
        var piece = source.Stream ? BgmGraph.Single(source.Piece) : _score.Pieces.GetValueOrDefault(source.Piece);
        var seed = NextSeed();
        if (piece is null)
        {
            _log.Write($"Jukebox: the score has no {source.Piece}; it stays silent");
            return null;
        }
        var player = new BgmPlayer(piece, _score, seed, _log) { Quiet = Quiet };
        var start = StartOf(source.Piece);
        if (extra is not null)
            start.AddRange(extra);
        if (!player.Begin(request, start, Values(source.Piece).Then, true))
        {
            player.Release();
            return null;
        }
        var deck = new Deck { Player = player, Source = source, Frozen = frozen };
        deck.Rest.Set(RestTarget(deck));
        return deck;
    }

    float RestTarget(Deck deck) => deck.Source.Outdoor && _state.Link == JukeboxLink.StandingStill && _state.Here is { Resting: true } ? RestLevel : 1f;

    public void Start()
    {
        foreach (var deck in _stack)
            deck.Player.Release();
        _stack.Clear();
        _night = JukeboxClock.Night(Seconds);
        var desired = Desired(out var battle);
        for (var i = 0; i < desired.Count; i++)
            if (Build(desired[i], i < desired.Count - 1, desired[i].Piece == Battle ? battle : null) is { } deck)
                _stack.Add(deck);
        FrontChanged();
        Schedule();
    }

    public void Apply(JukeboxAction action)
    {
        switch (action)
        {
            case JukeboxMove m:
                _state = _state with { Mode = JukeboxMode.Place, Place = m.Place, Spot = m.Spot, Age = m.Age };
                Reconcile();
                Rests();
                break;
            case JukeboxLinkChange l:
                var before = _state.Link;
                _state = _state with { Link = l.Link };
                foreach (var deck in _stack)
                    deck.Player.Set(new[] { new BgmSet("G1", BgmValue.Of(LinkValue(l.Link))) });
                if (before == JukeboxLink.EnemiesNear || l.Link == JukeboxLink.EnemiesNear)
                    Reconcile();
                Rests();
                break;
            case JukeboxSunSong:
                SunSong();
                break;
            case JukeboxClockSet c:
                SetClock(c.Seconds);
                break;
            case JukeboxChoose c when FrontTrack is { } track && _stack.Count > 0 && c.Control < track.Controls.Count:
            {
                var control = track.Controls[c.Control];
                if (control.Kind != JukeboxControlKind.Choice || c.Option < 0 || c.Option >= control.Options.Count || c.Option == _choices[c.Control])
                    break;
                if (control.Once && _choices[c.Control] != _firstChoices[c.Control])
                    Encore(control.Options[c.Option].Set);
                else
                    _stack[^1].Player.Set(control.Options[c.Option].Set);
                _choices[c.Control] = c.Option;
                break;
            }
            case JukeboxFaderMove f when FrontTrack is { } track && _stack.Count > 0 && f.Control < track.Controls.Count && track.Controls[f.Control].Kind == JukeboxControlKind.Fader:
            {
                var value = Math.Clamp(f.Value, 0, 1);
                _faders[f.Control] = value;
                _stack[^1].Player.Set(new[] { new BgmSet($"%{track.Controls[f.Control].Local}", BgmValue.Of(value)) });
                break;
            }
            case JukeboxStepTaken s when FrontTrack is { } track && _stack.Count > 0 && s.Control < track.Controls.Count:
            {
                var control = track.Controls[s.Control];
                if (control.Kind != JukeboxControlKind.Step || _steps[s.Control] >= control.Stages.Count)
                    break;
                _stack[^1].Player.Set(control.Stages[_steps[s.Control]]);
                _steps[s.Control]++;
                break;
            }
        }
    }

    void Encore(IReadOnlyList<BgmSet> chosen)
    {
        var old = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        Leave(old, EncoreFade);
        if (Build(old.Source, false, null, chosen) is { } fresh)
            _stack.Add(fresh);
        if (!Quiet)
            _log.Write($"Jukebox: {old.Piece} performs again with {string.Join(", ", chosen.Select(c => $"{c.Key} = {c.Value}"))}");
    }

    void Rebase(int seconds) => _state = _state with { Clock = JukeboxClock.Wrap(JukeboxClock.Ticks(seconds) - _clock) };

    void Feed()
    {
        var values = JukeboxClock.Values(Seconds);
        foreach (var deck in _stack)
            if (!deck.Frozen && ReadsClock(deck))
                deck.Player.Set(values);
    }

    void Crossing()
    {
        var night = JukeboxClock.Night(Seconds);
        if (night == _night)
            return;
        _night = night;
        if (!Quiet)
            _log.Write($"Jukebox: the clock crosses into the {(night ? "night" : "day")} at {JukeboxClock.Text(Seconds)}, {_clock / (double)BgmPlayer.Rate:0.000} s in: {Describe()}");
    }

    void SunSong()
    {
        var middle = _state.Mode == JukeboxMode.Place && _state.Here is { Middle: true };
        var target = JukeboxClock.SunSong(Seconds, middle);
        Rebase(target);
        Feed();
        var division = JukeboxClock.Division(target);
        foreach (var deck in _stack)
        {
            if (deck.Frozen)
                continue;
            var local = deck.Player.EventLocal(EventHash);
            if (local >= 0)
                deck.Player.Set(new[] { new BgmSet($"%{local}", BgmValue.Of(division)) });
        }
        _night = JukeboxClock.Night(target);
        Requests();
        Schedule();
    }

    void SetClock(int seconds)
    {
        Rebase(seconds);
        _night = JukeboxClock.Night(Seconds);
        var previous = _stack.Count > 0 ? _stack[^1] : null;
        for (var i = _stack.Count - 2; i >= 0; i--)
            if (ReadsClock(_stack[i]))
            {
                _stack[i].Player.Release();
                _stack.RemoveAt(i);
            }
        if (previous is not null && ReadsClock(previous))
        {
            _stack.Remove(previous);
            Leave(previous, null);
            _front = null;
        }
        else
            previous = null;
        Feed();
        Reconcile(previous);
        FrontChanged();
        Schedule();
    }

    void Schedule() => _nextWrite = JukeboxClock.Next(_state.Clock + _clock) - _state.Clock;

    void Tick()
    {
        Feed();
        Crossing();
        Requests();
        Schedule();
    }

    void Requests()
    {
        var desired = Desired(out _);
        if (desired.Count == _stack.Count && desired.Select(d => d.Piece).SequenceEqual(_stack.Select(d => d.Piece), StringComparer.Ordinal))
            return;
        Reconcile();
        if (!Quiet)
            _log.Write($"Jukebox: the clock reads {JukeboxClock.Text(Seconds)} and the music answers: {Describe()}");
    }

    void Reconcile(Deck? previous = null)
    {
        var desired = Desired(out var battle);
        var front = _stack.Count > 0 ? _stack[^1] : null;
        if (front is not null && desired.Count > 0 && front.Piece == desired[^1].Piece)
        {
            var kept = 0;
            while (kept < _stack.Count - 1 && kept < desired.Count - 1 && _stack[kept].Piece == desired[kept].Piece)
                kept++;
            for (var i = _stack.Count - 2; i >= kept; i--)
            {
                _stack[i].Player.Release();
                _stack.RemoveAt(i);
            }
            for (var i = kept; i < desired.Count - 1; i++)
                if (Build(desired[i], true, null) is { } deck)
                    _stack.Insert(_stack.Count - 1, deck);
            front.Source = desired[^1];
            if (previous is not null && (front.Frozen || front.FreezeAt >= 0))
                Resume(front, previous.Source.Layer);
            return;
        }
        var match = 0;
        while (match < _stack.Count && match < desired.Count && _stack[match].Piece == desired[match].Piece)
            match++;
        var oldTop = previous ?? front;
        var newTopSource = desired.Count > match ? desired[^1] : null;
        for (var i = _stack.Count - 1; i >= match; i--)
        {
            var deck = _stack[i];
            _stack.RemoveAt(i);
            if (deck.Frozen)
                deck.Player.Release();
            else
                Leave(deck, deck == oldTop && newTopSource is not null ? Crossfade(deck.Piece, newTopSource)?.Out : null);
        }
        for (var i = 0; i < match; i++)
            _stack[i].Source = desired[i];
        if (desired.Count > match)
        {
            if (_stack.Count > 0 && _stack[^1] is { Frozen: false, FreezeAt: < 0 } lower)
                Suspend(lower, desired[match].Layer);
            for (var i = match; i < desired.Count; i++)
            {
                var top = i == desired.Count - 1;
                if (Build(desired[i], !top, desired[i].Piece == Battle ? battle : null) is not { } deck)
                    continue;
                if (top && oldTop is not null && Crossfade(oldTop.Piece, desired[i]) is { } cross)
                {
                    deck.Level.Set(0);
                    deck.Level.Start(1, cross.In);
                }
                _stack.Add(deck);
            }
        }
        else if (_stack.Count > 0 && oldTop is not null && oldTop != _stack[^1])
            Resume(_stack[^1], oldTop.Source.Layer);
        if (_stack.Count == 0 || _stack[^1] != oldTop)
            FrontChanged();
    }

    BgmCrossfade? Crossfade(string from, Source to) =>
        _score.Layers.GetValueOrDefault(to.Layer)?.Crossfades.FirstOrDefault(c => c.From == from && c.To == to.Piece);

    void Suspend(Deck deck, string by)
    {
        var fade = SuspendFade(deck.Source.Layer, by) ?? new BgmFade(BgmCurve.Square, 1.8);
        deck.Level.Start(0, fade);
        deck.FreezeAt = _clock + (long)Math.Round(fade.Seconds * BgmPlayer.Rate);
        if (deck.FreezeAt <= _clock)
        {
            deck.Frozen = true;
            deck.FreezeAt = -1;
        }
    }

    void Resume(Deck deck, string after)
    {
        deck.Frozen = false;
        deck.FreezeAt = -1;
        deck.Level.Start(1, ResumeFade(deck.Source.Layer, after));
        if (ReadsClock(deck))
            deck.Player.Set(JukeboxClock.Values(Seconds));
    }

    void Leave(Deck deck, BgmFade? fade)
    {
        deck.FreezeAt = -1;
        deck.Player.Stop(fade);
        _leaving.Add(deck);
    }

    void Rests()
    {
        foreach (var deck in _stack)
        {
            var target = RestTarget(deck);
            if (Math.Abs(deck.Rest.To - target) < 1e-6)
                continue;
            deck.Rest.Start(target, new BgmFade(BgmCurve.Linear, target < 1 ? RestDown : RestUp));
        }
    }

    void FrontChanged()
    {
        var front = FrontPiece;
        if (front == _front)
            return;
        _front = front;
        FrontVersion++;
        var track = FrontTrack;
        var controls = track?.Controls ?? Array.Empty<JukeboxControl>();
        _choices = controls.Select(c => c.Kind == JukeboxControlKind.Choice ? Matching(track!, c) : -1).ToArray();
        _firstChoices = _choices.ToArray();
        _faders = controls.Select(c => c.Kind == JukeboxControlKind.Fader ? FaderStart(c) : float.NaN).ToArray();
        _steps = new int[controls.Count];
    }

    float FaderStart(JukeboxControl control) =>
        _stack.Count > 0 && _stack[^1].Player.Get($"%{control.Local}") is { IsText: false } v ? (float)v.Number : float.NaN;

    static int Matching(JukeboxTrack track, JukeboxControl control)
    {
        var values = new Dictionary<string, BgmValue>(StringComparer.Ordinal);
        foreach (var set in track.Start.Concat(track.Then))
            values[set.Key] = set.Value;
        for (var i = 0; i < control.Options.Count; i++)
            if (control.Options[i].Set.All(w => values.TryGetValue(w.Key, out var v) && v.IsText == w.Value.IsText && (v.IsText ? v.Text == w.Value.Text : Math.Abs(v.Number - w.Value.Number) < 1e-6)))
                return i;
        return -1;
    }

    long NextEvent()
    {
        var next = _nextWrite;
        foreach (var deck in _stack)
            if (deck.FreezeAt >= 0 && deck.FreezeAt < next)
                next = deck.FreezeAt;
        return next;
    }

    void Due()
    {
        foreach (var deck in _stack)
            if (deck.FreezeAt >= 0 && deck.FreezeAt <= _clock)
            {
                deck.Frozen = true;
                deck.FreezeAt = -1;
            }
        if (_nextWrite <= _clock)
            Tick();
    }

    public bool Mix(float[] mix, int offset, int frames)
    {
        if (Holding)
        {
            MixLeaving(mix, offset, frames);
            return false;
        }
        var done = 0;
        while (done < frames)
        {
            var span = (int)Math.Min(frames - done, Math.Max(NextEvent() - _clock, 0));
            if (span == 0)
            {
                Due();
                continue;
            }
            foreach (var deck in _stack)
            {
                if (deck.Frozen)
                    continue;
                var from = deck.Gain;
                deck.Level.Advance(span);
                deck.Rest.Advance(span);
                deck.Player.Mix(mix, offset + done, span, from, deck.Gain);
            }
            MixLeaving(mix, offset + done, span);
            _clock += span;
            done += span;
            Due();
        }
        return true;
    }

    void MixLeaving(float[] mix, int offset, int frames)
    {
        foreach (var deck in _leaving)
        {
            var from = deck.Gain;
            deck.Level.Advance(frames);
            deck.Rest.Advance(frames);
            deck.Player.Mix(mix, offset, frames, from, deck.Gain);
        }
        Drop();
    }

    void Drop()
    {
        for (var i = _leaving.Count - 1; i >= 0; i--)
            if (_leaving[i].Player.Finished)
            {
                _leaving[i].Player.Release();
                _leaving.RemoveAt(i);
            }
    }

    public void Advance(long samples)
    {
        while (samples > 0)
        {
            var span = Math.Min(samples, Math.Max(NextEvent() - _clock, 0));
            if (span == 0)
            {
                Due();
                continue;
            }
            foreach (var deck in _stack)
            {
                if (deck.Frozen)
                    continue;
                deck.Level.Advance(span);
                deck.Rest.Advance(span);
                deck.Player.Advance(span);
            }
            foreach (var deck in _leaving)
            {
                deck.Level.Advance(span);
                deck.Rest.Advance(span);
                deck.Player.Advance(span);
            }
            Drop();
            _clock += span;
            samples -= span;
            Due();
        }
    }

    public bool Quiet { get; set; }

    public void Wake()
    {
        Quiet = false;
        for (var i = 0; i < _stack.Count; i++)
            _stack[i].Player.Wake(i == _stack.Count - 1);
        foreach (var deck in _leaving)
            deck.Player.Wake(false);
    }

    public void StopAll()
    {
        for (var i = _stack.Count - 1; i >= 0; i--)
        {
            var deck = _stack[i];
            if (deck.Frozen)
                deck.Player.Release();
            else
                Leave(deck, null);
        }
        _stack.Clear();
    }

    public void Release()
    {
        foreach (var deck in _stack.Concat(_leaving))
            deck.Player.Release();
        _stack.Clear();
        _leaving.Clear();
    }

    public string Describe() => _stack.Count == 0 ? "silence" : string.Join(" under ", _stack.AsEnumerable().Reverse().Select(d => $"{d.Piece}{(d.Frozen ? " (suspended)" : d.FreezeAt >= 0 ? " (suspending)" : "")}"));
}
