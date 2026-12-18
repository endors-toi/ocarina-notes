using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;

namespace OcarinaNotes;

public sealed partial class PlaygroundTable
{
    public const int DrumCount = 200;
    const float DrumRadius = 1.15f;
    const float DrumFloor = -0.4f;
    const float DrumRim = 0.05f;
    const float DrumWall = 0.08f;
    const int DrumSides = 28;
    const float PoleHalf = 0.07f;
    const float PoleTop = 0.35f;
    const float ArmHeight = 0.1f;
    const float ArmThick = 0.06f;
    const float ArmGap = 0.3f;
    const float Turning = 0.7f;
    const float DigTime = 30f;
    const float Linger = 1.4f;
    const float DrumPitch = 66f;
    const float DrumDistance = 4f;
    const float HideAfter = 0.8f;
    const float BinX = 1.6f;
    const float BinZ = 0.75f;
    const float BinHalfX = 0.22f;
    const float BinHalfZ = 0.3f;
    const float BinWall = 0.04f;
    const float BinHeight = 0.22f;
    const float Banked = 0.3f;

    readonly List<(Vector3 Centre, Vector3 Size, Quaternion Turn)> _trayParts = new();
    readonly List<StaticHandle> _trayHandles = new();
    readonly List<StaticHandle> _drumHandles = new();
    readonly List<Placed> _drumScenery = new();
    readonly List<(Vector3 Centre, Vector3 Size, Quaternion Turn)> _drumParts = new();
    readonly List<(BodyHandle Handle, Vector3 Size)> _arms = new();
    (TypedIndex Shape, Vector3 Size)[]? _armShapes;
    bool _digging;
    float _digTime;
    float _angle;
    int _majority;
    int _oddKind;
    BodyHandle? _odd;
    float? _linger;
    int? _foundKind;
    float _settle;
    float _banked;

    public bool Digging => _digging;

    public int? Majority => _digging ? _majority : null;

    public float SweepHeight => _digging ? DrumFloor : 0;

    public event Action<Vector3>? Found;

    public event Action<int, int>? Hid;

    public event Action<int, Vector3>? Revealed;

    public event Action? OddLost;

    public long LooseValue => Value + WaitingValue;

    public int[] TakeLoose()
    {
        var counts = new int[PlaygroundRupees.Values.Length];
        foreach (var kind in Kinds.Values)
            counts[kind]++;
        foreach (var p in _pour)
            counts[p.Kind]++;
        foreach (var kind in _chute)
            counts[kind]++;
        foreach (var r in _returning)
            counts[r.Kind]++;
        EndSweep();
        Clear();
        _pour.Clear();
        _chute.Clear();
        _returning.Clear();
        _resting.Clear();
        return counts;
    }

    public List<int[]> TakeWallets()
    {
        foreach (var f in _flying)
        {
            f.To.Counts[f.Kind]++;
            f.To.Incoming--;
        }
        _flying.Clear();
        var all = _wallets.Where(w => w.Value > 0).Select(w => w.Counts).ToList();
        foreach (var wallet in _wallets)
        {
            if (Carried == wallet.Handle)
                Release(false);
            Physics.Remove(wallet.Handle);
        }
        _wallets.Clear();
        return all;
    }

    public void Deliver(int[] counts)
    {
        if (!_digging)
        {
            Chute(counts);
            return;
        }
        foreach (var kind in PlaygroundRupees.Shuffled(counts, _random))
            _pour.Enqueue((kind, DrumDrop(_pour.Count), new Vector3(0, -1, 0)));
    }

    Vector3 DrumDrop(int i)
    {
        var angle = (float)(_random.NextDouble() * Math.PI * 2);
        var radius = (DrumRadius - 0.3f) * MathF.Sqrt((float)_random.NextDouble());
        return new Vector3(radius * MathF.Cos(angle), DrumFloor + 0.5f + i % 8 * 0.1f, radius * MathF.Sin(angle));
    }

