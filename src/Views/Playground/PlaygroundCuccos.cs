using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;

namespace OcarinaNotes;

public enum CuccoMove
{
    Waiting,
    Held,
    Flying,
    Landing,
    Knocked,
    Seeking,
    Pecking,
    Fleeing,
    Leaving,
    Swooping
}

public sealed class TableCucco
{
    public TableCucco(BodyHandle handle, CuccoAnimator animator, float heading)
    {
        Handle = handle;
        Animator = animator;
        Heading = heading;
    }

    public BodyHandle Handle { get; }
    public CuccoAnimator Animator { get; }
    public float Heading { get; set; }
    public CuccoMove Move { get; set; } = CuccoMove.Flying;
    public Vector2 Goal { get; set; }
    public Vector2 Away { get; set; }
    public bool Running { get; set; }
    public BodyHandle? Target { get; set; }
    public int? Loot { get; set; }
    public float Clock { get; set; }
    public float Noise { get; set; }
}

public sealed partial class PlaygroundTable
{
    const float CuccoTall = 2.1f;
    const float CuccoMass = 2f;
    const float CuccoGlide = 0.9f;
    const float CuccoGround = 0.22f;
    const float CuccoPerch = 0.4f;
    const float CuccoArrive = 0.12f;
    const float CuccoMargin = 0.35f;
    const float CuccoStraight = 0.35f;
    const float CuccoHitSpeed = 0.5f;
    const float CuccoRough = 2.5f;
    const float CuccoScared = 3f;
    const float CuccoLeave = 1.4f;
    const string CuccoSound = "SE_Animal_Cucco_";
    const string FlockSound = "SE_Animal_FlockCucco_";

    readonly List<TableCucco> _cuccos = new();
    CuccoRig? _rig;
    TypedIndex _cuccoShape;
    float _cuccoScale = 1;
    float _cuccoFeet;
    float _cuccoRadius;

    public event Action<string, float>? CuccoCalled;

    public static IEnumerable<string> CuccoSounds =>
        Enumerable.Range(1, 6).Select(i => $"{CuccoSound}Cry{i:00}")
            .Concat(Enumerable.Range(1, 2).Select(i => $"{CuccoSound}CryLifted{i:00}"))
            .Concat(Enumerable.Range(1, 5).Select(i => $"{CuccoSound}Flap{i:00}"))
            .Concat(Enumerable.Range(1, 5).Select(i => $"{CuccoSound}FlapLifted{i:00}"))
            .Concat(Enumerable.Range(1, 3).Select(i => $"{CuccoSound}FlapRun{i:00}"))
            .Concat(Enumerable.Range(1, 2).Select(i => $"{CuccoSound}FlapStrong{i:00}"))
            .Concat(Enumerable.Range(1, 4).Select(i => $"{FlockSound}Shoot{i:00}"))
            .Append(CuccoSound + "CryDamage")
            .Append(CuccoSound + "CryShout")
            .Append(CuccoSound + "CrySuper");

    public IReadOnlyList<TableCucco> Cuccos => _cuccos;

    public void SetCuccos(CuccoRig rig, float rupeeHeight)
    {
        ClearCuccos();
        _rig = rig;
        _cuccoScale = CuccoTall * rupeeHeight / Math.Max(0.01f, rig.Height);
        var tall = rig.Height * _cuccoScale;
        _cuccoRadius = Math.Clamp(rig.Reach * _cuccoScale * 0.5f, 0.05f, tall * 0.35f);
        var length = Math.Max(0.01f, tall * 0.8f - 2 * _cuccoRadius);
        _cuccoFeet = length / 2 + _cuccoRadius;
        _cuccoShape = Physics.Shape(new Capsule(_cuccoRadius, length));
    }

    public TableCucco? CuccoOf(BodyHandle handle) => _cuccos.FirstOrDefault(c => c.Handle == handle);

    bool CuccoPickable(BodyHandle handle) => CuccoOf(handle) is { Move: not (CuccoMove.Leaving or CuccoMove.Swooping) };

    public Matrix4x4 CuccoPlacement(TableCucco cucco) =>
        Matrix4x4.CreateScale(_cuccoScale) * Matrix4x4.CreateRotationY(cucco.Heading) * Matrix4x4.CreateTranslation(Physics.Pose(cucco.Handle).Position - new Vector3(0, _cuccoFeet, 0));

    int LootCount => _cuccos.Count(c => c.Loot is not null);

    long LootValue => _cuccos.Sum(c => c.Loot is { } kind ? (long)PlaygroundRupees.Values[kind] : 0);

