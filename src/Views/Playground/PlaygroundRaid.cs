using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;

namespace OcarinaNotes;

public sealed partial class PlaygroundTable
{
    public const int AngerLimit = 6;
    const float RaidTime = 30f;
    const int Raiders = 4;
    const int FirstRaiders = 2;
    const float RaidGap = 2.2f;
    const float PeckTime = 0.9f;
    const float PeckReach = 0.18f;
    const float ExitInset = 0.12f;
    const int FlockSize = 9;
    const float FlockSpeed = 3.2f;
    const float FlockSpacing = 0.45f;

    bool _raiding;
    float _raidTime;
    float _raidArrival;
    int _anger;

    public bool Raiding => _raiding;

    public bool CanRaid => _rig is not null && !Playing && Count > 0;

    bool Riled => _anger * 2 >= AngerLimit;

    public event Action<int, Vector3>? Stolen;

    public event Action? Flocked;

    public bool StartRaid()
    {
        if (!CanRaid)
            return false;
        _raiding = true;
        _raidTime = 0;
        _raidArrival = RaidGap;
        _anger = 0;
        for (var i = 0; i < FirstRaiders; i++)
            Arrive();
        Call("CryShout", 0.6f);
        return true;
    }

    void Raid(float seconds)
    {
        _raidTime += seconds;
        if (_raidTime >= RaidTime)
        {
            EndRaid();
            return;
        }
        var raiders = _cuccos.Count(c => c.Move is not (CuccoMove.Leaving or CuccoMove.Swooping));
        if (raiders < Raiders && (_raidArrival -= seconds) <= 0)
        {
            Arrive();
            _raidArrival = RaidGap;
        }
    }

    void EndRaid()
    {
        _raiding = false;
        foreach (var cucco in _cuccos.ToList())
        {
            if (cucco.Move == CuccoMove.Swooping)
            {
                if (cucco.Loot is { } kind)
                {
                    cucco.Loot = null;
                    Stolen?.Invoke(kind, Physics.Pose(cucco.Handle).Position);
                }
                continue;
            }
            if (cucco.Move == CuccoMove.Leaving)
                continue;
            Drop(cucco);
            var at = Physics.Pose(cucco.Handle).Position;
            Leave(cucco, new Vector2(at.X, at.Z));
        }
        Ended?.Invoke();
    }

    void Rile()
    {
        _anger++;
        if (_anger < AngerLimit)
            return;
        _anger = 0;
        Swarm();
    }

    void Seek(TableCucco cucco)
    {
        cucco.Running = true;
        cucco.Target = Prey(cucco);
        if (cucco.Target is null)
        {
            Wait(cucco, 0.5f, 1f);
            return;
        }
        cucco.Move = CuccoMove.Seeking;
        Call("FlapRun", 3, 0.35f);
    }

    BodyHandle? Prey(TableCucco cucco)
    {
        var at = Physics.Pose(cucco.Handle).Position;
        BodyHandle? best = null;
        var score = 0f;
        foreach (var (handle, kind, position, _) in Bodies())
        {
            if (handle == Carried || MathF.Abs(position.X) > HalfWidth - 0.1f || MathF.Abs(position.Z) > HalfDepth - 0.1f || position.Y > 0.6f)
                continue;
            if (_cuccos.Any(c => c != cucco && c.Target == handle))
                continue;
            var distance = Distance(at, position);
            var worth = MathF.Sqrt(PlaygroundRupees.Values[kind]) / (0.4f + distance);
            if (worth > score)
            {
                score = worth;
                best = handle;
            }
        }
        return best;
    }

    bool Valid(BodyHandle? target) => target is { } handle && Kinds.ContainsKey(handle) && Carried != handle;

    void Hunt(TableCucco cucco, float seconds)
    {
        if (!Valid(cucco.Target))
        {
            Seek(cucco);
            return;
        }
        var prey = Physics.Pose(cucco.Target!.Value).Position;
        if (Head(cucco, new Vector2(prey.X, prey.Z), seconds) >= _cuccoRadius + PeckReach)
            return;
        cucco.Move = CuccoMove.Pecking;
        cucco.Clock = PeckTime;
        cucco.Animator.Play("Eat_St");
    }

    void Peck(TableCucco cucco, float seconds)
    {
        if (!Valid(cucco.Target) || Distance(Physics.Pose(cucco.Handle).Position, Physics.Pose(cucco.Target!.Value).Position) > (_cuccoRadius + PeckReach) * 1.6f)
        {
            Seek(cucco);
            return;
        }
        if ((cucco.Clock -= seconds) > 0)
            return;
        cucco.Loot = Take(cucco.Target!.Value);
        cucco.Target = null;
        var at = Physics.Pose(cucco.Handle).Position;
        (cucco.Goal, cucco.Away) = Exit(at);
        cucco.Move = CuccoMove.Fleeing;
        cucco.Running = true;
        Call("Cry", 6, 0.55f);
    }

    static (Vector2 Goal, Vector2 Away) Exit(Vector3 at)
    {
        var edges = new (float Distance, Vector2 Goal, Vector2 Away)[]
        {
            (at.X + HalfWidth, new Vector2(-HalfWidth + ExitInset, at.Z), -Vector2.UnitX),
            (HalfWidth - at.X, new Vector2(HalfWidth - ExitInset, at.Z), Vector2.UnitX),
            (at.Z + HalfDepth, new Vector2(at.X, -HalfDepth + ExitInset), -Vector2.UnitY),
            (HalfDepth - at.Z, new Vector2(at.X, HalfDepth - ExitInset), Vector2.UnitY)
        };
        var nearest = edges.MinBy(e => e.Distance);
        return (nearest.Goal, nearest.Away);
    }

    void Swarm()
    {
        if (_rig is null)
            return;
        Flocked?.Invoke();
        Call("CrySuper", 0.7f);
        CuccoCalled?.Invoke($"{FlockSound}Shoot{_random.Next(1, 5):00}", 0.7f);
        for (var i = 0; i < FlockSize; i++)
        {
            var start = new Vector3(Between(-HalfWidth + 0.2f, HalfWidth - 0.2f), _cuccoFeet + Between(0.05f, 0.3f), -HalfDepth - 0.6f - i * FlockSpacing);
            var velocity = new Vector3(Between(-0.3f, 0.3f), 0, FlockSpeed * Between(0.9f, 1.15f));
            var handle = Physics.Simulation.Bodies.Add(BodyDescription.CreateKinematic(new RigidPose(start), new BodyVelocity(velocity),
                new CollidableDescription(_cuccoShape, PlaygroundPhysics.Margin), new BodyActivityDescription(-1)));
            var cucco = new TableCucco(handle, new CuccoAnimator(_rig), MathF.Atan2(velocity.X, velocity.Z)) { Move = CuccoMove.Swooping };
            cucco.Animator.Play("Flap");
            _cuccos.Add(cucco);
        }
    }

    void Swoop(TableCucco cucco)
    {
        if (cucco.Loot is not null)
            return;
        var at = Physics.Pose(cucco.Handle).Position;
        foreach (var (handle, kind, position, _) in Bodies())
        {
            if (handle == Carried || position.Y > at.Y + 0.3f || Distance(at, position) > _cuccoRadius + PeckReach)
                continue;
            cucco.Loot = Take(handle);
            return;
        }
    }
}
