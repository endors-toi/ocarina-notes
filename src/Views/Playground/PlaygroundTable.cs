using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuUtilities;

namespace OcarinaNotes;

public sealed class TableWallet
{
    public TableWallet(BodyHandle handle, int[]? counts = null)
    {
        Handle = handle;
        Counts = counts ?? new int[PlaygroundRupees.Values.Length];
    }

    public BodyHandle Handle { get; set; }
    public int Look { get; set; }
    public int[] Counts { get; }
    public int Incoming { get; set; }
    public long Value => PlaygroundRupees.Value(Counts);
    public bool Empty => Value == 0 && Incoming == 0;
}

public sealed partial class PlaygroundTable : PlaygroundStage
{
    public const float HalfWidth = 2f;
    public const float HalfDepth = 1.3f;
    public const float Carry = 0.6f;
    const float Reach = 10f;
    const float Rim = 0.25f;
    const float RimThick = 0.1f;
    const float Opening = 0.45f;
    const float ChuteEnd = 3f;
    const float ChuteRise = 0.6f;
    const float ChuteSide = 0.2f;
    const float Enclosure = 4f;
    const float PourEvery = 0.008f;
    const float ChuteEvery = 0.04f;
    const float HandRadius = 0.07f;
    const float HandLength = 0.6f;
    const float HandSpeed = 6f;
    const float Fov = 55f;
    const float Ease = 0.4f;
    const float DefaultPitch = 50f;
    const float DefaultDistance = 4.5f;
    const int MostWallets = 6;
    const float Flight = 0.35f;
    const float FlightSpread = 0.9f;
    const float FlightGap = 0.012f;
    const float Gone = -0.9f;
    const float Wall = 0.04f;
    const float Deep = 0.3f;
    const float RoundTime = 30f;
    const float RiseTime = 0.7f;
    const float Below = 1.3f;
    const float Caught = 0.2f;
    const float ThrowFrom = 1.5f;
    const float Lift = 0.3f;
    const float ReturnTime = 0.55f;
    const float ReturnGap = 0.08f;
    static readonly float ChuteAngle = MathF.Atan2(ChuteRise, ChuteEnd - HalfWidth);
    static readonly Vector3 WalletHome = new(-HalfWidth + 0.45f, 0.5f, HalfDepth - 0.45f);
    static readonly (int Times, float HalfX, float HalfZ, float Lane, float Swing, float Period, float Phase)[] Caskets =
    {
        (2, 0.44f, 0.32f, 1.95f, 1.1f, 7.5f, 0f),
        (3, 0.36f, 0.28f, 2.5f, 1.3f, 5.5f, 2.1f),
        (5, 0.28f, 0.24f, 3.05f, 1.5f, 4f, 4.4f)
    };
    static readonly float LaneFar = Caskets.Max(c => c.Lane + c.HalfZ);
    static readonly float BackWall = HalfDepth + RimThick + 0.05f;
    static readonly Vector3 DefaultFocus = new(0, 0, -0.4f);

    enum Round
    {
        Idle,
        Rising,
        Running,
        Sinking,
        Closing
    }

    readonly List<TableWallet> _wallets = new();
    readonly List<(int Kind, Vector3 From, Quaternion Turn, TableWallet To, float Time)> _flying = new();
    readonly List<(int Kind, Vector3 From, Vector3 To, Quaternion Turn, float Time)> _returning = new();
    readonly Dictionary<BodyHandle, float> _resting = new();
    readonly (TypedIndex Shape, Vector3 Offset, Vector3 Size)[][] _casketShapes;
    readonly BodyHandle[][] _casketBodies;
    Round _round;
    float _roundTime;
    float _sway;
    StaticHandle? _backWall;
    readonly List<Placed> _scenery = new();
    readonly Queue<(int Kind, Vector3 Position, Vector3 Velocity)> _pour = new();
    readonly Queue<int> _chute = new();
    readonly Random _random = new();
    readonly TypedIndex _handShape;
    BodyHandle? _hand;
    Vector3 _handTarget;
    float _pourClock;
    float _chuteClock;
    float _yaw;
    float _pitch = DefaultPitch;
    float _distance = DefaultDistance;
    Vector3 _focus = DefaultFocus;
    float _homePitch = DefaultPitch;
    float _homeDistance = DefaultDistance;
    Vector3 _homeFocus = DefaultFocus;
    (float Yaw, float Pitch, float Distance, Vector3 Focus, float Time)? _easing;

