using System.Numerics;

namespace OcarinaNotes;

public enum ClerkMood
{
    Greeting,
    Idle,
    Offering,
    Delivering,
    Startled,
    StartledAgain,
    Calming,
    Warning,
    ThrownOut,
    Shut,
    Forgiven,
    Dozing,
    DozingHappy,
    Waking
}

public sealed class ClerkAnimator
{
    public const float FramesPerSecond = 30f;
    const float Fade = 0.2f;
    const float BlinkEdge = 0.06f;
    const float BlinkSoonest = 2f;
    const float BlinkLatest = 5f;

    sealed class Layer
    {
        public BfresClip? Clip;
        public float Time;
        public BfresClip? Then;
        public Func<BfresClip, BfresClip?> Follow = _ => null;
        public BfresClip? From;
        public float FromTime;
        public float Fading = Fade;

        public void Play(BfresClip? clip, BfresClip? then)
        {
            if (clip is null)
                return;
            From = Clip;
            FromTime = Time;
            Fading = From is null ? Fade : 0;
            Clip = clip;
            Time = 0;
            Then = then;
        }

        public void Advance(float dt)
        {
            Time += dt;
            FromTime += dt;
            Fading = Math.Min(Fade, Fading + dt);
            if (Clip is { Looping: false } once && Time * FramesPerSecond >= once.Frames && Then is not null)
                Play(Then, Follow(Then));
        }
    }

    readonly BfresModel _model;
    readonly IReadOnlyDictionary<string, BfresClip> _clips;
    readonly ClerkCast _cast;
    readonly Dictionary<string, int> _index;
    readonly HashSet<int> _bodyBones = new();
    readonly Dictionary<BfresClip, int[]> _targets = new();
    readonly Vector3[] _restScale;
    readonly Quaternion[] _restRotation;
    readonly Vector3[] _restTranslation;
    readonly Vector3[] _scale;
    readonly Quaternion[] _rotation;
    readonly Vector3[] _translation;
    readonly Matrix4x4[] _world;
    readonly Layer _body = new();
    readonly Layer _face = new();
    readonly Random _random = new();
    float _blink = -1;
    float _nextBlink;
    ClerkMood _interrupted = ClerkMood.Idle;
    ClerkMood? _after;

    public ClerkAnimator(Clerk clerk, ClerkCast cast)
    {
        _clips = clerk.Clips;
        _cast = cast;
        Placement = cast.Placement;
        _model = clerk.Model;
        var count = _model.Bones.Count;
        _index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
            _index.TryAdd(_model.Bones[i].Name, i);
        _restScale = _model.Bones.Select(b => b.Scale).ToArray();
        _restRotation = _model.Bones.Select(b => BfresModel.Euler(b.Rotation)).ToArray();
        _restTranslation = _model.Bones.Select(b => b.Translation).ToArray();
        _scale = new Vector3[count];
        _rotation = new Quaternion[count];
        _translation = new Vector3[count];
        _world = new Matrix4x4[count];
        foreach (var clip in _clips.Values)
            _targets[clip] = clip.Tracks.Select(t => _index.TryGetValue(t.Bone, out var b) ? b : -1).ToArray();
        foreach (var name in cast.BodyClips)
            if (_clips.TryGetValue(name, out var body))
                foreach (var b in _targets[body])
                    if (b >= 0)
                        _bodyBones.Add(b);
        _body.Follow = c => Clip(_cast.After(c.Name));
        _nextBlink = NextBlink();
        Mood = ClerkMood.Idle;
        Set(ClerkMood.Idle);
    }

    public ClerkMood Mood { get; private set; }

    public Matrix4x4 Placement { get; set; }

    public bool Startled => Mood is ClerkMood.Startled or ClerkMood.StartledAgain;

    BfresClip? Clip(string? name) => name is null ? null : _clips.GetValueOrDefault(name);

    MoodClips Of(ClerkMood mood) => _cast.Moods.GetValueOrDefault(mood) ?? _cast.Moods[ClerkMood.Idle];

    float NextBlink() => BlinkSoonest + (float)_random.NextDouble() * (BlinkLatest - BlinkSoonest);

    public bool Busy => _body.Clip is { Looping: false } once && _body.Time * FramesPerSecond < once.Frames;

    public void Set(ClerkMood mood)
    {
        if (Mood == ClerkMood.Waking && Busy && mood != ClerkMood.Waking && !IsStartle(mood))
        {
            _after = mood;
            return;
        }
        _after = null;
        Play(mood);
    }

