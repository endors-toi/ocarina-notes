using System.Numerics;
using System.Runtime.CompilerServices;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuPhysics.Trees;
using BepuUtilities;
using BepuUtilities.Memory;

namespace OcarinaNotes;

public sealed class PlaygroundPhysics : IDisposable
{
    public const float Step = 1 / 120f;
    public const float Friction = 0.6f;
    public const float Recovery = 2f;
    public const float Margin = 0.05f;
    public const float Sleep = 0.01f;
    public static readonly SpringSettings Contact = new(30, 1);

    sealed class Apart
    {
        public BodyHandle? Handle;

        public bool Is(CollidableReference collidable) =>
            Handle is { } handle && collidable.Mobility != CollidableMobility.Static && collidable.BodyHandle == handle;
    }

    struct Narrow : INarrowPhaseCallbacks
    {
        public Apart Apart;

        public void Initialize(Simulation simulation)
        {
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool AllowContactGeneration(int workerIndex, CollidableReference a, CollidableReference b, ref float speculativeMargin) =>
            (a.Mobility == CollidableMobility.Dynamic || b.Mobility == CollidableMobility.Dynamic) && !Apart.Is(a) && !Apart.Is(b);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool AllowContactGeneration(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB) => true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ConfigureContactManifold<TManifold>(int workerIndex, CollidablePair pair, ref TManifold manifold, out PairMaterialProperties pairMaterial)
            where TManifold : unmanaged, IContactManifold<TManifold>
        {
            pairMaterial = new PairMaterialProperties(Friction, Recovery, Contact);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ConfigureContactManifold(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB, ref ConvexContactManifold manifold) => true;

        public void Dispose()
        {
        }
    }

    struct Poses : IPoseIntegratorCallbacks
    {
        Vector3Wide _gravity;
        Vector<float> _linear;
        Vector<float> _angular;

        public readonly AngularIntegrationMode AngularIntegrationMode => AngularIntegrationMode.Nonconserving;
        public readonly bool AllowSubstepsForUnconstrainedBodies => false;
        public readonly bool IntegrateVelocityForKinematics => false;

        public void Initialize(Simulation simulation)
        {
        }

        public void PrepareForIntegration(float dt)
        {
            _gravity = Vector3Wide.Broadcast(new Vector3(0, -9.81f, 0) * dt);
            _linear = new Vector<float>(MathF.Pow(0.97f, dt * 60));
            _angular = new Vector<float>(MathF.Pow(0.94f, dt * 60));
        }

        public void IntegrateVelocity(Vector<int> bodyIndices, Vector3Wide position, QuaternionWide orientation, BodyInertiaWide localInertia, Vector<int> integrationMask,
            int workerIndex, Vector<float> dt, ref BodyVelocityWide velocity)
        {
            velocity.Linear = (velocity.Linear + _gravity) * _linear;
            velocity.Angular *= _angular;
        }
    }

    struct Nearest : IRayHitHandler
    {
        public Func<BodyHandle, bool> Wanted;
        public BodyHandle Hit;
        public float T;
        public bool Found;

        public bool AllowTest(CollidableReference collidable) => collidable.Mobility == CollidableMobility.Dynamic && Wanted(collidable.BodyHandle);

        public bool AllowTest(CollidableReference collidable, int childIndex) => true;

        public void OnRayHit(in RayData ray, ref float maximumT, float t, in Vector3 normal, CollidableReference collidable, int childIndex)
        {
            if (t >= maximumT)
                return;
            maximumT = t;
            T = t;
            Hit = collidable.BodyHandle;
            Found = true;
        }
    }

    readonly BufferPool _pool = new();
    readonly Apart _apart = new();
    readonly ThreadDispatcher _threads;
    readonly TypedIndex _hull;
    readonly Vector3 _hullCentre;
    readonly BodyInertia _inertia;
    float _carry;

    public PlaygroundPhysics(RupeeMesh mesh, ThreadDispatcher threads)
    {
        _threads = threads;
        Simulation = Simulation.Create(_pool, new Narrow { Apart = _apart }, new Poses(), new SolveDescription(8, 1));
        var points = mesh.Faces.SelectMany(f => new[] { f.A, f.B, f.C })
            .Select(p => new Vector3(MathF.Round(p.X, 4), MathF.Round(p.Y, 4), MathF.Round(p.Z, 4))).Distinct().ToArray();
        var hull = new ConvexHull(points, _pool, out _hullCentre);
        _inertia = hull.ComputeInertia(1f);
        _hull = Simulation.Shapes.Add(hull);
    }

    public Simulation Simulation { get; }
    public Vector3 HullCentre => _hullCentre;

    public BodyHandle? Loose
    {
        get => _apart.Handle;
        set => _apart.Handle = value;
    }
    public double StepMilliseconds { get; private set; }
    public int Steps { get; private set; }

    public StaticHandle Box(Vector3 centre, Vector3 size, Quaternion orientation)
    {
        var shape = Simulation.Shapes.Add(new Box(size.X, size.Y, size.Z));
        return Simulation.Statics.Add(new StaticDescription(centre, orientation, shape));
    }

    public void Remove(StaticHandle handle)
    {
        var shape = Simulation.Statics[handle].Shape;
        Simulation.Statics.Remove(handle);
        Simulation.Shapes.Remove(shape);
    }

    public BodyHandle Rupee(Vector3 position, Quaternion orientation, Vector3 velocity)
    {
        var description = BodyDescription.CreateDynamic(new RigidPose(position, orientation), new BodyVelocity(velocity), _inertia,
            new CollidableDescription(_hull, Margin), new BodyActivityDescription(Sleep));
        return Simulation.Bodies.Add(description);
    }

    public (TypedIndex Shape, BodyInertia Inertia, Vector3 Centre) Hull(Vector3[] points, float mass)
    {
        var hull = new ConvexHull(points, _pool, out var centre);
        return (Simulation.Shapes.Add(hull), hull.ComputeInertia(mass), centre);
    }

    public BodyHandle Body(TypedIndex shape, BodyInertia inertia, Vector3 position, Quaternion orientation, Vector3 velocity) =>
        Simulation.Bodies.Add(BodyDescription.CreateDynamic(new RigidPose(position, orientation), new BodyVelocity(velocity), inertia,
            new CollidableDescription(shape, Margin), new BodyActivityDescription(Sleep)));

    public TypedIndex Shape<T>(T shape) where T : unmanaged, IConvexShape => Simulation.Shapes.Add(shape);

    public void Remove(BodyHandle handle)
    {
        if (Loose == handle)
            Loose = null;
        if (Simulation.Bodies.BodyExists(handle))
            Simulation.Bodies.Remove(handle);
    }

    public void Advance(float seconds)
    {
        _carry = Math.Min(_carry + seconds, Step * 4);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var steps = 0;
        while (_carry >= Step && steps < 4)
        {
            Stepping?.Invoke();
            Simulation.Timestep(Step, _threads);
            _carry -= Step;
            steps++;
        }
        if (steps > 0)
        {
            StepMilliseconds += watch.Elapsed.TotalMilliseconds;
            Steps += steps;
        }
    }

    public void ResetCounters()
    {
        StepMilliseconds = 0;
        Steps = 0;
    }

    public event Action? Stepping;

    public BodyHandle? Pick(Vector3 origin, Vector3 direction, Func<BodyHandle, bool> wanted)
    {
        var handler = new Nearest { Wanted = wanted };
        Simulation.RayCast(origin, direction, 100f, ref handler);
        return handler.Found ? handler.Hit : null;
    }

    public float? Reach(Vector3 origin, Vector3 direction, Func<BodyHandle, bool> wanted)
    {
        var handler = new Nearest { Wanted = wanted };
        Simulation.RayCast(origin, direction, 100f, ref handler);
        return handler.Found ? handler.T : null;
    }

    public RigidPose Pose(BodyHandle handle) => Simulation.Bodies[handle].Pose;

    public Matrix4x4 Placement(BodyHandle handle)
    {
        var pose = Simulation.Bodies[handle].Pose;
        return Matrix4x4.CreateTranslation(-_hullCentre) * Matrix4x4.CreateFromQuaternion(pose.Orientation) * Matrix4x4.CreateTranslation(pose.Position);
    }

    public void Dispose()
    {
        Simulation.Dispose();
        _pool.Clear();
    }
}
