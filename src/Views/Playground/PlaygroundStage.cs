using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.Constraints;
using BepuUtilities;

namespace OcarinaNotes;

public readonly record struct StageCamera(Matrix4x4 View, Matrix4x4 Projection, Vector3 Eye, Rectangle Area)
{
    public (Vector3 Origin, Vector3 Direction) Ray(Point point)
    {
        Matrix4x4.Invert(View * Projection, out var inverse);
        var x = 2f * (point.X - Area.X) / Math.Max(1, Area.Width) - 1;
        var y = 1 - 2f * (point.Y - Area.Y) / Math.Max(1, Area.Height);
        var near = Vector4.Transform(new Vector4(x, y, 0, 1), inverse);
        var far = Vector4.Transform(new Vector4(x, y, 1, 1), inverse);
        var a = new Vector3(near.X, near.Y, near.Z) / near.W;
        var b = new Vector3(far.X, far.Y, far.Z) / far.W;
        return (a, Vector3.Normalize(b - a));
    }

    public Vector3? OnPlane(Point point, float height)
    {
        var (origin, direction) = Ray(point);
        if (MathF.Abs(direction.Y) < 1e-4f)
            return null;
        var t = (height - origin.Y) / direction.Y;
        return t > 0 ? origin + direction * t : null;
    }

    public Vector3? OnDepth(Point point, float depth)
    {
        var (origin, direction) = Ray(point);
        if (MathF.Abs(direction.Z) < 1e-4f)
            return null;
        var t = (depth - origin.Z) / direction.Z;
        return t > 0 ? origin + direction * t : null;
    }

    public PointF Project(Vector3 world)
    {
        var clip = Vector4.Transform(new Vector4(world, 1), View * Projection);
        if (clip.W <= 0)
            return new PointF(float.NaN, float.NaN);
        return new PointF(Area.X + (clip.X / clip.W + 1) / 2 * Area.Width, Area.Y + (1 - clip.Y / clip.W) / 2 * Area.Height);
    }
}

public abstract class PlaygroundStage : IDisposable
{
    public const int Adult = 0;
    public const int Giant = 1;
    public const long GiantFrom = 500;
    protected const float WalletScale = 1.5f;
    const float WalletMass = 3f;
    const float Grip = 12f;
    const float Throw = 8f;
    const float WhirlRadius = 0.9f;
    const float WhirlSpeed = 4.2f;
    const float WhirlLift = 2.4f;
    const float BlastRadius = 1.6f;
    const float BlastStandoff = 0.15f;
    const float BlastPower = 9f;
    const float BlastCap = 12f;

    readonly (TypedIndex Shape, BodyInertia Inertia, Vector3 Centre, float Top, float Reach)?[] _walletShapes = new (TypedIndex, BodyInertia, Vector3, float, float)?[2];
    readonly Dictionary<BodyHandle, int> _kinds = new();
    readonly List<Placed> _body = new();
    readonly List<Placed> _gold = new();
    readonly List<Blob> _blobs = new();
    ConstraintHandle? _servo;
    Vector3 _target;
    float _strength = 1;

    protected PlaygroundStage(RupeeMesh mesh, ThreadDispatcher threads)
    {
        Physics = new PlaygroundPhysics(mesh, threads);
        Physics.Stepping += Holding;
        Physics.Stepping += Stepping;
    }

    public PlaygroundPhysics Physics { get; }
    public IReadOnlyDictionary<BodyHandle, int> Kinds => _kinds;
    public BodyHandle? Carried { get; private set; }
    public int Count => _kinds.Count;
    public float Strength
    {
        get => _strength;
        set => _strength = Math.Max(1, value);
    }
    protected abstract float Floor { get; }
    public abstract Vector3 FloorPoint(Vector3 at);

    protected virtual void Stepping()
    {
    }

    public bool HasWallets => _walletShapes[Adult] is not null;

    public int LookOf(long value) => value > GiantFrom && _walletShapes[Giant] is not null ? Giant : Adult;

    protected (TypedIndex Shape, BodyInertia Inertia, Vector3 Centre, float Top, float Reach) ShapeOf(int look) => (_walletShapes[look] ?? _walletShapes[Adult])!.Value;

    public virtual void SetWallet(int look, BfresModel model)
    {
        var points = new HashSet<Vector3>();
        var rest = new Vector4[ModelRenderer.Matrices * 3];
        ModelRenderer.Rest(model, Matrix4x4.CreateScale(WalletScale), rest);
        foreach (var shape in model.Shapes)
            for (var v = 0; v < shape.Positions.Length; v++)
            {
                var b = shape.Bones[v * 4] * 3;
                var p = new Vector4(shape.Positions[v], 1);
                var at = new Vector3(Vector4.Dot(rest[b], p), Vector4.Dot(rest[b + 1], p), Vector4.Dot(rest[b + 2], p));
                points.Add(new Vector3(MathF.Round(at.X, 2), MathF.Round(at.Y, 2), MathF.Round(at.Z, 2)));
            }
        var (shapeIndex, inertia, centre) = Physics.Hull(points.ToArray(), WalletMass);
        _walletShapes[look] = (shapeIndex, inertia, centre, points.Max(p => p.Y), points.Max(p => MathF.Sqrt((p.X - centre.X) * (p.X - centre.X) + (p.Z - centre.Z) * (p.Z - centre.Z))));
    }