    void BuildDrum()
    {
        if (_drumParts.Count > 0)
            return;
        var floor = PlaygroundPalette.Linear(PlaygroundPalette.SideBottom);
        var staves = new[] { PlaygroundPalette.Linear(PlaygroundPalette.SideTop), PlaygroundPalette.Linear(PlaygroundPalette.FrontBottom) };
        var iron = PlaygroundPalette.Linear(PlaygroundPalette.IronLight);
        var side = DrumRadius * MathF.Sqrt(2);
        for (var k = 0; k < 6; k++)
        {
            var part = (new Vector3(0, DrumFloor - 0.1f, 0), new Vector3(side, 0.2f, side), Quaternion.CreateFromAxisAngle(Vector3.UnitY, k * MathF.PI / 12));
            _drumParts.Add(part);
            _drumScenery.Add(new Placed(Matrix4x4.CreateScale(part.Item2) * Matrix4x4.CreateFromQuaternion(part.Item3) * Matrix4x4.CreateTranslation(part.Item1), new Vector4(floor, 1)));
        }
        var bottom = DrumFloor - 0.2f;
        var ring = DrumRadius + DrumWall / 2;
        var width = MathF.Tau * (DrumRadius + DrumWall) / DrumSides * 1.08f;
        for (var k = 0; k < DrumSides; k++)
        {
            var a = k * MathF.Tau / DrumSides;
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -a);
            var centre = new Vector3(MathF.Cos(a) * ring, (bottom + DrumRim) / 2, MathF.Sin(a) * ring);
            var size = new Vector3(DrumWall, DrumRim - bottom, width);
            _drumParts.Add((centre, size, turn));
            _drumScenery.Add(new Placed(Matrix4x4.CreateScale(size) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(centre), new Vector4(staves[k % 2], 1)));
            foreach (var y in new[] { DrumRim - 0.06f, bottom + 0.12f })
                _drumScenery.Add(new Placed(Matrix4x4.CreateScale(new Vector3(0.03f, 0.04f, width)) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(new Vector3(MathF.Cos(a) * (ring + DrumWall / 2 + 0.01f), y, MathF.Sin(a) * (ring + DrumWall / 2 + 0.01f))), new Vector4(iron, 1)));
        }
        var bin = new[]
        {
            (new Vector3(0, -0.05f, 0), new Vector3(BinHalfX * 2, 0.1f, BinHalfZ * 2)),
            (new Vector3(0, BinHeight / 2, BinHalfZ - BinWall / 2), new Vector3(BinHalfX * 2, BinHeight, BinWall)),
            (new Vector3(0, BinHeight / 2, -BinHalfZ + BinWall / 2), new Vector3(BinHalfX * 2, BinHeight, BinWall)),
            (new Vector3(BinHalfX - BinWall / 2, BinHeight / 2, 0), new Vector3(BinWall, BinHeight, BinHalfZ * 2 - BinWall * 2)),
            (new Vector3(-BinHalfX + BinWall / 2, BinHeight / 2, 0), new Vector3(BinWall, BinHeight, BinHalfZ * 2 - BinWall * 2))
        };
        var binColours = new[] { floor, staves[0], staves[0], staves[1], staves[1] };
        for (var k = 0; k < bin.Length; k++)
        {
            var centre = bin[k].Item1 + new Vector3(BinX, 0, BinZ);
            _drumParts.Add((centre, bin[k].Item2, Quaternion.Identity));
            _drumScenery.Add(new Placed(Matrix4x4.CreateScale(bin[k].Item2) * Matrix4x4.CreateTranslation(centre), new Vector4(binColours[k], 1)));
        }
        foreach (var x in new[] { -BinHalfX, BinHalfX - BinWall })
            foreach (var z in new[] { -BinHalfZ, BinHalfZ - BinWall })
                _drumScenery.Add(new Placed(Matrix4x4.CreateScale(new Vector3(BinWall + 0.012f, BinHeight + 0.01f, BinWall + 0.012f)) * Matrix4x4.CreateTranslation(BinX + x + BinWall / 2, BinHeight / 2, BinZ + z + BinWall / 2), new Vector4(iron, 1)));
        var length = DrumRadius - ArmGap - PoleHalf;
        _armShapes = new[]
        {
            new Vector3(PoleHalf * 2, PoleTop - DrumFloor, PoleHalf * 2),
            new Vector3(length, ArmHeight, ArmThick),
            new Vector3(length, ArmHeight, ArmThick)
        }.Select(size => (Physics.Shape(new Box(size.X, size.Y, size.Z)), size)).ToArray();
    }

    public void StartDrum(int majority, int oddKind, int count)
    {
        if (Playing)
            return;
        BuildDrum();
        _digging = true;
        _digTime = 0;
        _angle = 0;
        _majority = majority;
        _oddKind = oddKind;
        _odd = null;
        _linger = null;
        _foundKind = null;
        _settle = 0;
        _banked = 0;
        foreach (var handle in _trayHandles)
            Physics.Remove(handle);
        _trayHandles.Clear();
        foreach (var (centre, size, turn) in _drumParts)
            _drumHandles.Add(Physics.Box(centre, size, turn));
        for (var i = 0; i < _armShapes!.Length; i++)
        {
            var (shape, size) = _armShapes[i];
            var (position, orientation) = ArmPose(i, _angle);
            _arms.Add((Physics.Simulation.Bodies.Add(BodyDescription.CreateKinematic(new RigidPose(position, orientation),
                new CollidableDescription(shape, PlaygroundPhysics.Margin), new BodyActivityDescription(-1))), size));
        }
        for (var i = 0; i <= count; i++)
            _pour.Enqueue((majority, DrumDrop(i), new Vector3(0, -1, 0)));
        Home(DrumPitch, DrumDistance, new Vector3(0, DrumFloor / 2, 0));
    }

    (Vector3 Position, Quaternion Orientation) ArmPose(int i, float angle)
    {
        if (i == 0)
            return (new Vector3(0, (PoleTop + DrumFloor) / 2, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle));
        var phi = angle + (i - 1) * MathF.PI;
        var r = PoleHalf + (DrumRadius - ArmGap - PoleHalf) / 2;
        return (new Vector3(MathF.Cos(phi) * r, DrumFloor + ArmHeight / 2, -MathF.Sin(phi) * r), Quaternion.CreateFromAxisAngle(Vector3.UnitY, phi));
    }

    void Spin()
    {
        if (!_digging || _arms.Count == 0)
            return;
        _angle += Turning * PlaygroundPhysics.Step;
        var turning = new Vector3(0, Turning, 0);
        for (var i = 0; i < _arms.Count; i++)
        {
            var (position, orientation) = ArmPose(i, _angle);
            var body = Physics.Simulation.Bodies[_arms[i].Handle];
            body.Pose = new RigidPose(position, orientation);
            body.Velocity.Linear = Vector3.Cross(turning, position with { Y = 0 });
            body.Velocity.Angular = turning;
            body.Awake = true;
            Physics.Simulation.Bodies.UpdateBounds(_arms[i].Handle);
        }
    }

    IEnumerable<Placed> Arms()
    {
        var pole = new Vector4(PlaygroundPalette.Linear(PlaygroundPalette.IronBase), 1);
        var arm = new Vector4(PlaygroundPalette.Linear(PlaygroundPalette.IronLight), 1);
        for (var i = 0; i < _arms.Count; i++)
        {
            var pose = Physics.Pose(_arms[i].Handle);
            yield return new Placed(Matrix4x4.CreateScale(_arms[i].Size) * Matrix4x4.CreateFromQuaternion(pose.Orientation) * Matrix4x4.CreateTranslation(pose.Position), i == 0 ? pole : arm);
        }
    }

    static bool InBin(Vector3 at) =>
        MathF.Abs(at.X - BinX) < BinHalfX - BinWall && MathF.Abs(at.Z - BinZ) < BinHalfZ - BinWall && at.Y > -0.05f && at.Y < BinHeight + 0.1f;

    static bool InDrum(Vector3 at) => new Vector2(at.X, at.Z).Length() < DrumRadius && at.Y < DrumRim;

    void Hide()
    {
        var pile = Bodies().Where(b => b.Kind == _majority && b.Handle != Carried && InDrum(b.Position)).ToList();
        if (pile.Count == 0)
            return;
        var ranked = pile.Select(b =>
        {
            var covered = 0;
            var near = 0;
            foreach (var other in pile)
            {
                if (other.Handle == b.Handle)
                    continue;
                var flat = new Vector2(other.Position.X - b.Position.X, other.Position.Z - b.Position.Z).Length();
                if (flat < 0.35f)
                    near++;
                if (flat < 0.18f && other.Position.Y > b.Position.Y + 0.02f)
                    covered++;
            }
            return (b.Handle, Score: covered * 2 + near);
        }).OrderByDescending(r => r.Score).Take(5).ToList();
        var chosen = ranked[_random.Next(ranked.Count)].Handle;
        Become(chosen, _oddKind);
        _odd = chosen;
        Hid?.Invoke(_majority, _oddKind);
    }

    void Lose()
    {
        _odd = null;
        _linger = Linger;
        OddLost?.Invoke();
    }

    void Dig(float seconds)
    {
        if (!_digging)
            return;
        if (_linger is { } linger)
        {
            linger -= seconds;
            _linger = linger;
            if (linger <= 0)
                EndDrum(true);
            return;
        }
        _digTime += seconds;
        if (_odd is null && _pour.Count == 0 && (_settle += seconds) >= HideAfter)
            Hide();
        if (_odd is { } held && held != Carried && Physics.Simulation.Bodies.BodyExists(held) && InBin(Physics.Pose(held).Position))
        {
            if ((_banked += seconds) >= Banked)
            {
                var at = Physics.Pose(held).Position;
                Remove(held);
                _odd = null;
                _foundKind = _oddKind;
                _linger = Linger;
                Found?.Invoke(at);
                return;
            }
        }
        else
            _banked = 0;
        if (_digTime < DigTime)
            return;
        _linger = Linger;
        if (_odd is { } odd)
        {
            var at = Physics.Pose(odd).Position;
            Remove(odd);
            _odd = null;
            Revealed?.Invoke(_oddKind, at);
        }
    }

    void EndDrum(bool pour)
    {
        var counts = new int[PlaygroundRupees.Values.Length];
        foreach (var kind in Kinds.Values)
            counts[kind]++;
        if (_foundKind is { } found)
            counts[found]++;
        EndSweep();
        Clear();
        _pour.Clear();
        _resting.Clear();
        foreach (var (handle, _) in _arms)
            Physics.Remove(handle);
        _arms.Clear();
        foreach (var handle in _drumHandles)
            Physics.Remove(handle);
        _drumHandles.Clear();
        if (_trayHandles.Count == 0)
            foreach (var (centre, size, turn) in _trayParts)
                _trayHandles.Add(Physics.Box(centre, size, turn));
        _digging = false;
        _odd = null;
        _linger = null;
        _foundKind = null;
        _settle = 0;
        _banked = 0;
        Home(DefaultPitch, DefaultDistance, DefaultFocus);
        if (!pour)
            return;
        Pour(counts);
        Ended?.Invoke();
    }
}
