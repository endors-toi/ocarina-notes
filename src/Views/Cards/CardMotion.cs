namespace OcarinaNotes;

public sealed class CardMotion
{
    public const float Stiffness = 220f;
    public const float Damping = 18f;
    public const float AlphaRate = 12f;
    public const float HoverScale = 1.14f;
    public const float HoverLift = 18f;
    public const float HoverKick = 2.5f;
    public const float GridTilt = 14f;
    public const float RevealTilt = 6f;
    public const float TiltDistance = 420f;
    public const float ShadowAlpha = 0.35f;
    public const float ShadowDrop = 14f;
    public const float ParallaxX = 10f;
    public const float ParallaxY = 6f;
    public const float SheenRate = 8f;
    const float Lean = 0.012f;
    const float LeanMax = 14f;
    const float DriftDegrees = 1.2f;
    const float DriftSpeed = 0.9f;
    const float DriftPhase = 1.7f;
    const float DriftRate = 4f;
    const float Near = 0.01f;

    public PointF Pos;
    public PointF PosTarget;
    public PointF Vel;
    public float Scale = 1f;
    public float ScaleTarget = 1f;
    public float ScaleVel;
    public float Rot;
    public float RotTarget;
    public float RotVel;
    public PointF Tilt;
    public PointF TiltTarget;
    public PointF TiltVel;
    public float Alpha = 1f;
    public float AlphaTarget = 1f;
    public float Sheen;
    public bool Drift;
    public bool Hovered;
    public int Index;
    float _drift;
    float _time;

    public void Step(float dt)
    {
        dt = Math.Clamp(dt, 0f, 1f / 30f);
        _time += dt;
        Spring(ref Pos, PosTarget, ref Vel, dt);
        Spring(ref Scale, ScaleTarget, ref ScaleVel, dt);
        Spring(ref Rot, RotTarget, ref RotVel, dt);
        Spring(ref Tilt, TiltTarget, ref TiltVel, dt);
        Alpha += (AlphaTarget - Alpha) * (1f - MathF.Exp(-AlphaRate * dt));
        if (Math.Abs(AlphaTarget - Alpha) < Near)
            Alpha = AlphaTarget;
        Sheen = Toward(Sheen, Hovered ? 1f : 0f, SheenRate * dt);
        _drift = Toward(_drift, Drift && Settled && !Hovered ? 1f : 0f, DriftRate * dt);
    }

    static void Spring(ref float value, float target, ref float vel, float dt)
    {
        vel += (target - value) * Stiffness * dt;
        vel *= MathF.Exp(-Damping * dt);
        value += vel * dt;
    }

    static void Spring(ref PointF value, PointF target, ref PointF vel, float dt)
    {
        var x = value.X;
        var y = value.Y;
        var vx = vel.X;
        var vy = vel.Y;
        Spring(ref x, target.X, ref vx, dt);
        Spring(ref y, target.Y, ref vy, dt);
        value = new PointF(x, y);
        vel = new PointF(vx, vy);
    }

    static float Toward(float value, float target, float step) =>
        target > value ? Math.Min(target, value + step) : Math.Max(target, value - step);

    public void Snap()
    {
        Pos = PosTarget;
        Vel = PointF.Empty;
        Scale = ScaleTarget;
        ScaleVel = 0f;
        Rot = RotTarget;
        RotVel = 0f;
        Tilt = TiltTarget;
        TiltVel = PointF.Empty;
        Alpha = AlphaTarget;
    }

    public void Kick(float v) => ScaleVel += v;

    public float AppliedRot =>
        Rot + Math.Clamp(Vel.X * Lean, -LeanMax, LeanMax) + DriftDegrees * MathF.Sin(_time * DriftSpeed + Index * DriftPhase) * _drift;

    public bool Settled =>
        Close(Pos.X, PosTarget.X, Vel.X) && Close(Pos.Y, PosTarget.Y, Vel.Y) && Close(Scale, ScaleTarget, ScaleVel) && Close(Rot, RotTarget, RotVel)
        && Close(Tilt.X, TiltTarget.X, TiltVel.X) && Close(Tilt.Y, TiltTarget.Y, TiltVel.Y) && Math.Abs(Alpha - AlphaTarget) < Near;

    static bool Close(float value, float target, float vel) => Math.Abs(value - target) < Near && Math.Abs(vel) < Near;

    public bool Still => Settled && _drift <= 0f && !Drift && (Hovered ? Sheen >= 1f : Sheen <= 0f);
}

public sealed class CardClock : IDisposable
{
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
    readonly Control _owner;
    readonly Func<float, bool> _step;
    double _last;

    public CardClock(Control owner, Func<float, bool> step)
    {
        _owner = owner;
        _step = step;
        _timer.Tick += (_, _) => Tick();
    }

    public double Now => _watch.Elapsed.TotalSeconds;

    public void Wake()
    {
        if (_timer.Enabled || !_owner.Visible)
            return;
        _last = Now;
        _timer.Start();
    }

    void Tick()
    {
        if (_owner.IsDisposed || !_owner.Visible || _owner.FindForm() is { WindowState: FormWindowState.Minimized })
        {
            _timer.Stop();
            return;
        }
        var now = Now;
        var dt = (float)(now - _last);
        _last = now;
        if (!_step(dt))
            _timer.Stop();
        _owner.Invalidate();
    }

    public void Dispose() => _timer.Dispose();
}