    void ClearCuccos()
    {
        foreach (var cucco in _cuccos)
        {
            if (Carried == cucco.Handle)
                Release(false);
            Physics.Remove(cucco.Handle);
        }
        _cuccos.Clear();
    }

    float Between(float from, float to) => from + (float)_random.NextDouble() * (to - from);

    Vector2 CuccoSpot() => new(Between(-HalfWidth + CuccoMargin, HalfWidth - CuccoMargin), Between(-HalfDepth + CuccoMargin, HalfDepth - CuccoMargin));

    void Call(string sound, float gain) => CuccoCalled?.Invoke(CuccoSound + sound, gain);

    void Call(string sound, int variants, float gain) => Call($"{sound}{_random.Next(1, variants + 1):00}", gain);

    TableCucco? Arrive()
    {
        if (_rig is null)
            return null;
        var goal = CuccoSpot();
        var start = new Vector3(Between(-HalfWidth + CuccoMargin, HalfWidth - CuccoMargin), 1.6f, -HalfDepth + 0.1f);
        var flat = new Vector2(goal.X - start.X, goal.Y - start.Z);
        var velocity = new Vector3(flat.X, 0, flat.Y) / 1.4f;
        var inertia = new BodyInertia { InverseMass = 1 / CuccoMass };
        var handle = Physics.Body(_cuccoShape, inertia, start, Quaternion.Identity, velocity);
        var cucco = new TableCucco(handle, new CuccoAnimator(_rig), MathF.Atan2(flat.X, flat.Y)) { Move = CuccoMove.Flying };
        cucco.Animator.Play("Flap");
        _cuccos.Add(cucco);
        Call("Flap", 5, 0.5f);
        return cucco;
    }

    bool Grounded(TableCucco cucco)
    {
        var body = Physics.Simulation.Bodies[cucco.Handle];
        var at = body.Pose.Position;
        var ground = Surface(at);
        return !float.IsNaN(ground) && at.Y - _cuccoFeet - ground < CuccoGround && MathF.Abs(body.Velocity.Linear.Y) < 0.6f;
    }

    bool Perched(TableCucco cucco, float seconds)
    {
        var body = Physics.Simulation.Bodies[cucco.Handle];
        if (MathF.Abs(body.Velocity.Linear.Y) > 0.15f)
        {
            cucco.Clock = 0;
            return false;
        }
        cucco.Clock += seconds;
        if (cucco.Clock < CuccoPerch)
            return false;
        cucco.Clock = 0;
        var away = Between(0, MathF.Tau);
        body.Velocity.Linear = new Vector3(MathF.Sin(away) * 1.2f, 2f, MathF.Cos(away) * 1.2f);
        body.Awake = true;
        cucco.Heading = away;
        return true;
    }

    void Wait(TableCucco cucco, float from, float to)
    {
        cucco.Move = CuccoMove.Waiting;
        cucco.Clock = Between(from, to);
        if (Riled)
        {
            cucco.Animator.Play("Angry");
            Call("CryShout", 0.5f);
        }
        else
            cucco.Animator.Play("Wait");
    }

    void Airborne(TableCucco cucco)
    {
        cucco.Move = CuccoMove.Flying;
        cucco.Clock = 0;
        cucco.Animator.Play("Flap");
    }

    void ShooOut(TableCucco cucco)
    {
        var at = Physics.Pose(cucco.Handle).Position;
        Leave(cucco, new Vector2(at.X, at.Z));
        Call("CryLifted", 2, 0.6f);
    }

    static float Wrap(float angle)
    {
        while (angle > MathF.PI)
            angle -= MathF.Tau;
        while (angle < -MathF.PI)
            angle += MathF.Tau;
        return angle;
    }

    void TendCuccos(float seconds)
    {
        if (_rig is null)
            return;
        if (_raiding)
            Raid(seconds);
        else if (Playing)
        {
            if (_cuccos.Count > 0)
                ClearCuccos();
            return;
        }
        for (var i = _cuccos.Count - 1; i >= 0; i--)
        {
            var cucco = _cuccos[i];
            if (!Physics.Simulation.Bodies.BodyExists(cucco.Handle) || Physics.Pose(cucco.Handle).Position.Y < Gone)
            {
                Vanish(cucco);
                continue;
            }
            cucco.Animator.Advance(seconds);
            if (cucco.Move is CuccoMove.Leaving or CuccoMove.Swooping)
                Depart(cucco, seconds);
            else
                Behave(cucco, seconds);
        }
    }

    void Vanish(TableCucco cucco)
    {
        if (cucco.Loot is { } kind && Physics.Simulation.Bodies.BodyExists(cucco.Handle))
            Stolen?.Invoke(kind, Physics.Pose(cucco.Handle).Position);
        else if (cucco.Loot is { } lost)
            Stolen?.Invoke(lost, Vector3.Zero);
        cucco.Loot = null;
        if (Carried == cucco.Handle)
            Release(false);
        Physics.Remove(cucco.Handle);
        _cuccos.Remove(cucco);
    }

