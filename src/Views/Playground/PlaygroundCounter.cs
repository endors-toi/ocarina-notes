using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuUtilities;

namespace OcarinaNotes;

public enum CounterPhase
{
    Still,
    Arm,
    Opening,
    Emptying,
    Closing
}

public sealed class PlaygroundCounter : PlaygroundStage
{
    public const float Top = 1.02f;
    const float Slab = 0.06f;
    const float Left = -1.5f;
    const float Right = 1.5f;
    const float Back = 0.4f;
    const float Front = 1.3f;
    const float CasketX = -0.2f;
    const float CasketZ = 0.93f;
    const float HalfX = 0.475f;
    const float HalfZ = 0.27f;
    const float Wall = 0.04f;
    const float Depth = 0.34f;
    const float CasketFloor = Top - Depth;
    const float Rim = 0.025f;
    const float RimHeight = 0.012f;
    const float Door = 0.03f;
    const float Catch = 0.45f;
    const float LeverX = 0.62f;
    const float LeverZ = 0.95f;
    const float Arm = 0.34f;
    const float Rest = -20f;
    const float Pulled = 65f;
    const float ArmTime = 0.3f;
    const float OpenTime = 0.4f;
    const float Wait = 1.5f;
    const float CloseTime = 0.3f;
    const float DoorOpen = 100f;
    const float Resting = 0.15f;
    const float ButtonX = 0.66f;
    const float ButtonZ = 1.19f;
    const float PressTime = 0.3f;
    static readonly Vector3 Eye = new(0, 1.75f, 4.6f);
    static readonly Vector3 Look = new(0, 1.575f, 0.8f);
    static readonly Vector2[] Shelf = { new(0.62f, 0.6f), new(0.9f, 0.68f) };

    readonly List<Placed> _scenery = new();
    readonly HashSet<BodyHandle> _outgoing = new();
    readonly Dictionary<BodyHandle, (int[] Counts, int Look)> _wallets = new();
    readonly HashSet<BodyHandle> _stored = new();
    readonly Random _random = new();
    readonly BodyHandle _door;
    float _phaseTime;
    float _lever = Rest;
    float _doorAngle;
    float _rattle = -1;
    float _spring = -1;
    float _springFrom;
    float _press = -1;

    public PlaygroundCounter(RupeeMesh mesh, ThreadDispatcher threads) : base(mesh, threads)
    {
        var top = PlaygroundPalette.Linear(PlaygroundPalette.FrontTop);
        var front = PlaygroundPalette.Linear(PlaygroundPalette.FrontBottom);
        var side = PlaygroundPalette.Linear(PlaygroundPalette.SideTop);
        var dark = PlaygroundPalette.Linear(PlaygroundPalette.SideBottom);
        var iron = PlaygroundPalette.Linear(PlaygroundPalette.IronBase);
        void Solid(float x0, float x1, float y0, float y1, float z0, float z1, Vector3 colour, bool collide = true)
        {
            var centre = new Vector3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2);
            var size = new Vector3(x1 - x0, y1 - y0, z1 - z0);
            if (collide)
                Physics.Box(centre, size, Quaternion.Identity);
            _scenery.Add(new Placed(Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(centre), new Vector4(colour, 1)));
        }
        float hx0 = CasketX - HalfX, hx1 = CasketX + HalfX, hz0 = CasketZ - HalfZ, hz1 = CasketZ + HalfZ;
        Solid(Left, hx0, Top - Slab, Top, Back, Front, top);
        Solid(hx1, Right, Top - Slab, Top, Back, Front, top);
        Solid(hx0, hx1, Top - Slab, Top, Back, hz0, top);
        Solid(hx0, hx1, Top - Slab, Top, hz1, Front, top);
        Solid(Left, Right, 0, Top - Slab, Front - 0.05f, Front, front);
        Solid(Left, Right, Top - Slab - 0.04f, Top - Slab, Front - 0.07f, Front + 0.02f, iron);
        Solid(Left, Left + 0.05f, 0, Top - Slab, Back, Front, dark);
        Solid(Right - 0.05f, Right, 0, Top - Slab, Back, Front, dark);
        var bottom = CasketFloor - Door;
        Solid(hx0 - Wall, hx1 + Wall, bottom, Top - Slab, hz0 - Wall, hz0, side);
        Solid(hx0 - Wall, hx1 + Wall, bottom, Top - Slab, hz1, hz1 + Wall, side);
        Solid(hx0 - Wall, hx0, bottom, Top - Slab, hz0, hz1, side);
        Solid(hx1, hx1 + Wall, bottom, Top - Slab, hz0, hz1, side);
        Solid(hx0 - Rim, hx1 + Rim, Top - 0.002f, Top + RimHeight, hz0 - Rim, hz0, iron, false);
        Solid(hx0 - Rim, hx1 + Rim, Top - 0.002f, Top + RimHeight, hz1, hz1 + Rim, iron, false);
        Solid(hx0 - Rim, hx0, Top - 0.002f, Top + RimHeight, hz0, hz1, iron, false);
        Solid(hx1, hx1 + Rim, Top - 0.002f, Top + RimHeight, hz0, hz1, iron, false);
        Solid(LeverX - 0.09f, LeverX + 0.09f, Top, Top + 0.1f, LeverZ - 0.09f, LeverZ + 0.09f, dark);
        if (Minigames)
            Solid(ButtonX - 0.08f, ButtonX + 0.08f, Top, Top + 0.04f, ButtonZ - 0.08f, ButtonZ + 0.08f, iron);
        Physics.Box(new Vector3(0, -0.5f, 0.8f), new Vector3(6, 0.2f, 6), Quaternion.Identity);