    public Matrix4x4 WalletPlacement(int look, Vector3 position, Quaternion orientation) =>
        Matrix4x4.CreateScale(WalletScale) * Matrix4x4.CreateTranslation(-ShapeOf(look).Centre) * Matrix4x4.CreateFromQuaternion(orientation) * Matrix4x4.CreateTranslation(position);

    protected BodyHandle WalletBody(int look, Vector3 position, Vector3 velocity)
    {
        var (shape, inertia, _, _, _) = ShapeOf(look);
        return Physics.Body(shape, inertia, position, Quaternion.Identity, velocity);
    }

    protected float WalletShadow(int look) => 1.7f * ShapeOf(look).Reach / ShapeOf(Adult).Reach;

    public BodyHandle Add(int kind, Vector3 position, Quaternion orientation, Vector3 velocity)
    {
        var handle = Physics.Rupee(position, orientation, velocity);
        _kinds[handle] = kind;
        return handle;
    }

    public void Become(BodyHandle handle, int kind)
    {
        if (_kinds.ContainsKey(handle))
            _kinds[handle] = kind;
    }

    public void Remove(BodyHandle handle)
    {
        if (Carried == handle)
            Release(false);
        _kinds.Remove(handle);
        Physics.Remove(handle);
    }

    public void Clear()
    {
        Release(false);
        foreach (var handle in _kinds.Keys.ToList())
            Physics.Remove(handle);
        _kinds.Clear();
    }

    public long Value => _kinds.Values.Sum(k => (long)PlaygroundRupees.Values[k]);

    protected virtual bool Pickable(BodyHandle handle) => _kinds.ContainsKey(handle);

    public BodyHandle? Pick(StageCamera camera, Point point)
    {
        var (origin, direction) = camera.Ray(point);
        return Physics.Pick(origin, direction, Pickable);
    }

    public Vector3? Aim(StageCamera camera, Point point)
    {
        var (origin, direction) = camera.Ray(point);
        return Physics.Reach(origin, direction, Pickable) is { } t ? origin + direction * Math.Max(0, t - BlastStandoff) : null;
    }

    public void Hold(BodyHandle handle, Vector3 target)
    {
        Release(false);
        Carried = handle;
        _target = target;
        var servo = Servo(target);
        _servo = Physics.Simulation.Solver.Add(handle, in servo);
        var held = Physics.Simulation.Bodies[handle];
        held.Awake = true;
    }

    public void Move(Vector3 target) => _target = target;

    public void Release(bool fling)
    {
        if (_servo is { } servo)
            Physics.Simulation.Solver.Remove(servo);
        _servo = null;
        if (Carried is { } loose && Physics.Loose == loose)
            Physics.Loose = null;
        if (Carried is { } carried && Physics.Simulation.Bodies.BodyExists(carried))
        {
            var body = Physics.Simulation.Bodies[carried];
            var speed = body.Velocity.Linear.Length();
            if (!fling)
                body.Velocity.Linear *= 0.2f;
            else if (speed > Throw * _strength)
                body.Velocity.Linear *= Throw * _strength / speed;
            body.Awake = true;
        }
        Carried = null;
    }

    public int Take(BodyHandle handle)
    {
        var kind = _kinds[handle];
        Remove(handle);
        return kind;
    }

    OneBodyLinearServo Servo(Vector3 target) => new()
    {
        LocalOffset = Vector3.Zero,
        Target = target,
        ServoSettings = new ServoSettings(Throw * _strength, 0, 60),
        SpringSettings = new SpringSettings(Grip * _strength, 1)
    };