    void Behave(TableCucco cucco, float seconds)
    {
        cucco.Noise -= seconds;
        if (Carried == cucco.Handle)
        {
            if (cucco.Move != CuccoMove.Held)
            {
                Drop(cucco);
                cucco.Move = CuccoMove.Held;
                cucco.Animator.Play("Lifted");
                Call("CryLifted", 2, 0.7f);
                cucco.Noise = 0.3f;
            }
            if (cucco.Noise <= 0)
            {
                Call("FlapLifted", 5, 0.5f);
                cucco.Noise = Between(0.45f, 0.6f);
            }
            return;
        }
        if (cucco.Move == CuccoMove.Held)
        {
            var flung = Physics.Simulation.Bodies[cucco.Handle].Velocity.Linear;
            var speed = flung.Length();
            if (_raiding && speed > CuccoRough)
                Rile();
            if (speed > CuccoScared)
            {
                Leave(cucco, new Vector2(flung.X, flung.Z));
                return;
            }
            Airborne(cucco);
            cucco.Noise = 0;
        }
        if (cucco.Move is not (CuccoMove.Flying or CuccoMove.Knocked) && Hit(cucco))
        {
            Drop(cucco);
            cucco.Move = CuccoMove.Knocked;
            cucco.Animator.Play("Damage", "Wait");
            Call("CryDamage", 0.7f);
            if (_raiding)
                Rile();
            return;
        }
        var grounded = Grounded(cucco);
        switch (cucco.Move)
        {
            case CuccoMove.Flying:
                if (cucco.Noise <= 0)
                {
                    Call("Flap", 5, 0.45f);
                    cucco.Noise = Between(0.3f, 0.4f);
                }
                if (grounded)
                {
                    cucco.Move = CuccoMove.Landing;
                    cucco.Animator.Play("Landing", "Wait");
                }
                else if (Perched(cucco, seconds))
                    Call("FlapStrong", 2, 0.5f);
                break;
            case CuccoMove.Landing:
            case CuccoMove.Knocked:
                if (!grounded && cucco.Move != CuccoMove.Knocked)
                    Airborne(cucco);
                else if (cucco.Animator.Done || cucco.Animator.Playing == "Wait")
                    Wait(cucco, 0.7f, 1.3f);
                break;
            case CuccoMove.Waiting:
                if (!grounded)
                    Airborne(cucco);
                else if ((cucco.Clock -= seconds) <= 0)
                    Seek(cucco);
                break;
            case CuccoMove.Seeking:
                if (!grounded)
                    Airborne(cucco);
                else
                    Hunt(cucco, seconds);
                break;
            case CuccoMove.Pecking:
                Peck(cucco, seconds);
                break;
            case CuccoMove.Fleeing:
                if (!grounded)
                    Airborne(cucco);
                else if (Head(cucco, cucco.Goal, seconds) < CuccoArrive * 1.5f)
                    Leave(cucco, cucco.Away);
                break;
        }
    }

    float Head(TableCucco cucco, Vector2 goal, float seconds)
    {
        var at = Physics.Pose(cucco.Handle).Position;
        var to = goal - new Vector2(at.X, at.Z);
        var turn = Wrap(MathF.Atan2(to.X, to.Y) - cucco.Heading);
        var gait = cucco.Running ? "Move_Run" : "Move_Walk";
        cucco.Animator.Play(MathF.Abs(turn) < CuccoStraight ? gait : turn > 0 ? gait + "_Curve_L90" : gait + "_Curve_R90");
        var rate = MathF.PI / 2 / Math.Max(0.1f, cucco.Animator.Cycle);
        cucco.Heading = Wrap(cucco.Heading + Math.Clamp(turn, -rate * seconds, rate * seconds));
        return to.Length();
    }

    void Leave(TableCucco cucco, Vector2 away)
    {
        if (Carried == cucco.Handle)
            Release(false);
        var direction = away.LengthSquared() > 1e-4f ? Vector2.Normalize(away) : new Vector2(0, -1);
        Physics.Simulation.Bodies.SetLocalInertia(cucco.Handle, default);
        var body = Physics.Simulation.Bodies[cucco.Handle];
        body.Velocity.Linear = new Vector3(direction.X * 2.4f, 2.2f, direction.Y * 2.4f);
        body.Velocity.Angular = Vector3.Zero;
        body.Awake = true;
        cucco.Heading = MathF.Atan2(direction.X, direction.Y);
        cucco.Move = CuccoMove.Leaving;
        cucco.Target = null;
        cucco.Clock = CuccoLeave;
        cucco.Animator.Play("Flap");
        Call("FlapStrong", 2, 0.6f);
        if (cucco.Loot is { } kind)
        {
            cucco.Loot = null;
            Stolen?.Invoke(kind, body.Pose.Position);
            Call("Cry", 6, 0.5f);
        }
    }

