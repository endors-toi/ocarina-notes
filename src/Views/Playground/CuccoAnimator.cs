using System.Numerics;

namespace OcarinaNotes;

public sealed class CuccoRig
{
    public const string ModelFile = "Animal_Cucco.Animal_Cucco.bfres.zs";
    public const string Super = "Super_";
    public static readonly (string File, string Prefix)[] Animations =
    {
        ("Animal_Cucco_Animation.anim.bfres.zs", ""),
        ("Animal_SuperCucco_Animation.anim.bfres.zs", Super)
    };
    const string RootBone = "Root";
    const string ClosedWings = "Wing_Close";
    const string OpenWings = "Wing_Open";
    const int ForwardChannel = 5;

    readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    readonly Dictionary<BfresClip, int[]> _targets = new();
    readonly Dictionary<BfresClip, bool> _open = new();
    readonly Dictionary<BfresClip, BfresCurve?> _forward = new();

    public CuccoRig(Creature creature)
    {
        Creature = creature;
        Model = creature.Model;
        for (var i = 0; i < Model.Bones.Count; i++)
            _index.TryAdd(Model.Bones[i].Name, i);
        Root = Bone(RootBone);
        RestScale = Model.Bones.Select(b => b.Scale).ToArray();
        RestRotation = Model.Bones.Select(b => BfresModel.Euler(b.Rotation)).ToArray();
        RestTranslation = Model.Bones.Select(b => b.Translation).ToArray();

        HiddenOpen = Owned(ClosedWings);
        HiddenClosed = Owned(OpenWings);

        foreach (var clip in creature.Clips.Values)
        {
            var targets = clip.Tracks.Select(t => _index.TryGetValue(t.Bone, out var b) ? b : -1).ToArray();
            _targets[clip] = targets;
            var opens = false;
            var closes = false;
            foreach (var track in clip.Tracks)
            {
                if (!track.Animated)
                    continue;
                opens |= track.Bone.StartsWith(OpenWings, StringComparison.Ordinal);
                closes |= track.Bone.StartsWith(ClosedWings, StringComparison.Ordinal);
            }
            _open[clip] = opens && !closes;
            var root = Array.IndexOf(targets, Root);
            _forward[clip] = root >= 0 ? clip.Tracks[root].Channels[ForwardChannel] : null;
        }

        var rest = ModelRenderer.Palette();
        ModelRenderer.Rest(Model, Matrix4x4.Identity, rest);
        var top = 0f;
        var reach = 0f;
        for (var s = 0; s < Model.Shapes.Count; s++)
        {
            var shape = Model.Shapes[s];
            if (!creature.Drawn.Contains(shape.Material) || HiddenClosed.Contains(s))
                continue;
            for (var v = 0; v < shape.Positions.Length; v++)
            {
                var b = shape.Bones[v * 4] * 3;
                if (b + 2 >= rest.Length)
                    continue;
                var p = new Vector4(shape.Positions[v], 1);
                var at = new Vector3(Vector4.Dot(rest[b], p), Vector4.Dot(rest[b + 1], p), Vector4.Dot(rest[b + 2], p));
                top = Math.Max(top, at.Y);
                reach = Math.Max(reach, MathF.Sqrt(at.X * at.X + at.Z * at.Z));
            }
        }
        Height = top;
        Reach = reach;
    }

    public Creature Creature { get; }
    public BfresModel Model { get; }
    public int Root { get; }
    public Vector3[] RestScale { get; }
    public Quaternion[] RestRotation { get; }
    public Vector3[] RestTranslation { get; }
    public IReadOnlySet<int> HiddenOpen { get; }
    public IReadOnlySet<int> HiddenClosed { get; }
    public float Height { get; }
    public float Reach { get; }

    public int Bone(string name) => _index.TryGetValue(name, out var b) ? b : -1;

    public BfresClip? Clip(string name) => Creature.Clips.GetValueOrDefault(name);

    public int[] Targets(BfresClip clip) => _targets[clip];

    public bool Open(BfresClip clip) => _open[clip];