    static bool IsStartle(ClerkMood mood) => mood is ClerkMood.Startled or ClerkMood.StartledAgain;

    void Play(ClerkMood mood)
    {
        Mood = mood;
        var clips = Of(mood);
        if (clips.BodyThen is null && _body.Clip?.Name == clips.Body && _body.Clip is { Looping: true })
        {
            if (_face.Clip?.Name != clips.Face)
                _face.Play(Clip(clips.Face), Clip(clips.FaceThen));
            return;
        }
        _body.Play(Clip(clips.Body), Clip(clips.BodyThen ?? _cast.After(clips.Body)));
        _face.Play(Clip(clips.Face), Clip(clips.FaceThen));
    }

    public void Startle()
    {
        if (!Startled)
            _interrupted = Mood;
        _after = null;
        Play(Startled && _cast.Moods.ContainsKey(ClerkMood.StartledAgain) && Clip(Of(ClerkMood.StartledAgain).Body) is not null ? ClerkMood.StartledAgain : ClerkMood.Startled);
    }

    public void Calm()
    {
        if (!Startled)
            return;
        var back = Of(_interrupted);
        var calm = Of(ClerkMood.Calming);
        Mood = _interrupted;
        _body.Play(Clip(calm.Body), Clip(back.BodyThen ?? back.Body));
        _face.Play(Clip(calm.Face), Clip(back.FaceThen ?? back.Face));
    }

    public void Quiet()
    {
        if (Mood is ClerkMood.Shut or ClerkMood.Dozing or ClerkMood.DozingHappy or ClerkMood.Warning or ClerkMood.ThrownOut || Startled)
            return;
        var face = Of(ClerkMood.Idle).Face;
        if (_face.Clip?.Name != face)
            _face.Play(Clip(face), null);
    }

    bool Blinks => !Startled && Mood is not (ClerkMood.Dozing or ClerkMood.DozingHappy or ClerkMood.Waking);

    public void Advance(float dt)
    {
        _body.Advance(dt);
        _face.Advance(dt);
        if (Mood == ClerkMood.Waking && !Busy)
        {
            Mood = ClerkMood.Idle;
            if (_after is { } after)
            {
                _after = null;
                Play(after);
            }
        }
        if (_blink >= 0)
        {
            _blink += dt;
            if (Clip(ClerkCast.Blink) is not { } blink || _blink * FramesPerSecond >= blink.Frames)
            {
                _blink = -1;
                _nextBlink = NextBlink();
            }
        }
        else if ((_nextBlink -= dt) <= 0 && Blinks)
            _blink = 0;
    }

    public void Pose(Vector4[] palette)
    {
        var model = Placement;
        Array.Copy(_restScale, _scale, _scale.Length);
        Array.Copy(_restRotation, _rotation, _rotation.Length);
        Array.Copy(_restTranslation, _translation, _translation.Length);
        Apply(_body, b => _bodyBones.Contains(b), false);
        Apply(_face, b => !_bodyBones.Contains(b), false);
        if (_blink >= 0 && Blinks && Clip(ClerkCast.Blink) is { } blink)
        {
            var length = blink.Frames / FramesPerSecond;
            var weight = Math.Clamp(Math.Min(_blink, length - _blink) / BlinkEdge, 0, 1);
            Sample(blink, _blink, b => !_bodyBones.Contains(b), weight, true);
        }
        _model.Skin(_scale, _rotation, _translation, model, _world, palette);
    }

    void Apply(Layer layer, Func<int, bool> owns, bool animatedOnly)
    {
        if (layer.Clip is null)
            return;
        var weight = layer.From is null ? 1 : layer.Fading / Fade;
        if (layer.From is not null && weight < 1)
            Sample(layer.From, layer.FromTime, owns, 1, animatedOnly);
        Sample(layer.Clip, layer.Time, owns, weight, animatedOnly);
    }

    void Sample(BfresClip clip, float seconds, Func<int, bool> owns, float weight, bool animatedOnly)
    {
        var frame = seconds * FramesPerSecond;
        frame = clip.Looping ? frame % clip.Frames : Math.Min(frame, clip.Frames);
        var targets = _targets[clip];
        for (var t = 0; t < clip.Tracks.Count; t++)
        {
            var b = targets[t];
            if (b < 0 || !owns(b))
                continue;
            var track = clip.Tracks[t];
            if (animatedOnly && !track.Animated)
                continue;
            _model.Sample(b, track, frame, weight, _scale, _rotation, _translation);
        }
    }
}