    void Depart(TableCucco cucco, float seconds)
    {
        var body = Physics.Simulation.Bodies[cucco.Handle];
        body.Awake = true;
        cucco.Noise -= seconds;
        if (cucco.Noise <= 0)
        {
            Call("Flap", 5, 0.35f);
            cucco.Noise = Between(0.3f, 0.4f);
        }
        if (cucco.Move == CuccoMove.Swooping)
        {
            Swoop(cucco);
            if (body.Pose.Position.Z > HalfDepth + 1.4f)
                Vanish(cucco);
            return;
        }
        cucco.Clock -= seconds;
        if (cucco.Clock <= 0)
            Vanish(cucco);
    }

    Vector3 Beak(TableCucco cucco)
    {
        var at = Physics.Pose(cucco.Handle).Position;
        if (_rig is not null && cucco.Animator.World(_rig.Bone("Chin")).Translation is var chin && chin != Vector3.Zero)
            return chin;
        return at + new Vector3(MathF.Sin(cucco.Heading), 0, MathF.Cos(cucco.Heading)) * (_cuccoRadius + 0.05f);
    }

    void Drop(TableCucco cucco)
    {
        cucco.Target = null;
        if (cucco.Loot is not { } kind)
            return;
        cucco.Loot = null;
        var at = Beak(cucco);
        Add(kind, at with { Y = Math.Max(at.Y, 0.1f) }, Turned(), new Vector3(0, 0.4f, 0));
    }

    bool Hit(TableCucco cucco)
    {
        if (_hand is not { } hand || !Physics.Simulation.Bodies.BodyExists(hand))
            return false;
        var body = Physics.Simulation.Bodies[hand];
        if (body.Velocity.Linear.Length() < CuccoHitSpeed)
            return false;
        var at = Physics.Pose(cucco.Handle).Position;
        var dx = MathF.Abs(at.X - body.Pose.Position.X);
        var dz = Math.Max(0, MathF.Abs(at.Z - body.Pose.Position.Z) - HandLength / 2);
        return MathF.Sqrt(dx * dx + dz * dz) < HandRadius + _cuccoRadius + 0.03f;
    }

    void DriveCuccos()
    {
        foreach (var cucco in _cuccos)
        {
            if (Carried == cucco.Handle || !Physics.Simulation.Bodies.BodyExists(cucco.Handle))
                continue;
            var body = Physics.Simulation.Bodies[cucco.Handle];
            switch (cucco.Move)
            {
                case CuccoMove.Flying:
                    if (body.Velocity.Linear.Y < -CuccoGlide)
                        body.Velocity.Linear.Y = -CuccoGlide;
                    body.Awake = true;
                    break;
                case CuccoMove.Seeking:
                case CuccoMove.Fleeing:
                    var speed = Math.Max(0, cucco.Animator.Speed) * _cuccoScale;
                    body.Velocity.Linear.X = MathF.Sin(cucco.Heading) * speed;
                    body.Velocity.Linear.Z = MathF.Cos(cucco.Heading) * speed;
                    body.Awake = true;
                    break;
                case CuccoMove.Waiting:
                case CuccoMove.Landing:
                case CuccoMove.Pecking:
                    body.Velocity.Linear.X = 0;
                    body.Velocity.Linear.Z = 0;
                    break;
                case CuccoMove.Leaving:
                case CuccoMove.Swooping:
                    body.Awake = true;
                    break;
            }
        }
    }

    void GatherCuccos(Func<Vector3, float> surface)
    {
        foreach (var cucco in _cuccos)
        {
            if (!Physics.Simulation.Bodies.BodyExists(cucco.Handle))
                continue;
            Shadow(Physics.Pose(cucco.Handle).Position - new Vector3(0, _cuccoFeet, 0), surface, 1.5f);
            if (cucco.Loot is { } kind)
                Instance(Matrix4x4.CreateTranslation(-Physics.HullCentre) * Matrix4x4.CreateScale(0.7f) * Matrix4x4.CreateRotationZ(MathF.PI / 2)
                    * Matrix4x4.CreateRotationY(cucco.Heading) * Matrix4x4.CreateTranslation(Beak(cucco) - new Vector3(0, 0.04f, 0)), kind);
        }
    }
}