        var shape = Physics.Shape(new Box(HalfX * 2, Door, HalfZ * 2));
        _door = Physics.Simulation.Bodies.Add(BodyDescription.CreateKinematic(DoorPose(0), new CollidableDescription(shape, PlaygroundPhysics.Margin), new BodyActivityDescription(-1)));
    }

    protected override float Floor => Top;

    public override Vector3 FloorPoint(Vector3 at) => Clamp(at) with { Y = Top };

    public IReadOnlyList<Placed> Scenery => _scenery;

    public CounterPhase Phase { get; private set; }

    public bool Delivering => Phase != CounterPhase.Still;

    public int[]? Result { get; private set; }

    public event Action<int, bool>? Caught;

    public event Action<int[]>? WalletCaught;

    public event Action<int[]>? Emptied;

    public float HoldHeight => Top + 0.35f;

    public static Vector3 FrontEdge => new(0, Top - Slab - 0.04f, Front + 0.02f);

    public long OutgoingValue => _outgoing.Sum(h => Kinds.TryGetValue(h, out var kind) ? PlaygroundRupees.Values[kind] : _wallets.TryGetValue(h, out var w) ? PlaygroundRupees.Value(w.Counts) : 0);

    public int OutgoingCount => _outgoing.Sum(h => Kinds.ContainsKey(h) ? 1 : _wallets.TryGetValue(h, out var w) ? w.Counts.Sum() : 0);

    public (long Value, int Count) InWallets => (_wallets.Values.Sum(w => PlaygroundRupees.Value(w.Counts)), _wallets.Values.Sum(w => w.Counts.Sum()));

    public IEnumerable<(BodyHandle Handle, int Look)> Wallets => _wallets.Select(w => (w.Key, w.Value.Look));

    public bool IsWallet(BodyHandle handle) => _wallets.ContainsKey(handle);

    bool Exists(BodyHandle handle) => Kinds.ContainsKey(handle) || _wallets.ContainsKey(handle);

    public BodyHandle AddWallet(int[] counts, Vector3 position)
    {
        var look = LookOf(PlaygroundRupees.Value(counts));
        var handle = WalletBody(look, position, Vector3.Zero);
        _wallets[handle] = (counts, look);
        return handle;
    }

    public void Store(int[] counts)
    {
        var slot = Shelf[_stored.Count % Shelf.Length];
        _stored.Add(AddWallet(counts, new Vector3(slot.X, Top + 0.45f + _stored.Count / Shelf.Length * 0.35f, slot.Y)));
    }

    public List<int[]> Unstore()
    {
        var all = _stored.Where(_wallets.ContainsKey).ToList().Select(TakeWallet).ToList();
        _stored.Clear();
        return all;
    }

    public int[] TakeWallet(BodyHandle handle)
    {
        if (Carried == handle)
            Release(false);
        var counts = _wallets[handle].Counts;
        _wallets.Remove(handle);
        _stored.Remove(handle);
        _outgoing.Remove(handle);
        Physics.Remove(handle);
        return counts;
    }

    public Matrix4x4 WalletPlacement(BodyHandle handle)
    {
        var pose = Physics.Pose(handle);
        return WalletPlacement(_wallets[handle].Look, pose.Position, pose.Orientation);
    }

    protected override bool Pickable(BodyHandle handle) => base.Pickable(handle) || _wallets.ContainsKey(handle);

    protected override void GatherMore(Func<Vector3, float> surface)
    {
        foreach (var (handle, wallet) in _wallets)
            Shadow(Physics.Pose(handle).Position, surface, WalletShadow(wallet.Look));
    }

    IEnumerable<(BodyHandle Handle, Vector3 Position, float Speed)> Everything()
    {
        foreach (var (handle, _, position, speed) in Bodies())
            yield return (handle, position, speed);
        foreach (var handle in _wallets.Keys)
        {
            var body = Physics.Simulation.Bodies[handle];
            yield return (handle, body.Pose.Position, body.Velocity.Linear.Length());
        }
    }

    static bool InCasket(Vector3 at) => MathF.Abs(at.X - CasketX) < HalfX && MathF.Abs(at.Z - CasketZ) < HalfZ && at.Y > CasketFloor - 0.1f && at.Y < Top + 3f;

    static RigidPose DoorPose(float degrees)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees * MathF.PI / 180);
        var hinge = new Vector3(CasketX, CasketFloor, CasketZ - HalfZ);
        return new RigidPose(hinge + Vector3.Transform(new Vector3(0, -Door / 2, HalfZ), turn), turn);
    }

    public static Vector3 Clamp(Vector3 at) => new(Math.Clamp(at.X, Left + 0.2f, Right - 0.2f), at.Y, Math.Clamp(at.Z, Back + 0.15f, Front - 0.15f));

    public Vector3? CarryPoint(StageCamera camera, Point point)
    {
        var area = camera.Area;
        var inside = new Point(Math.Clamp(point.X, area.Left, area.Right - 1), Math.Clamp(point.Y, area.Top, area.Bottom - 1));
        return camera.OnDepth(inside, CasketZ) is { } p ? Clamp(p with { Y = Math.Clamp(p.Y, Top + 0.15f, Top + 2.8f) }) : null;
    }

    public (int[] Counts, int Wallets, bool Resting) Contents()
    {
        var counts = new int[PlaygroundRupees.Values.Length];
        var wallets = 0;
        var resting = true;
        foreach (var (handle, kind, position, speed) in Bodies())
            if (handle != Carried && InCasket(position))
            {
                counts[kind]++;
                resting &= speed < Resting;
            }
        foreach (var (handle, wallet) in _wallets)
        {
            var body = Physics.Simulation.Bodies[handle];
            if (handle == Carried || !InCasket(body.Pose.Position))
                continue;
            for (var i = 0; i < counts.Length; i++)
                counts[i] += wallet.Counts[i];
            wallets++;
            resting &= body.Velocity.Linear.Length() < Resting;
        }
        return (counts, wallets, resting);
    }

    public void Drop(BodyHandle handle)
    {
        if (!Physics.Simulation.Bodies.BodyExists(handle))
            return;
        var body = Physics.Simulation.Bodies[handle];
        var wallet = _wallets.ContainsKey(handle);
        var spread = wallet ? 0.05f : 1f;
        var x = CasketX + ((float)_random.NextDouble() - 0.5f) * (HalfX - 0.12f) * 2 * spread;
        var z = CasketZ + ((float)_random.NextDouble() - 0.5f) * (HalfZ - 0.12f) * 2 * spread;
        body.Pose.Position = new Vector3(x, Math.Max(body.Pose.Position.Y, HoldHeight + (wallet ? 0.3f : 0)), z);
        body.Velocity.Linear = new Vector3(0, -1.5f, 0);
        body.Velocity.Angular *= 0.3f;
        body.Awake = true;
        Physics.Simulation.Bodies.UpdateBounds(handle);
    }

    void Collect()
    {
        foreach (var (handle, position, speed) in Everything().ToList())
            if (handle != Carried && !_stored.Contains(handle) && speed < Resting && position.Y > Catch && !(MathF.Abs(position.X - CasketX) < HalfX && MathF.Abs(position.Z - CasketZ) < HalfZ))
                Drop(handle);
    }

    public float Surface(Vector3 at) => MathF.Abs(at.X - CasketX) < HalfX && MathF.Abs(at.Z - CasketZ) < HalfZ ? CasketFloor : at.X > Left && at.X < Right && at.Z > Back && at.Z < Front ? Top : 0;

    public Vector3 Knob(float degrees)
    {
        var turn = degrees * MathF.PI / 180;
        return new Vector3(LeverX, Top + 0.1f, LeverZ) + new Vector3(0, MathF.Cos(turn), MathF.Sin(turn)) * Arm;
    }

    public Vector3 KnobAt => Knob(_lever);

    public static bool Minigames => false;

    public Vector3 ButtonAt => new(ButtonX, Top + 0.06f, ButtonZ);

    public void Press() => _press = 0;

    public Vector3 KnobRest => Knob(Rest);

    public Vector3 KnobPulled => Knob(Pulled);

    public void Drag(float fraction)
    {
        if (Delivering)
            return;
        _spring = -1;
        _rattle = -1;
        _lever = Rest + Math.Clamp(fraction, 0, 1) * (Pulled - Rest);
    }

    public void LetGo()
    {
        if (Delivering || _lever == Rest)
            return;
        _springFrom = _lever;
        _spring = 0;
    }

    public void Refuse()
    {
        _spring = -1;
        _lever = Rest;
        _rattle = 0;
    }

    public void Pull(int[] result)
    {
        if (Delivering)
            return;
        _outgoing.Clear();
        foreach (var (handle, position, _) in Everything())
            if (handle != Carried && InCasket(position))
                _outgoing.Add(handle);
        Result = result;
        Phase = CounterPhase.Arm;
        _phaseTime = 0;
        _spring = -1;
        _rattle = -1;
        _springFrom = _lever;
    }

    public void Reset()
    {
        Clear();
        foreach (var handle in _wallets.Keys)
            Physics.Remove(handle);
        _wallets.Clear();
        _stored.Clear();
        _outgoing.Clear();
        Result = null;
        _lever = Rest;
        _doorAngle = 0;
        _spring = -1;
        _rattle = -1;
        Next(CounterPhase.Still);
    }

    public void Advance(float seconds)
    {
        _phaseTime += seconds;
        if (_press >= 0 && (_press += seconds) > PressTime)
            _press = -1;
        if (Carried is { } carried)
            _stored.Remove(carried);
        switch (Phase)
        {
            case CounterPhase.Arm:
                _lever = _springFrom + (Pulled - _springFrom) * Math.Min(1, _phaseTime / ArmTime);
                if (_phaseTime >= ArmTime)
                    Next(CounterPhase.Opening);
                break;
            case CounterPhase.Opening:
                _doorAngle = DoorOpen * Smooth(_phaseTime / OpenTime);
                foreach (var handle in _outgoing.Where(Exists))
                {
                    var body = Physics.Simulation.Bodies[handle];
                    body.Awake = true;
                }
                if (_phaseTime >= OpenTime)
                    Next(CounterPhase.Emptying);
                break;
            case CounterPhase.Emptying:
                if (_phaseTime >= Wait || !_outgoing.Any(Exists))
                {
                    foreach (var handle in _outgoing.Where(Exists).ToList())
                        if (_wallets.ContainsKey(handle))
                            TakeWallet(handle);
                        else
                            Remove(handle);
                    _outgoing.Clear();
                    Next(CounterPhase.Closing);
                    if (Result is { } result)
                        Emptied?.Invoke(result);
                }
                break;
            case CounterPhase.Closing:
                var t = Smooth(_phaseTime / CloseTime);
                _doorAngle = DoorOpen * (1 - t);
                _lever = Pulled + (Rest - Pulled) * t;
                if (_phaseTime >= CloseTime)
                {
                    _doorAngle = 0;
                    _lever = Rest;
                    Result = null;
                    Next(CounterPhase.Still);
                }
                break;
            default:
                Collect();
                if (_spring >= 0)
                {
                    _spring += seconds;
                    var s = Smooth(_spring / 0.2f);
                    _lever = _springFrom + (Rest - _springFrom) * s;
                    if (s >= 1)
                        _spring = -1;
                }
                else if (_rattle >= 0)
                {
                    _rattle += seconds;
                    _lever = Rest + MathF.Sin(_rattle * 45) * 9 * Math.Max(0, 1 - _rattle / 0.45f);
                    if (_rattle >= 0.45f)
                    {
                        _rattle = -1;
                        _lever = Rest;
                    }
                }
                break;
        }
        var door = DoorPose(_doorAngle);
        var doorBody = Physics.Simulation.Bodies[_door];
        doorBody.Pose = door;
        doorBody.Velocity = default;
        doorBody.Awake = true;
        Physics.Simulation.Bodies.UpdateBounds(_door);
        foreach (var (handle, kind, position, _) in Bodies().ToList())
            if (position.Y < Catch && handle != Carried)
            {
                var outgoing = _outgoing.Remove(handle);
                Remove(handle);
                Caught?.Invoke(kind, outgoing);
            }
        foreach (var handle in _wallets.Keys.ToList())
            if (handle != Carried && Physics.Pose(handle).Position.Y < Catch)
            {
                var outgoing = _outgoing.Contains(handle);
                var counts = TakeWallet(handle);
                if (!outgoing)
                    WalletCaught?.Invoke(counts);
            }
    }

    void Next(CounterPhase phase)
    {
        Phase = phase;
        _phaseTime = 0;
    }

    static float Smooth(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public IEnumerable<Placed> Moving()
    {
        var wood = new Vector4(PlaygroundPalette.Linear(PlaygroundPalette.SideBottom), 1);
        var door = DoorPose(_doorAngle);
        yield return new Placed(Matrix4x4.CreateScale(HalfX * 2, Door, HalfZ * 2) * Matrix4x4.CreateFromQuaternion(door.Orientation) * Matrix4x4.CreateTranslation(door.Position), wood);
        var pivot = new Vector3(LeverX, Top + 0.1f, LeverZ);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, _lever * MathF.PI / 180);
        var arm = new Vector4(PlaygroundPalette.Linear(PlaygroundPalette.IronLight), 1);
        yield return new Placed(Matrix4x4.CreateScale(0.035f, Arm, 0.035f) * Matrix4x4.CreateTranslation(0, Arm / 2, 0) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(pivot), arm);
        var gold = new Vector4(PlaygroundPalette.Linear(Kit.Gold), 1);
        yield return new Placed(Matrix4x4.CreateScale(0.075f) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(Knob(_lever)), gold);
        var dark = new Vector4(PlaygroundPalette.Linear(PlaygroundPalette.IronDark), 1);
        yield return new Placed(Matrix4x4.CreateScale(0.06f, 0.06f, 0.06f) * Matrix4x4.CreateTranslation(pivot), dark);
        var sunk = _press >= 0 ? 0.025f * MathF.Sin(MathF.PI * _press / PressTime) : 0;
        var red = new Vector4(PlaygroundPalette.Linear(PlaygroundRupees.Plain[2]), 1);
        if (Minigames)
            yield return new Placed(Matrix4x4.CreateScale(0.1f, 0.04f, 0.1f) * Matrix4x4.CreateTranslation(ButtonX, Top + 0.06f - sunk, ButtonZ), red);
    }

    public static StageCamera Camera(Rectangle area)
    {
        var aspect = Math.Max(0.1f, area.Width / (float)Math.Max(1, area.Height));
        var distance = Vector3.Distance(Eye, Look);
        var vertical = 2 * MathF.Atan(0.74f / distance);
        var horizontal = 2 * MathF.Atan(1.02f / (distance * aspect));
        var fov = Math.Clamp(Math.Max(vertical, horizontal), 0.2f, 1.6f);
        var view = Matrix4x4.CreateLookAt(Eye, Look, Vector3.UnitY);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.05f, 60);
        return new StageCamera(view, projection, Eye, area);
    }
}