    public PlaygroundTable(RupeeMesh mesh, ThreadDispatcher threads) : base(mesh, threads)
    {
        var wood = PlaygroundPalette.Linear(PlaygroundPalette.FrontBottom);
        var side = PlaygroundPalette.Linear(PlaygroundPalette.SideTop);
        var top = PlaygroundPalette.Linear(PlaygroundPalette.FrontTop);
        var iron = PlaygroundPalette.Linear(PlaygroundPalette.IronLight);
        void Solid(Vector3 centre, Vector3 size, Quaternion turn, Vector3? colour)
        {
            var handle = Physics.Box(centre, size, turn);
            if (colour is null)
                return;
            _trayParts.Add((centre, size, turn));
            _trayHandles.Add(handle);
            if (colour is { } c)
                _scenery.Add(new Placed(Matrix4x4.CreateScale(size) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(centre), new Vector4(c, 1)));
        }
        var outer = HalfWidth + RimThick;
        Solid(new Vector3(0, -0.1f, 0), new Vector3(outer * 2, 0.2f, (HalfDepth + RimThick) * 2), Quaternion.Identity, wood);
        Solid(new Vector3(-HalfWidth - RimThick / 2, Rim / 2, 0), new Vector3(RimThick, Rim, HalfDepth * 2), Quaternion.Identity, side);
        Solid(new Vector3(0, Rim / 2, HalfDepth + RimThick / 2), new Vector3(outer * 2, Rim, RimThick), Quaternion.Identity, top);
        Solid(new Vector3(0, Rim / 2, -HalfDepth - RimThick / 2), new Vector3(outer * 2, Rim, RimThick), Quaternion.Identity, side);
        var piece = HalfDepth + RimThick - Opening;
        var post = HalfDepth - Opening;
        foreach (var sign in new[] { -1f, 1f })
            Solid(new Vector3(HalfWidth + RimThick / 2, Rim / 2, sign * (Opening + post / 2)), new Vector3(RimThick, Rim, post), Quaternion.Identity, side);
        foreach (var sign in new[] { -1f, 1f })
            _scenery.Add(new Placed(Matrix4x4.CreateScale(new Vector3(outer * 2 + 0.02f, 0.035f, 0.035f)) * Matrix4x4.CreateTranslation(0, Rim + 0.005f, sign * (HalfDepth + RimThick / 2)), new Vector4(iron, 1)));

        var length = MathF.Sqrt((ChuteEnd - HalfWidth) * (ChuteEnd - HalfWidth) + ChuteRise * ChuteRise);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, ChuteAngle);
        var normal = Vector3.Transform(Vector3.UnitY, turn);
        var along = Vector3.Transform(Vector3.UnitX, turn);
        var middle = new Vector3((HalfWidth + ChuteEnd) / 2, ChuteRise / 2, 0);
        Solid(middle - normal * 0.03f + along * 0.05f, new Vector3(length + 0.1f, 0.06f, Opening * 2), turn, top);
        foreach (var sign in new[] { -1f, 1f })
            Solid(middle + normal * (ChuteSide / 2) + new Vector3(0, 0, sign * (Opening + 0.03f)), new Vector3(length + 0.1f, ChuteSide, 0.06f), turn, side);
        Solid(new Vector3(ChuteEnd + 0.08f, ChuteRise / 2 + 0.1f, 0), new Vector3(0.1f, ChuteRise + 0.2f, Opening * 2 + 0.12f), Quaternion.Identity, side);

        var front = HalfDepth + RimThick + 0.2f;
        var back = LaneFar + 1.2f;
        var span = front + back;
        var hall = (front - back) / 2;
        Solid(new Vector3(-outer - 0.05f, Enclosure / 2, hall), new Vector3(0.1f, Enclosure, span), Quaternion.Identity, null);
        Solid(new Vector3(ChuteEnd + 0.2f, Enclosure / 2, hall), new Vector3(0.1f, Enclosure, span), Quaternion.Identity, null);
        Solid(new Vector3(0.5f, Enclosure / 2, HalfDepth + RimThick + 0.05f), new Vector3(8, Enclosure, 0.1f), Quaternion.Identity, null);
        Solid(new Vector3(0.5f, Enclosure / 2, -back), new Vector3(8, Enclosure, 0.1f), Quaternion.Identity, null);
        Solid(new Vector3(0.5f, Enclosure, hall), new Vector3(8, 0.1f, span), Quaternion.Identity, null);
        foreach (var sign in new[] { -1f, 1f })
            Solid(new Vector3((HalfWidth + ChuteEnd) / 2 + 0.05f, Enclosure / 2, sign * (Opening + 0.08f + piece / 2)), new Vector3(ChuteEnd - HalfWidth + 0.1f, Enclosure, piece), Quaternion.Identity, null);

        _handShape = Physics.Shape(new Capsule(HandRadius, HandLength));
        CloseBack();