    public float Forward(BfresClip clip, float frame)
    {
        if (_forward[clip] is not { } curve || clip.Frames < 2)
            return 0;
        var at = Math.Clamp(frame, 0.5f, clip.Frames - 0.5f);
        return (curve.Sample(at + 0.5f) - curve.Sample(at - 0.5f)) * CuccoAnimator.FramesPerSecond;
    }

    HashSet<int> Owned(string bone)
    {
        var owner = Bone(bone);
        var shapes = new HashSet<int>();
        for (var i = 0; i < Model.Shapes.Count; i++)
            if (owner >= 0 && Model.Shapes[i].Owner == owner)
                shapes.Add(i);
        return shapes;
    }
}

public sealed class CuccoAnimator
{
    public const float FramesPerSecond = 30f;
    const float Fade = 0.15f;

    readonly CuccoRig _rig;
    readonly Vector3[] _scale;
    readonly Quaternion[] _rotation;
    readonly Vector3[] _translation;
    readonly Matrix4x4[] _world;
    BfresClip? _clip;
    BfresClip? _then;
    BfresClip? _from;
    float _time;
    float _fromTime;
    float _fading = Fade;

    public CuccoAnimator(CuccoRig rig)
    {
        _rig = rig;
        var count = rig.Model.Bones.Count;
        _scale = new Vector3[count];
        _rotation = new Quaternion[count];
        _translation = new Vector3[count];
        _world = new Matrix4x4[count];
        Palette = ModelRenderer.Palette();
    }

    public Vector4[] Palette { get; }

    public string? Playing => _clip?.Name;

    public bool Done => _clip is null || (!_clip.Looping && _time * FramesPerSecond >= _clip.Frames);

    public float Cycle => _clip is null ? 0 : _clip.Frames / FramesPerSecond;

    public float Speed => _clip is null ? 0 : _rig.Forward(_clip, Frame(_clip, _time));

    public IReadOnlySet<int> Hidden => _clip is not null && _rig.Open(_clip) ? _rig.HiddenOpen : _rig.HiddenClosed;

    public bool Play(string name, string? then = null)
    {
        if (_rig.Clip(name) is not { } clip)
            return false;
        if (clip == _clip && clip.Looping)
            return true;
        _from = _clip;
        _fromTime = _time;
        _fading = _from is null ? Fade : 0;
        _clip = clip;
        _time = 0;
        _then = then is null ? null : _rig.Clip(then);
        return true;
    }

    public void Advance(float dt)
    {
        _time += dt;
        _fromTime += dt;
        _fading = Math.Min(Fade, _fading + dt);
        if (_then is { } then && Done)
        {
            _then = null;
            Play(then.Name);
        }
    }

    static float Frame(BfresClip clip, float seconds)
    {
        var frame = seconds * FramesPerSecond;
        return clip.Looping ? frame % clip.Frames : Math.Min(frame, clip.Frames);
    }

    public Matrix4x4 World(int bone) => bone >= 0 && bone < _world.Length ? _world[bone] : Matrix4x4.Identity;

    public void Pose(Matrix4x4 placement)
    {
        Array.Copy(_rig.RestScale, _scale, _scale.Length);
        Array.Copy(_rig.RestRotation, _rotation, _rotation.Length);
        Array.Copy(_rig.RestTranslation, _translation, _translation.Length);
        if (_clip is not null)
        {
            var weight = _from is null ? 1 : _fading / Fade;
            if (_from is not null && weight < 1)
                Sample(_from, _fromTime, 1);
            Sample(_clip, _time, weight);
        }
        _rig.Model.Skin(_scale, _rotation, _translation, placement, _world, Palette);
    }

    void Sample(BfresClip clip, float seconds, float weight)
    {
        var frame = Frame(clip, seconds);
        var targets = _rig.Targets(clip);
        for (var t = 0; t < clip.Tracks.Count; t++)
        {
            var b = targets[t];
            if (b < 0 || b == _rig.Root)
                continue;
            _rig.Model.Sample(b, clip.Tracks[t], frame, weight, _scale, _rotation, _translation);
        }
    }
}