    public void Whirl(Vector3 centre, float seconds)
    {
        var blend = 1 - MathF.Exp(-seconds * 7f);
        foreach (var handle in _kinds.Keys)
        {
            if (handle == Carried || !Physics.Simulation.Bodies.BodyExists(handle))
                continue;
            var body = Physics.Simulation.Bodies[handle];
            var offset = body.Pose.Position - centre;
            if (offset.Y > 1.6f)
                continue;
            var flat = new Vector2(offset.X, offset.Z);
            var dist = flat.Length();
            if (dist > WhirlRadius)
                continue;
            var radial = dist > 0.03f ? flat / dist : Vector2.UnitX;
            var tangent = new Vector2(-radial.Y, radial.X);
            var falloff = 1 - dist / WhirlRadius;
            var speed = WhirlSpeed * _strength * (0.35f + 0.65f * falloff);
            var inward = 0.7f * _strength * falloff;
            var desired = new Vector3(tangent.X * speed - radial.X * inward, 0, tangent.Y * speed - radial.Y * inward);
            var lift = WhirlLift * _strength * falloff;
            var velocity = body.Velocity.Linear;
            body.Velocity.Linear = new Vector3(
                velocity.X + (desired.X - velocity.X) * blend,
                velocity.Y + (lift - velocity.Y) * blend * 0.6f,
                velocity.Z + (desired.Z - velocity.Z) * blend);
            var angular = body.Velocity.Angular;
            var spin = speed / Math.Max(dist, 0.18f);
            body.Velocity.Angular = new Vector3(
                angular.X * (1 - blend * 0.5f),
                angular.Y + (spin - angular.Y) * blend * 0.5f,
                angular.Z * (1 - blend * 0.5f));
            body.Awake = true;
        }
    }

    public int Blast(Vector3 origin)
    {
        var affected = 0;
        foreach (var handle in _kinds.Keys)
        {
            if (handle == Carried || !Physics.Simulation.Bodies.BodyExists(handle))
                continue;
            var body = Physics.Simulation.Bodies[handle];
            var offset = body.Pose.Position - origin;
            var dist = offset.Length();
            if (dist > BlastRadius)
                continue;
            body.Awake = true;
            var falloff = MathF.Pow(1 - dist / BlastRadius, 0.7f);
            var outward = dist > 0.0001f ? offset / dist : Vector3.UnitY;
            var resting = body.Velocity.Linear.Length() < 0.5f;
            var push = Vector3.Normalize(resting && outward.Y < 0 ? outward with { Y = -outward.Y * 0.6f } : outward);
            var velocity = body.Velocity.Linear + push * (BlastPower * _strength * (0.25f + 0.75f * falloff));
            var cap = BlastCap * _strength;
            if (velocity.Length() > cap)
                velocity = Vector3.Normalize(velocity) * cap;
            body.Velocity.Linear = velocity;
            var angular = body.Velocity.Angular + Vector3.Cross(offset, push) * (4f * falloff * _strength / Math.Max(dist, 0.2f));
            if (angular.Length() > 12f * _strength)
                angular = Vector3.Normalize(angular) * 12f * _strength;
            body.Velocity.Angular = angular;
            affected++;
        }
        return affected;
    }

    void Holding()
    {
        if (_servo is not { } servo || Carried is not { } carried || !Physics.Simulation.Bodies.BodyExists(carried))
            return;
        var description = Servo(_target);
        Physics.Simulation.Solver.ApplyDescription(servo, in description);
        var body = Physics.Simulation.Bodies[carried];
        body.Velocity.Angular *= 0.85f;
        body.Awake = true;
    }

    public void Gather(StageCamera camera, Func<Vector3, float> surface)
    {
        _body.Clear();
        _gold.Clear();
        _blobs.Clear();
        foreach (var (handle, kind) in _kinds)
        {
            var placement = Physics.Placement(handle);
            Instance(placement, kind);
            Shadow(placement.Translation, surface, 1);
        }
        GatherMore(surface);
    }

    protected virtual void GatherMore(Func<Vector3, float> surface)
    {
    }

    protected void Instance(Matrix4x4 placement, int kind) =>
        (kind == PlaygroundScene.Gold ? _gold : _body).Add(new Placed(placement, new Vector4(kind, 0, 0, 0)));

    protected void Shadow(Vector3 at, Func<Vector3, float> surface, float size)
    {
        var ground = surface(at);
        if (float.IsNaN(ground))
            return;
        var height = Math.Max(0, at.Y - ground);
        var fade = Math.Clamp(1 - height / 1.6f, 0, 1);
        if (fade > 0)
            _blobs.Add(new Blob { Centre = new Vector4(at.X, ground + 0.004f, at.Z, 0), Shape = new Vector4((0.17f + height * 0.05f) * size, (0.13f + height * 0.05f) * size, 0.42f * fade, 0) });
    }

    public void DrawRupees(PlaygroundScene scene)
    {
        scene.DrawShadows(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_blobs));
        scene.DrawRupees(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_body), System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_gold));
    }

    public IEnumerable<(BodyHandle Handle, int Kind, Vector3 Position, float Speed)> Bodies()
    {
        foreach (var (handle, kind) in _kinds)
        {
            var body = Physics.Simulation.Bodies[handle];
            yield return (handle, kind, body.Pose.Position, body.Velocity.Linear.Length());
        }
    }

    public virtual void Dispose() => Physics.Dispose();
}