        _casketShapes = new (TypedIndex, Vector3, Vector3)[Caskets.Length][];
        _casketBodies = new BodyHandle[Caskets.Length][];
        for (var i = 0; i < Caskets.Length; i++)
        {
            var (_, hx, hz, _, _, _, _) = Caskets[i];
            var parts = new (Vector3 Offset, Vector3 Size)[]
            {
                (new Vector3(0, -Deep + Wall / 2, 0), new Vector3(hx * 2, Wall, hz * 2)),
                (new Vector3(0, -Deep / 2, hz - Wall / 2), new Vector3(hx * 2, Deep, Wall)),
                (new Vector3(0, -Deep / 2, -hz + Wall / 2), new Vector3(hx * 2, Deep, Wall)),
                (new Vector3(hx - Wall / 2, -Deep / 2, 0), new Vector3(Wall, Deep, hz * 2 - Wall * 2)),
                (new Vector3(-hx + Wall / 2, -Deep / 2, 0), new Vector3(Wall, Deep, hz * 2 - Wall * 2))
            };
            _casketShapes[i] = parts.Select(part => (Physics.Shape(new Box(part.Size.X, part.Size.Y, part.Size.Z)), part.Offset, part.Size)).ToArray();
            _casketBodies[i] = Array.Empty<BodyHandle>();
        }
    }

    void CloseBack() => _backWall ??= Physics.Box(new Vector3(0.5f, Enclosure / 2, -BackWall), new Vector3(8, Enclosure, 0.1f), Quaternion.Identity);

    void OpenBack()
    {
        if (_backWall is { } wall)
            Physics.Remove(wall);
        _backWall = null;
    }

    public bool Playing => _round != Round.Idle || _digging || _raiding;

    public float? Left => _raiding ? Math.Max(0, RaidTime - _raidTime) : _digging
        ? _linger is null ? Math.Max(0, DigTime - _digTime) : null
        : _round switch
        {
            Round.Rising => RoundTime,
            Round.Running => Math.Max(0, RoundTime - _roundTime),
            _ => null
        };

    public event Action? Ended;

    public bool Start()
    {
        if (Playing)
            return false;
        OpenBack();
        _sway = 0;
        for (var i = 0; i < Caskets.Length; i++)
        {
            var centre = CasketCentre(i, _sway, -Below);
            _casketBodies[i] = _casketShapes[i].Select(part => Physics.Simulation.Bodies.Add(BodyDescription.CreateKinematic(
                new RigidPose(centre + part.Offset), new CollidableDescription(part.Shape, PlaygroundPhysics.Margin), new BodyActivityDescription(-1)))).ToArray();
        }
        Next(Round.Rising);
        return true;
    }

    void Next(Round round)
    {
        _round = round;
        _roundTime = 0;
    }

    static float Smooth(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    float Rise(float time) => _round switch
    {
        Round.Rising => -Below * (1 - Smooth(time / RiseTime)),
        Round.Sinking => -Below * Smooth(time / RiseTime),
        _ => 0
    };

    static Vector3 CasketCentre(int i, float sway, float lift)
    {
        var (_, _, _, lane, swing, period, phase) = Caskets[i];
        return new Vector3(swing * MathF.Sin(MathF.Tau * sway / period + phase), lift, -lane);
    }

    bool Raised(int i) => _casketBodies[i].Length > 0;

    Vector3 CasketAt(int i) => Physics.Pose(_casketBodies[i][0]).Position - _casketShapes[i][0].Offset;

    void Sway()
    {
        if (_round is Round.Idle or Round.Closing)
            return;
        _roundTime += PlaygroundPhysics.Step;
        _sway += PlaygroundPhysics.Step;
        switch (_round)
        {
            case Round.Rising when _roundTime >= RiseTime:
                Next(Round.Running);
                break;
            case Round.Running when _roundTime >= RoundTime:
                Next(Round.Sinking);
                Ended?.Invoke();
                break;
            case Round.Sinking when _roundTime >= RiseTime:
                Lower();
                Next(Round.Closing);
                return;
        }
        var lift = Rise(_roundTime + PlaygroundPhysics.Step);
        for (var i = 0; i < Caskets.Length; i++)
        {
            var centre = CasketCentre(i, _sway + PlaygroundPhysics.Step, lift);
            for (var p = 0; p < _casketBodies[i].Length; p++)
            {
                var body = Physics.Simulation.Bodies[_casketBodies[i][p]];
                body.Velocity.Linear = (centre + _casketShapes[i][p].Offset - body.Pose.Position) / PlaygroundPhysics.Step;
                body.Velocity.Angular = Vector3.Zero;
                body.Awake = true;
            }
        }
    }

    void Lower()
    {
        for (var i = 0; i < Caskets.Length; i++)
        {
            foreach (var handle in _casketBodies[i])
                Physics.Remove(handle);
            _casketBodies[i] = Array.Empty<BodyHandle>();
        }
    }

    public IEnumerable<Placed> Moving()
    {
        var colours = new[]
        {
            PlaygroundPalette.Linear(PlaygroundPalette.SideTop), PlaygroundPalette.Linear(PlaygroundPalette.FrontTop), PlaygroundPalette.Linear(Kit.Gold)
        };
        var floor = new Vector4(PlaygroundPalette.Linear(PlaygroundPalette.SideBottom), 1);
        for (var i = 0; i < Caskets.Length; i++)
            for (var p = 0; p < _casketBodies[i].Length; p++)
                yield return new Placed(Matrix4x4.CreateScale(_casketShapes[i][p].Size) * Matrix4x4.CreateTranslation(Physics.Pose(_casketBodies[i][p]).Position),
                    p == 0 ? floor : new Vector4(colours[i], 1));
        foreach (var arm in Arms())
            yield return arm;
    }

    protected override float Floor => 0;

    public override Vector3 FloorPoint(Vector3 at)
    {
        if (_digging)
        {
            if (MathF.Abs(at.X - BinX) < BinHalfX && MathF.Abs(at.Z - BinZ) < BinHalfZ)
                return new Vector3(at.X, 0, at.Z);
            var flat = new Vector2(at.X, at.Z);
            var len = flat.Length();
            if (len > DrumRadius - 0.05f)
                flat = flat / len * (DrumRadius - 0.05f);
            return new Vector3(flat.X, DrumFloor, flat.Y);
        }
        var x = Math.Clamp(at.X, -HalfWidth + 0.1f, ChuteEnd - 0.1f);
        var z = Math.Clamp(at.Z, -HalfDepth + 0.1f, HalfDepth - 0.1f);
        if (x > HalfWidth)
            z = Math.Clamp(z, -Opening + 0.05f, Opening - 0.05f);
        var ground = Surface(new Vector3(x, 0, z));
        return new Vector3(x, float.IsNaN(ground) ? 0 : ground, z);
    }

    public IReadOnlyList<Placed> Scenery => _digging ? _drumScenery : _scenery;

    public int Waiting => _pour.Count + _chute.Count + _returning.Count + (_foundKind is null ? 0 : 1) + LootCount;

    public long WaitingValue => _pour.Sum(p => (long)PlaygroundRupees.Values[p.Kind]) + _chute.Sum(k => (long)PlaygroundRupees.Values[k]) + _returning.Sum(r => (long)PlaygroundRupees.Values[r.Kind])
        + (_foundKind is { } found ? PlaygroundRupees.Values[found] : 0) + LootValue;

    public event Action<int, int, Vector3>? Landed;

    public event Action<int>? Missed;

    public IEnumerable<(Vector3 Label, int Times)> Targets
    {
        get
        {
            for (var i = 0; i < Caskets.Length; i++)
                if (Raised(i))
                    yield return (CasketAt(i) + new Vector3(0, 0.3f, 0), Caskets[i].Times);
        }
    }

    int? Inside(Vector3 at)
    {
        for (var i = 0; i < Caskets.Length; i++)
        {
            if (!Raised(i))
                continue;
            var (times, hx, hz, _, _, _, _) = Caskets[i];
            var local = at - CasketAt(i);
            if (MathF.Abs(local.X) < hx - Wall && MathF.Abs(local.Z) < hz - Wall && local.Y > -Deep - 0.05f && local.Y < 0.05f)
                return times;
        }
        return null;
    }

    void Judge(float seconds)
    {
        foreach (var (handle, kind, position, speed) in Bodies().ToList())
        {
            if (handle == Carried)
            {
                _resting.Remove(handle);
                continue;
            }
            if (!Playing && Physics.Loose == handle && Physics.Simulation.Bodies[handle].Velocity.Linear.Y < 0 && position.Y > 0.35f && position.Y < 0.9f
                && MathF.Abs(position.X) < HalfWidth - 0.25f && MathF.Abs(position.Z) < HalfDepth - 0.25f)
                Physics.Loose = null;
            if (position.Y < Gone)
            {
                _resting.Remove(handle);
                if (!Playing)
                {
                    if (Physics.Simulation.Bodies[handle].Velocity.Linear.Y < 0)
                        Bounce(handle, position);
                    continue;
                }
                Remove(handle);
                Missed?.Invoke(kind);
                if (handle == _odd)
                    Lose();
                continue;
            }
            if (Inside(position) is not { } times)
            {
                _resting.Remove(handle);
                continue;
            }
            var rest = _resting.GetValueOrDefault(handle) + seconds;
            if (rest < Caught)
            {
                _resting[handle] = rest;
                continue;
            }
            _resting.Remove(handle);
            Remove(handle);
            Landed?.Invoke(kind, times, position);
        }
        if (_round == Round.Closing && Bodies().All(b => b.Position.Z > -BackWall))
        {
            CloseBack();
            Next(Round.Idle);
        }
        foreach (var wallet in _wallets)
            if (wallet.Handle != Carried && Physics.Pose(wallet.Handle).Position.Z < -(HalfDepth + RimThick + 0.05f))
            {
                var body = Physics.Simulation.Bodies[wallet.Handle];
                body.Pose = new RigidPose(FreeSpot(), Quaternion.Identity);
                body.Velocity = default;
                body.Awake = true;
                Physics.Simulation.Bodies.UpdateBounds(wallet.Handle);
            }
    }

    void Bounce(BodyHandle handle, Vector3 position)
    {
        var landing = new Vector3(
            Math.Clamp(position.X, -HalfWidth + 0.45f, HalfWidth - 0.45f),
            0.55f,
            Math.Clamp(position.Z, -HalfDepth + 0.45f, HalfDepth - 0.45f));
        var distance = Vector2.Distance(new Vector2(position.X, position.Z), new Vector2(landing.X, landing.Z));
        var time = Math.Clamp(0.6f + distance * 0.16f, 0.75f, 2f);
        const float drag = 1.8f;
        const float terminal = 5.4f;
        var span = (1 - MathF.Exp(-drag * time)) / drag;
        var velocity = new Vector3(
            (landing.X - position.X) / span,
            (landing.Y - position.Y + terminal * time) / span - terminal,
            (landing.Z - position.Z) / span);
        var flat = new Vector2(velocity.X, velocity.Z).Length();
        if (flat > 10)
        {
            var scale = 10 / flat;
            velocity.X *= scale;
            velocity.Z *= scale;
        }
        velocity.Y = Math.Clamp(velocity.Y, 3f, 12f);
        var body = Physics.Simulation.Bodies[handle];
        body.Velocity.Linear = velocity;
        body.Velocity.Angular *= 0.5f;
        body.Awake = true;
        if (Physics.Loose is null)
            Physics.Loose = handle;
    }

    public void Return(int kind, int copies, Vector3 from)
    {
        for (var i = 0; i < copies; i++)
        {
            var to = new Vector3(((float)_random.NextDouble() * 2 - 1) * (HalfWidth - 0.4f), 0.45f, -0.9f + (float)_random.NextDouble() * 1.4f);
            _returning.Add((kind, from, to, Turned(), -i * ReturnGap));
        }
    }

    void Bring(float seconds)
    {
        for (var i = _returning.Count - 1; i >= 0; i--)
        {
            var r = _returning[i];
            r.Time += seconds;
            if (r.Time >= ReturnTime)
            {
                _returning.RemoveAt(i);
                Add(r.Kind, r.To, r.Turn, new Vector3(0, -1, 0));
            }
            else
                _returning[i] = r;
        }
    }

    public IReadOnlyList<TableWallet> Wallets => _wallets;

    public (long Value, int Count) InWallets =>
        (_wallets.Sum(w => w.Value) + _flying.Sum(f => (long)PlaygroundRupees.Values[f.Kind]), _wallets.Sum(w => w.Counts.Sum()) + _flying.Count);

    public override void SetWallet(int look, BfresModel model)
    {
        base.SetWallet(look, model);
        foreach (var wallet in _wallets)
            Reshape(wallet);
    }

    public Matrix4x4 WalletPlacement(TableWallet wallet)
    {
        var pose = Physics.Pose(wallet.Handle);
        return WalletPlacement(wallet.Look, pose.Position, pose.Orientation);
    }

    public Vector3 WalletTop(TableWallet wallet)
    {
        var top = new Vector3(0, ShapeOf(wallet.Look).Top / WalletScale, 0);
        return Vector3.Transform(top, WalletPlacement(wallet));
    }

    void Reshape(TableWallet wallet)
    {
        var look = LookOf(wallet.Value);
        if (look == wallet.Look || !Physics.Simulation.Bodies.BodyExists(wallet.Handle))
            return;
        var from = ShapeOf(wallet.Look);
        var to = ShapeOf(look);
        var body = Physics.Simulation.Bodies[wallet.Handle];
        body.Pose.Position += Vector3.Transform(to.Centre - from.Centre, body.Pose.Orientation);
        Physics.Simulation.Bodies.SetShape(wallet.Handle, to.Shape);
        body.LocalInertia = to.Inertia;
        body.Awake = true;
        Physics.Simulation.Bodies.UpdateBounds(wallet.Handle);
        wallet.Look = look;
    }

    public TableWallet? WalletOf(BodyHandle handle) => _wallets.FirstOrDefault(w => w.Handle == handle);

    public TableWallet? Unfilled => _wallets.FirstOrDefault(w => w.Empty && w.Handle != Carried);

    public TableWallet PutWallet(int[] counts, Vector3 position, Vector3 velocity)
    {
        var look = LookOf(PlaygroundRupees.Value(counts));
        var wallet = new TableWallet(WalletBody(look, position, velocity), counts) { Look = look };
        _wallets.Add(wallet);
        return wallet;
    }

    public void ChuteWallet(int[] counts)
    {
        var down = Vector3.Normalize(new Vector3(-(ChuteEnd - HalfWidth), -ChuteRise, 0));
        PutWallet(counts, new Vector3(ChuteEnd - 0.35f, ChuteRise + 0.45f, 0), down * 2.2f);
    }

    public int[] TakeWallet(TableWallet wallet)
    {
        if (Carried == wallet.Handle)
            Release(false);
        _wallets.Remove(wallet);
        _flying.RemoveAll(f => f.To == wallet);
        Physics.Remove(wallet.Handle);
        return wallet.Counts;
    }

    public int Fill(TableWallet wallet, long target)
    {
        var mouth = WalletTop(wallet);
        var chosen = new List<(BodyHandle Handle, int Kind)>();
        var left = target;
        foreach (var (handle, kind, position, _) in Bodies()
            .Where(b => b.Handle != Carried)
            .OrderByDescending(b => b.Kind)
            .ThenBy(b => Vector3.DistanceSquared(b.Position, mouth))
            .ToList())
        {
            var value = PlaygroundRupees.Values[kind];
            if (value > left)
                break;
            left -= value;
            chosen.Add((handle, kind));
        }
        var gap = chosen.Count == 0 ? 0 : Math.Min(FlightGap, FlightSpread / chosen.Count);
        for (var i = 0; i < chosen.Count; i++)
        {
            var pose = Physics.Pose(chosen[i].Handle);
            Remove(chosen[i].Handle);
            _flying.Add((chosen[i].Kind, pose.Position, pose.Orientation, wallet, -i * gap));
        }
        wallet.Incoming += chosen.Count;
        return chosen.Count;
    }

    TableWallet? WalletUnder(BodyHandle held)
    {
        var at = Physics.Pose(held).Position;
        TableWallet? best = null;
        var nearest = float.MaxValue;
        foreach (var wallet in _wallets)
        {
            if (wallet.Handle == held || !Physics.Simulation.Bodies.BodyExists(wallet.Handle))
                continue;
            var distance = Distance(at, WalletTop(wallet));
            if (distance < MathF.Max(0.25f, ShapeOf(wallet.Look).Reach) && distance < nearest)
            {
                best = wallet;
                nearest = distance;
            }
        }
        return best;
    }

    void Fly(float seconds)
    {
        for (var i = _flying.Count - 1; i >= 0; i--)
        {
            var f = _flying[i];
            f.Time += seconds;
            if (f.Time >= Flight)
            {
                f.To.Counts[f.Kind]++;
                f.To.Incoming--;
                _flying.RemoveAt(i);
                Reshape(f.To);
            }
            else
                _flying[i] = f;
        }
        if (HasWallets && !Playing && !_wallets.Any(w => w.Empty) && _wallets.Count < MostWallets && _wallets.All(w => w.Incoming == 0))
            PutWallet(new int[PlaygroundRupees.Values.Length], FreeSpot(), Vector3.Zero);
    }

    Vector3 FreeSpot()
    {
        for (var step = 0; step < 8; step++)
        {
            var spot = WalletHome + new Vector3(step % 4 * 0.6f, 0, -(step / 4) * 0.6f);
            if (_wallets.All(w => Distance(Physics.Pose(w.Handle).Position, spot) > 0.5f))
                return spot;
        }
        return WalletHome + new Vector3(0, 0.8f, 0);
    }

    static float Distance(Vector3 a, Vector3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    protected override bool Pickable(BodyHandle handle) =>
        (base.Pickable(handle) || WalletOf(handle) is not null || CuccoPickable(handle)) && Physics.Pose(handle).Position.Z > -(HalfDepth + RimThick);

    protected override void GatherMore(Func<Vector3, float> surface)
    {
        foreach (var wallet in _wallets)
            Shadow(Physics.Pose(wallet.Handle).Position, surface, WalletShadow(wallet.Look));
        GatherCuccos(surface);
        foreach (var (kind, from, to, turn, time) in _returning)
        {
            if (time < 0)
                continue;
            var t = Math.Clamp(time / ReturnTime, 0, 1);
            var at = Vector3.Lerp(from, to, t) + new Vector3(0, MathF.Sin(t * MathF.PI) * 0.9f, 0);
            var spin = Quaternion.CreateFromAxisAngle(Vector3.UnitY, t * MathF.Tau) * turn;
            Instance(Matrix4x4.CreateTranslation(-Physics.HullCentre) * Matrix4x4.CreateScale(0.5f + 0.5f * Math.Min(1, t * 3)) * Matrix4x4.CreateFromQuaternion(spin) * Matrix4x4.CreateTranslation(at), kind);
            Shadow(at, surface, 1);
        }
        foreach (var (kind, from, turn, to, time) in _flying)
        {
            var t = Math.Clamp(time / Flight, 0, 1);
            var mouth = WalletTop(to);
            var at = Vector3.Lerp(from, mouth, t) + new Vector3(0, MathF.Sin(t * MathF.PI) * 0.35f, 0);
            var scale = time < 0 ? 1 : 1 - 0.7f * t * t;
            Instance(Matrix4x4.CreateTranslation(-Physics.HullCentre) * Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(at), kind);
        }
    }

    public void Pour(int[] counts)
    {
        var order = PlaygroundRupees.Shuffled(counts, _random);
        for (var i = 0; i < order.Count; i++)
        {
            var angle = (float)(_random.NextDouble() * Math.PI * 2);
            var radius = 0.9f * MathF.Sqrt((float)_random.NextDouble());
            var height = 0.7f + i % 6 * 0.12f;
            _pour.Enqueue((order[i], new Vector3(radius * MathF.Cos(angle), height, radius * MathF.Sin(angle) * 0.8f), new Vector3(0, -1, 0)));
        }
    }

    public void Chute(int kind) => _chute.Enqueue(kind);

    public void Chute(int[] counts)
    {
        foreach (var kind in PlaygroundRupees.Shuffled(counts, _random))
            _chute.Enqueue(kind);
    }

    public void Fresh()
    {
        if (_digging)
            EndDrum(false);
        Clear();
        _pour.Clear();
        _chute.Clear();
        EndSweep();
        foreach (var wallet in _wallets)
            Physics.Remove(wallet.Handle);
        _wallets.Clear();
        _flying.Clear();
        _returning.Clear();
        _resting.Clear();
        _raiding = false;
        ClearCuccos();
        Lower();
        CloseBack();
        Next(Round.Idle);
    }

    public void Feed(float seconds)
    {
        Fly(seconds);
        Judge(seconds);
        Bring(seconds);
        Dig(seconds);
        TendCuccos(seconds);
        _pourClock += seconds;
        while (_pour.Count > 0 && _pourClock >= PourEvery)
        {
            _pourClock -= PourEvery;
            var (kind, position, velocity) = _pour.Dequeue();
            Add(kind, position, Turned(), velocity);
        }
        if (_pour.Count == 0)
            _pourClock = 0;
        _chuteClock += seconds;
        while (!_digging && _chute.Count > 0 && _chuteClock >= ChuteEvery)
        {
            _chuteClock -= ChuteEvery;
            var kind = _chute.Dequeue();
            var z = ((float)_random.NextDouble() - 0.5f) * Opening;
            var top = new Vector3(ChuteEnd - 0.2f, ChuteRise + 0.25f, z);
            var down = Vector3.Normalize(new Vector3(-(ChuteEnd - HalfWidth), -ChuteRise, 0));
            Add(kind, top, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)_random.NextDouble()), down * 2.2f);
        }
        if (_chute.Count == 0)
            _chuteClock = Math.Min(_chuteClock, ChuteEvery);
    }

    Quaternion Turned() => Quaternion.Normalize(new Quaternion((float)_random.NextDouble() - 0.5f, (float)_random.NextDouble() - 0.5f, (float)_random.NextDouble() - 0.5f, (float)_random.NextDouble() - 0.5f));

    public static Vector3 Clamp(Vector3 point) => new(
        Math.Clamp(point.X, -HalfWidth + 0.15f, HalfWidth - 0.15f), point.Y, Math.Clamp(point.Z, -HalfDepth + 0.15f, HalfDepth - 0.15f));

    public Vector3? CarryPoint(StageCamera camera, Point point) => camera.OnPlane(point, Carry) is { } p ? Clamp(p) : null;

    public Vector3? Reaching(StageCamera camera, Point point) =>
        camera.OnPlane(point, Carry) is { } p ? new Vector3(Math.Clamp(p.X, -Reach, Reach), p.Y, Math.Clamp(p.Z, -Reach, Reach)) : null;

    public void Follow(StageCamera camera, Point point)
    {
        if (Carried is not { } held || Reaching(camera, point) is not { } aim)
            return;
        var inside = Clamp(aim);
        if (_round is Round.Rising or Round.Running && Kinds.ContainsKey(held) && aim.Z < inside.Z - 1e-4f && MathF.Abs(inside.X - aim.X) < 1e-4f)
        {
            if (Physics.Loose == held && Back(held))
                Physics.Loose = null;
            if (Physics.Simulation.Bodies[held].Velocity.Linear.Z < -ThrowFrom)
            {
                Release(true);
                var thrown = Physics.Simulation.Bodies[held];
                var flat = new Vector2(thrown.Velocity.Linear.X, thrown.Velocity.Linear.Z).Length();
                thrown.Velocity.Linear.Y += flat * Lift;
                return;
            }
            Move(inside);
            return;
        }
        if (MathF.Abs(inside.X - aim.X) + MathF.Abs(inside.Z - aim.Z) > 1e-4f)
        {
            Physics.Loose = held;
            Move(aim);
            return;
        }
        if (Physics.Loose == held && Back(held))
            Physics.Loose = null;
        Move(inside);
    }

    bool Back(BodyHandle held)
    {
        var at = Physics.Pose(held).Position;
        return MathF.Abs(at.X) <= HalfWidth + RimThick && MathF.Abs(at.Z) <= HalfDepth + RimThick;
    }

    public void Let()
    {
        if (Carried is { } held && Kinds.TryGetValue(held, out var kind) && !_digging && WalletUnder(held) is { } wallet)
        {
            var pose = Physics.Pose(held);
            Remove(held);
            _flying.Add((kind, pose.Position, pose.Orientation, wallet, 0));
            wallet.Incoming++;
            return;
        }
        if (Carried is { } loose && Physics.Loose == loose)
        {
            if (CuccoOf(loose) is { } cucco)
            {
                ShooOut(cucco);
                return;
            }
            if (Kinds.ContainsKey(loose))
            {
                Release(true);
                return;
            }
            Land(loose, Clamp(Physics.Pose(loose).Position) with { Y = Carry });
            Release(false);
            return;
        }
        Release(true);
    }

    void Land(BodyHandle held, Vector3 inside)
    {
        Physics.Loose = null;
        var body = Physics.Simulation.Bodies[held];
        var at = body.Pose.Position;
        if (MathF.Abs(at.X) <= HalfWidth && MathF.Abs(at.Z) <= HalfDepth)
            return;
        body.Pose.Position = inside;
        body.Velocity.Linear = Vector3.Zero;
        body.Awake = true;
        Physics.Simulation.Bodies.UpdateBounds(held);
    }

    public void Sweep(Vector3 point)
    {
        var target = new Vector3(Math.Clamp(point.X, -HalfWidth + 0.1f, HalfWidth - 0.1f), HandRadius, Math.Clamp(point.Z, -HalfDepth + 0.35f, HalfDepth - 0.35f));
        if (_digging)
        {
            var flat = new Vector2(point.X, point.Z);
            var most = DrumRadius - HandLength / 2 - HandRadius - 0.05f;
            if (flat.Length() > most)
                flat = Vector2.Normalize(flat) * most;
            target = new Vector3(flat.X, DrumFloor + HandRadius, flat.Y);
        }
        _handTarget = target;
        if (_hand is null)
        {
            var pose = new RigidPose(target, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2));
            _hand = Physics.Simulation.Bodies.Add(BodyDescription.CreateKinematic(pose, new CollidableDescription(_handShape, PlaygroundPhysics.Margin), new BodyActivityDescription(-1)));
        }
    }

    public void EndSweep()
    {
        if (_hand is { } hand)
            Physics.Remove(hand);
        _hand = null;
    }

    protected override void Stepping()
    {
        Sway();
        Spin();
        DriveCuccos();
        if (_hand is not { } hand || !Physics.Simulation.Bodies.BodyExists(hand))
            return;
        var body = Physics.Simulation.Bodies[hand];
        var gap = _handTarget - body.Pose.Position;
        var velocity = gap / PlaygroundPhysics.Step;
        var limit = HandSpeed * Strength;
        if (velocity.Length() > limit)
            velocity = Vector3.Normalize(velocity) * limit;
        body.Velocity.Linear = velocity;
        body.Velocity.Angular = Vector3.Zero;
        body.Awake = true;
    }

    public float Surface(Vector3 at)
    {
        if (_digging)
            return new Vector2(at.X, at.Z).Length() < DrumRadius ? DrumFloor
                : MathF.Abs(at.X - BinX) < BinHalfX && MathF.Abs(at.Z - BinZ) < BinHalfZ ? 0 : float.NaN;
        if (at.X > HalfWidth && at.X < ChuteEnd && MathF.Abs(at.Z) < Opening)
            return Math.Min(ChuteRise, (at.X - HalfWidth) * MathF.Tan(ChuteAngle));
        for (var i = 0; i < Caskets.Length; i++)
            if (Raised(i) && CasketAt(i) is var c && MathF.Abs(at.X - c.X) < Caskets[i].HalfX && MathF.Abs(at.Z - c.Z) < Caskets[i].HalfZ)
                return c.Y - Deep + Wall;
        if (MathF.Abs(at.X) > HalfWidth + RimThick || MathF.Abs(at.Z) > HalfDepth + RimThick)
            return float.NaN;
        return 0;
    }

    public void Orbit(float yaw, float pitch)
    {
        _easing = null;
        _yaw += yaw;
        _pitch = Math.Clamp(_pitch + pitch, 15, 80);
    }

    public void Zoom(float factor)
    {
        _easing = null;
        _distance = Math.Clamp(_distance * factor, 1.5f, 8f);
    }

    public void Pan(StageCamera camera, Point from, Point to)
    {
        _easing = null;
        if (camera.OnPlane(from, 0) is { } a && camera.OnPlane(to, 0) is { } b)
        {
            var focus = _focus - (b - a);
            _focus = new Vector3(Math.Clamp(focus.X, -HalfWidth, HalfWidth), 0, Math.Clamp(focus.Z, -LaneFar, HalfDepth));
        }
    }

    public void Reset() => _easing = (_yaw, _pitch, _distance, _focus, 0);

    void Home(float pitch, float distance, Vector3 focus)
    {
        _homePitch = pitch;
        _homeDistance = distance;
        _homeFocus = focus;
        Reset();
    }

    public void Settle(float seconds)
    {
        if (_easing is not { } e)
            return;
        var time = e.Time + seconds;
        var t = Math.Clamp(time / Ease, 0, 1);
        t = t * t * (3 - 2 * t);
        var yaw = e.Yaw % 360;
        if (yaw > 180)
            yaw -= 360;
        if (yaw < -180)
            yaw += 360;
        _yaw = yaw * (1 - t);
        _pitch = e.Pitch + (_homePitch - e.Pitch) * t;
        _distance = e.Distance + (_homeDistance - e.Distance) * t;
        _focus = Vector3.Lerp(e.Focus, _homeFocus, t);
        _easing = t >= 1 ? null : e with { Time = time };
    }

    public StageCamera Camera(Rectangle area)
    {
        var yaw = _yaw * MathF.PI / 180;
        var pitch = _pitch * MathF.PI / 180;
        var eye = _focus + _distance * new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
        var view = Matrix4x4.CreateLookAt(eye, _focus, Vector3.UnitY);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(Fov * MathF.PI / 180, Math.Max(0.1f, area.Width / (float)Math.Max(1, area.Height)), 0.05f, 60);
        return new StageCamera(view, projection, eye, area);
    }

    public override void Dispose()
    {
        EndSweep();
        base.Dispose();
    }
}
