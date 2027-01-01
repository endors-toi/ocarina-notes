using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

using static OcarinaNotes.HeroSprites;
using static OcarinaNotes.HeroPaint;

namespace OcarinaNotes;

public sealed record ProfileCount(string Marker, int Count, string Noun);

public sealed record ProfileCard(string Over, string Title, IReadOnlyList<IReadOnlyList<(string Text, bool Strong)>> Lines, IReadOnlyList<ProfileCount> Counts);

public sealed record HeroCurveModel(IReadOnlyList<WorldProfile> Profiles, int Total, int? Percent, int Low, int High, WorldProfile? Own, Func<WorldProfile, bool, ProfileCard> Describe, IReadOnlyList<double> Deviations, double OwnDeviation);

public sealed class HeroCurve : Control
{
    public static readonly Color Seed = Color.FromArgb(0x6F, 0xC7, 0xD9);
    public static readonly Color SeedHot = Color.FromArgb(0xD7, 0xF6, 0xFB);
    public static readonly Color Mod = Color.FromArgb(0xB4, 0x8C, 0xF0);
    public static readonly Color ModHot = Color.FromArgb(0xE9, 0xDC, 0xFF);

    public static Color Tint(RunMark mark) => mark == RunMark.Modded ? Mod : Seed;

    enum Framing
    {
        Near,
        Whole,
        Free
    }

    readonly record struct Camera(double X, double Y, double Scale);

    sealed record Flight(double Launch, double Length, Spot[] Path);

    const int CardWidth = 400;
    const int Pad = 22;
    const int Edge = 40;
    const int Headroom = 46;
    const int Stars = 170;
    const int Near = 70;
    const int Glint = 170;
    const int OwnIndex = -2;
    const int Drag = 4;
    const int Samples = 12;
    const int SparkCache = 700;
    const double Least = -3;
    const double Lift = 6;
    const double Jitter = 1.2;
    const double Closest = 3;
    const double FocusRoom = 10;
    const double Notch = 1.25;
    const double Friction = 0.03;
    const double Stagger = 0.07;
    const double Entrance = 0.38;
    const double Burst = 0.8;
    const double Landing = 0.45;
    const double Dawn = 0.4;
    const double Pull = 2.3;
    const double LineEnd = 3.8;
    const double LineFrom = -14;
    const double Reveal = 3.6;
    const double Opening = 0.6;
    const double Infall = 28;
    const int Motes = 6;
    const int GlowSprite = 256;
    const int SwirlSprite = 384;
    internal const int FadeLevels = 32;
    const int RingPoints = 180;
    const int RingRun = 5;
    internal const double Facing = 2.2;
    const double Rain = 4.5;
    const double Shine = 2.8;
    const double Rest = 0.8;
    const double Trail = 0.03;
    const TextFormatFlags Wrapping = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
    const TextFormatFlags Single = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
    static readonly Color Deep = Color.FromArgb(0x0B, 0x08, 0x08);
    internal static readonly Color Ember = Color.FromArgb(0xFF, 0x96, 0x28);
    internal static readonly Color EmberHot = Color.FromArgb(0xFF, 0xE6, 0x9C);
    static readonly Color LeafHot = Color.FromArgb(0xE6, 0xFF, 0xC8);
    static readonly Color Red = Color.FromArgb(0xCD, 0x46, 0x28);
    static readonly Color RedHot = Color.FromArgb(0xFF, 0xA5, 0x69);
    static readonly int[] ArmTicks = { 85, 90, 95, 97, 98, 99 };

    static readonly PropertyInfo? NativeGraphics = typeof(Graphics).GetProperty("NativeGraphics", BindingFlags.Instance | BindingFlags.NonPublic);
    static bool _fineFailed;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 15 };
    readonly List<(PointF At, int Index)> _placed = new();
    readonly Dictionary<(int Size, int Tint, int Variant), Bitmap> _sparks = new();
    readonly Dictionary<(int Size, int Tint), Bitmap> _halos = new();
    readonly Dictionary<(string Text, int Colour), Bitmap> _labels = new();
    readonly List<(Bitmap Image, int Y)> _blocks = new();
    readonly Dictionary<int, Bitmap> _orbs = new();
    readonly (float X, float Y, float Size, float Phase)[] _stars;
    readonly (float X, float Y, float Size, float Depth)[] _near;
    readonly (float Angle, float Speed, float Size)[] _embers;
    HeroCurveModel? _model;
    HeroSpiral? _spiral;
    Spot[] _homes = Array.Empty<Spot>();
    Spot _ownHome;
    string _finished = "";
    Bitmap? _accretion;
    Bitmap? _flare;
    Bitmap? _shadow;
    Bitmap? _swirlNear;
    Bitmap? _swirlFar;
    (float Along, float Across, float Phase, int Variant)[] _seeds = Array.Empty<(float, float, float, int)>();
    int _selected = -1;
    int _hover = -1;
    Framing _framing = Framing.Near;
    bool _reframe = true;
    bool _framed;
    double _cx;
    double _cy;
    double _scale = 1;
    double _aimX;
    double _aimY;
    double _aimScale = 1;
    double _top = -8;
    double _bottom = 8;
    double _skyX;
    double _skyY;
    double _open;
    double _chosenAt = -10;
    ProfileCard? _card;
    Size _blocksFor;
    Bitmap? _overlay;
    Point _down;
    double _downX;
    double _downY;
    bool _pressed;
    bool _dragging;
    double _velX;
    double _velY;
    double _lastX;
    double _lastY;
    double _movedAt;
    double _stepAt;
    bool _intro;
    bool _introDone = true;
    double _introAt = -1;
    double _introEnd;
    Flight[] _flights = Array.Empty<Flight>();
    Flight? _ownFlight;
    double _landAt = -10;
    double _pace = 1;
    double _paceBase;
    double _paceFrom;

    public event Action? IntroPlayed;

    public HeroCurve()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        BackColor = Kit.Body;
        _tick.Tick += (_, _) =>
        {
            if (FindForm() is { WindowState: not FormWindowState.Minimized })
                Invalidate();
        };
        var random = new Random(1912);
        _stars = Enumerable.Range(0, Stars).Select(_ => ((float)random.NextDouble(), (float)random.NextDouble(), (float)(0.6 + random.NextDouble() * 1.2), (float)(random.NextDouble() * Math.PI * 2))).ToArray();
        _near = Enumerable.Range(0, Near).Select(_ => ((float)random.NextDouble(), (float)random.NextDouble(), (float)(0.7 + random.NextDouble() * 1.1), (float)(0.25 + random.NextDouble() * 0.55))).ToArray();
        _embers = Enumerable.Range(0, 14).Select(i => (float)(i * Math.PI * 2 / 14 + random.NextDouble() * 0.3)).Select(a => (a, (float)(0.6 + random.NextDouble() * 0.6), (float)(0.6 + random.NextDouble() * 0.8))).ToArray();
        Kit.Follow(this, () =>
        {
            Forget();
            Invalidate();
        });
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Intro
    {
        get => _intro;
        set
        {
            _intro = value;
            _introDone = !value;
            if (value)
                _introAt = -1;
        }
    }

    int S(int value) => LogicalToDeviceUnits(value);

    double Now => _paceBase + (_clock.Elapsed.TotalSeconds - _paceFrom) * _pace;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Pace
    {
        get => _pace;
        set => (_paceBase, _paceFrom, _pace) = (Now, _clock.Elapsed.TotalSeconds, value);
    }

    public void SkipIntro()
    {
        if (Playing)
            Finish(CurveArea);
    }

    bool Waiting => !_introDone;

    bool Playing => !_introDone && _introAt >= 0;

    Font OverFont => Kit.Bold(Kit.BodySize * 0.82f, this);
    Font TitleFont => Kit.Display(Kit.BodySize * 1.5f, this);
    Font BodyFont => Kit.Regular(Kit.BodySize, this);
    Font StrongFont => Kit.Bold(Kit.BodySize, this);
    Font SmallFont => Kit.Regular(Kit.BodySize * 0.88f, this);
    Font EndFont => Kit.Bold(Kit.BodySize * 0.95f, this);
    Font CornerFont => Kit.Display(Kit.BodySize * 1.25f, this);

    public void Show(HeroCurveModel model)
    {
        var same = _model is { } old && ReferenceEquals(old.Profiles, model.Profiles);
        _model = model;
        if (!same)
        {
            var random = new Random(model.Profiles.Count * 7919 + 17);
            _seeds = model.Profiles.Select(_ => ((float)(0.1 + random.NextDouble() * 0.8), (float)(random.NextDouble() + random.NextDouble() - 1), (float)(random.NextDouble() * Math.PI * 2), random.Next(4))).ToArray();
            if (_selected != OwnIndex)
                _selected = -1;
            _hover = -1;
            if (Playing)
                _introAt = -1;
        }
        if (_selected == OwnIndex && model.Own is null)
            _selected = -1;
        if (model.Percent is null && _framing == Framing.Near)
            _framing = Framing.Whole;
        _spiral = new HeroSpiral(model.Profiles, model.Own, model.Percent);
        Locate();
        var vanilla = model.Profiles.Where(p => p.Mark == RunMark.None).ToList();
        var finished = vanilla.Count(p => p.Percent >= 100);
        _finished = finished == 0 ? "No one has finished yet"
            : $"{Math.Max(1, (int)Math.Round(100.0 * finished / vanilla.Count))}% have finished";
        Measure();
        _reframe = true;
        SetCard(CardOf(_selected), false);
        Invalidate();
    }

    void Measure()
    {
        if (_model is not { } model || _spiral is not { } spiral)
            return;
        var top = Math.Min(-8.0, spiral.Top);
        var bottom = Math.Max(8.0, spiral.Bottom);
        for (var i = 0; i < _homes.Length; i++)
        {
            var y = Home(i).Y;
            top = Math.Min(top, y - 4);
            bottom = Math.Max(bottom, y + 4);
        }
        if (model.Percent is not null)
        {
            var y = Home(OwnIndex).Y;
            top = Math.Min(top, y - 4);
            bottom = Math.Max(bottom, y + 4);
        }
        (_top, _bottom) = (top, bottom);
    }

    void Locate()
    {
        var model = _model!;
        var spiral = _spiral!;
        _homes = new Spot[Math.Min(model.Profiles.Count, _seeds.Length)];
        for (var i = 0; i < _homes.Length; i++)
        {
            var (along, across, _, _) = _seeds[i];
            var deviation = i < model.Deviations.Count ? model.Deviations[i] : 0;
            var percent = model.Profiles[i].Percent;
            _homes[i] = spiral.Rank(i) >= 0 ? spiral.Inside(spiral.Rank(i))
                : percent < HeroSpiral.Door ? new Spot(percent + along, -deviation * Lift + across * Jitter)
                : spiral.OnArm(percent + along, deviation, across);
        }
        var own = model.Percent ?? 0;
        _ownHome = spiral.OwnRank >= 0 ? spiral.Inside(spiral.OwnRank)
            : own < HeroSpiral.Door ? new Spot(own + 0.5, -model.OwnDeviation * Lift)
            : spiral.OnArm(own + 0.5, model.OwnDeviation, 0);
    }

    Spot Home(int index) => index == OwnIndex ? _ownHome : _homes[index];

    double PercentOf(int index) => index == OwnIndex ? (_model!.Percent ?? 0) + 0.5
        : _model!.Profiles[index].Percent >= 100 ? 100 : _model.Profiles[index].Percent + _seeds[index].Along;

    bool Falls(int index) => _spiral is { } spiral && (index == OwnIndex ? spiral.OwnRank >= 0 : spiral.Rank(index) >= 0);

    Spot Where(int index, double time) => Falls(index) ? _spiral!.Turned(Home(index), time) : Home(index);

    double Far => _spiral?.Right ?? Least + 1;

    ProfileCard? CardOf(int index) => _model is not { } model ? null
        : index == OwnIndex && model.Own is { } own ? model.Describe(own, true)
        : index >= 0 && index < model.Profiles.Count ? model.Describe(model.Profiles[index], false)
        : null;

    void SetCard(ProfileCard? card, bool fresh)
    {
        _card = card;
        if (fresh)
            _chosenAt = Now;
        ForgetBlocks();
    }

    int CardFull => Math.Min(Width / 2, S(CardWidth));

    int CardSpace => (int)Math.Round(CardFull * Ease(_open));

    Rectangle CurveArea => new(0, 0, Math.Max(1, Width - CardSpace), Height);

    Rectangle CardArea => new(Width - CardSpace, 0, CardFull, Height);

    PointF Screen(Rectangle area, Spot spot) => new((float)(area.Left + area.Width / 2.0 + (spot.X - _cx) * _scale), (float)(area.Top + area.Height / 2.0 + (spot.Y - _cy) * _scale));

    Spot World(Rectangle area, Point point) => new(_cx + (point.X - area.Left - area.Width / 2.0) / _scale, _cy + (point.Y - area.Top - area.Height / 2.0) / _scale);

    (double Width, double Height) Room(Rectangle area) => (Math.Max(1, area.Width - S(Edge) * 2), Math.Max(1, area.Height - S(Headroom) * 2));

    Camera Fit(Rectangle area, double x0, double x1, double y0, double y1)
    {
        var (width, height) = Room(area);
        return new Camera((x0 + x1) / 2, (y0 + y1) / 2, Math.Min(width / Math.Max(0.5, x1 - x0), height / Math.Max(0.5, y1 - y0)));
    }

    Camera Framed(Rectangle area, Framing framing)
    {
        if (framing == Framing.Whole || _model is not { Percent: { } percent } model)
            return Fit(area, Least, Far, _top, _bottom);
        var spiral = _spiral!;
        var low = (double)Math.Min(model.Low, percent);
        var high = Math.Max(model.High, percent) + 1.0;
        var pad = Math.Max(1.5, (high - low) * 0.3);
        var from = low - pad;
        var to = high + pad;
        var x0 = double.MaxValue;
        var x1 = double.MinValue;
        var y0 = double.MaxValue;
        var y1 = double.MinValue;
        void Take(double x, double y)
        {
            (x0, x1) = (Math.Min(x0, x), Math.Max(x1, x));
            (y0, y1) = (Math.Min(y0, y), Math.Max(y1, y));
        }
        if (from < HeroSpiral.Door)
        {
            Take(from, -1);
            Take(Math.Min(to, HeroSpiral.Door), 1);
        }
        if (to > HeroSpiral.Door && from < 100)
        {
            var last = Math.Min(to, 99.999);
            for (var p = Math.Max(from, HeroSpiral.Door); ; p += 0.25)
            {
                var at = spiral.ArmAt(Math.Min(p, last)).At;
                Take(at.X, at.Y);
                if (p >= last)
                    break;
            }
        }
        if (to >= 100)
        {
            Take(spiral.Center.X - spiral.Hole, spiral.Center.Y - spiral.Hole);
            Take(spiral.Center.X + spiral.Hole, spiral.Center.Y + spiral.Hole);
        }
        for (var i = -1; i < _homes.Length; i++)
        {
            var index = i < 0 ? OwnIndex : i;
            var at = PercentOf(index);
            if (at < from || at > to)
                continue;
            var home = Home(index);
            Take(home.X, home.Y);
        }
        (x0, x1, y0, y1) = (x0 - 2, x1 + 2, y0 - 2, y1 + 2);
        if (x1 - x0 < 7)
            (x0, x1) = ((x0 + x1) / 2 - 3.5, (x0 + x1) / 2 + 3.5);
        if (y1 - y0 < 6)
            (y0, y1) = ((y0 + y1) / 2 - 3, (y0 + y1) / 2 + 3);
        return Fit(area, x0, x1, y0, y1);
    }

    double Widest(Rectangle area) => Fit(area, Least, Far, _top, _bottom).Scale * 0.85;

    double Tightest(Rectangle area) => Math.Max(Widest(area), Room(area).Width / Closest);

    void Hold(Rectangle area)
    {
        _aimScale = Math.Clamp(_aimScale, Widest(area), Tightest(area));
        var x = Math.Clamp(_aimX, Least, Far);
        var y = Math.Clamp(_aimY, _top, _bottom);
        if (x != _aimX)
            _velX = 0;
        if (y != _aimY)
            _velY = 0;
        (_aimX, _aimY) = (x, y);
    }

    void Place(Camera camera)
    {
        _skyX -= (camera.X - _cx) * camera.Scale;
        _skyY -= (camera.Y - _cy) * camera.Scale;
        (_cx, _cy, _scale) = (camera.X, camera.Y, camera.Scale);
    }

    void Aim(Camera camera) => (_aimX, _aimY, _aimScale) = (camera.X, camera.Y, camera.Scale);

    void Frame(Rectangle area)
    {
        if (!_reframe || _model is null || Width <= 0 || Height <= 0)
            return;
        _reframe = false;
        if (_framing != Framing.Free)
            Aim(Framed(area, _framing));
        Hold(area);
        if (_framed)
            return;
        _framed = true;
        (_cx, _cy, _scale) = (_aimX, _aimY, _aimScale);
    }

    void Step()
    {
        var now = Now;
        var dt = Math.Clamp(now - _stepAt, 0, 0.05);
        _stepAt = now;
        if (_model is null || Width <= 0 || Height <= 0)
            return;
        var follow = 1 - Math.Pow(0.8, 60 * dt);
        var open = _card is not null ? 1.0 : 0.0;
        _open = Math.Abs(open - _open) < 0.002 ? open : _open + (open - _open) * follow;
        var area = CurveArea;
        if (Waiting)
        {
            if (Playing)
                Script(area, now);
            return;
        }
        Frame(area);
        var gliding = !_pressed && (_velX != 0 || _velY != 0);
        if (gliding)
        {
            _aimX += _velX * dt;
            _aimY += _velY * dt;
            var decay = Math.Pow(Friction, dt);
            _velX *= decay;
            _velY *= decay;
            if (Math.Sqrt(_velX * _velX + _velY * _velY) * _scale < S(12))
                (_velX, _velY) = (0, 0);
        }
        Hold(area);
        Approach(follow, _dragging || gliding);
    }

    void Approach(double follow, bool direct)
    {
        var ratio = _aimScale / _scale;
        var scale = Math.Abs(Math.Log(ratio)) < 0.002 ? _aimScale : _scale * Math.Pow(ratio, follow);
        double x;
        double y;
        if (direct)
            (x, y) = (_aimX, _aimY);
        else if (Math.Abs(_aimScale - _scale) > _scale * 1e-3)
        {
            var px = (_aimX * _aimScale - _cx * _scale) / (_aimScale - _scale);
            var py = (_aimY * _aimScale - _cy * _scale) / (_aimScale - _scale);
            x = px - (px - _cx) * _scale / scale;
            y = py - (py - _cy) * _scale / scale;
        }
        else
        {
            x = _cx + (_aimX - _cx) * follow;
            y = _cy + (_aimY - _cy) * follow;
        }
        if (scale == _aimScale && Math.Abs(_aimX - x) * scale < 0.3 && Math.Abs(_aimY - y) * scale < 0.3)
            (x, y) = (_aimX, _aimY);
        Place(new Camera(x, y, scale));
    }

    static double Ease(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3);

    static double Smooth(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * t * (t * (t * 6 - 15) + 10);
    }

    static Camera Mix(Camera a, Camera b, double k) =>
        new(a.X + (b.X - a.X) * k, a.Y + (b.Y - a.Y) * k, Math.Exp(Math.Log(a.Scale) + (Math.Log(b.Scale) - Math.Log(a.Scale)) * k));

    (Spot At, double Tx, double Ty, double Distance) HeadAt(double since)
    {
        var spiral = _spiral!;
        var u = Math.Clamp((since - Dawn) / (LineEnd - Dawn), 0, 1);
        var from = LineFrom - HeroSpiral.Door;
        var d = from + (spiral.Length - from) * (0.42 * u + 0.58 * u * u * u);
        if (d < 0)
            return (new Spot(HeroSpiral.Door + d, 0), 1, 0, d);
        var (at, angle) = spiral.Along(d);
        return (at, -Math.Sin(angle), Math.Cos(angle), d);
    }

    double Opened(double time) => !Waiting ? 1 : Playing ? Math.Clamp((time - _introAt - LineEnd) / Opening, 0, 1) : 0;

    static double Progress(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 2.6);

    static Spot Bezier(Spot[] p, double u)
    {
        var v = 1 - u;
        var a = v * v * v;
        var b = 3 * v * v * u;
        var c = 3 * v * u * u;
        var d = u * u * u;
        return new Spot(a * p[0].X + b * p[1].X + c * p[2].X + d * p[3].X, a * p[0].Y + b * p[1].Y + c * p[2].Y + d * p[3].Y);
    }

    static Spot Toward(Spot from, Spot to, double share, double turn)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var cos = Math.Cos(turn);
        var sin = Math.Sin(turn);
        return new Spot(from.X + (dx * cos - dy * sin) * share, from.Y + (dx * sin + dy * cos) * share);
    }

    static Spot[] Path(Spot target, Random random)
    {
        if (random.NextDouble() < 0.4)
        {
            var run = 25 + random.NextDouble() * 45;
            return new[] { new Spot(target.X - run, 0), new Spot(target.X - run * 0.35, 0), new Spot(target.X - run * 0.12, target.Y * 0.9), target };
        }
        var angle = random.NextDouble() * Math.PI * 2;
        var reach = 70 + random.NextDouble() * 50;
        var start = new Spot(target.X + Math.Cos(angle) * reach, target.Y + Math.Sin(angle) * reach * 0.6);
        var bend = (random.NextDouble() - 0.5) * 1.6;
        return new[] { start, Toward(start, target, 0.4, bend), Toward(target, start, 0.3, -bend * 0.8), target };
    }

    void Begin(double time)
    {
        var model = _model!;
        var random = new Random(model.Profiles.Count * 31 + 7);
        var count = Math.Min(model.Profiles.Count, _seeds.Length);
        var spread = Math.Clamp(count * 0.025, 1.2, 3.2);
        var order = Enumerable.Range(0, count).OrderBy(_ => random.Next()).ToArray();
        _flights = new Flight[count];
        var last = 0.0;
        for (var k = 0; k < count; k++)
        {
            var i = order[k];
            var launch = Rain + spread * (count == 1 ? 0 : k / (double)(count - 1)) + (random.NextDouble() - 0.5) * 0.12;
            var length = 1.1 + random.NextDouble() * 0.6;
            launch = Math.Max(Rain, launch);
            _flights[i] = new Flight(launch, length, Path(Where(i, time + launch + length), random));
            last = Math.Max(last, _flights[i].Launch + length);
        }
        _ownFlight = null;
        _landAt = -10;
        _introEnd = last + 0.4;
        if (model.Percent is not null)
        {
            var launch = Rain + spread * 0.92;
            var home = Where(OwnIndex, time + launch + Shine);
            var path = new[] { new Spot(home.X - 80, home.Y + 42), new Spot(home.X - 42, home.Y - 34), new Spot(home.X - 12, home.Y - 16), home };
            _ownFlight = new Flight(launch, Shine, path);
            _landAt = time + _ownFlight.Launch + Shine;
            _introEnd = Math.Max(_introEnd, _ownFlight.Launch + Shine + Rest);
        }
        _introAt = time;
        _selected = -1;
        _hover = -1;
        SetCard(null, false);
        _open = 0;
        (_velX, _velY) = (0, 0);
    }

    void Script(Rectangle area, double time)
    {
        var since = time - _introAt;
        var whole = Framed(area, Framing.Whole);
        var close = Room(area).Width / 14;
        var head = HeadAt(since);
        var line = new Camera(head.At.X - 2 * head.Tx, head.At.Y - 2 * head.Ty, close);
        var camera = since < Pull ? line : Mix(line, whole, Smooth((since - Pull) / (LineEnd - Pull)));
        if (_ownFlight is { } flight)
        {
            var into = since - flight.Launch;
            var star = Bezier(flight.Path, Progress(into / flight.Length));
            camera = Mix(camera, new Camera(star.X, star.Y, Room(area).Width / 16), Smooth(into / 0.9));
        }
        Place(camera);
        Aim(camera);
        if (since >= _introEnd)
            Finish(area);
    }

    void Finish(Rectangle area)
    {
        _introDone = true;
        _framed = true;
        _framing = _model?.Percent is null ? Framing.Whole : Framing.Near;
        Aim(Framed(area, _framing));
        Hold(area);
        IntroPlayed?.Invoke();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            _stepAt = Now;
            _tick.Start();
        }
        else
        {
            _tick.Stop();
            if (Playing)
                _introAt = -1;
            _pressed = false;
            _dragging = false;
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _overlay?.Dispose();
        _overlay = null;
        ForgetBlocks();
        _reframe = true;
    }

    [DllImport("gdiplus.dll")]
    static extern int GdipSetSmoothingMode(IntPtr graphics, int mode);

    static unsafe void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_fineFailed)
            return;
        try
        {
            if (NativeGraphics?.GetValue(g) is not Pointer boxed || GdipSetSmoothingMode((IntPtr)Pointer.Unbox(boxed), 5) != 0)
                _fineFailed = true;
        }
        catch (Exception)
        {
            _fineFailed = true;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (_model is not { } model || Width <= 0 || Height <= 0)
        {
            g.Clear(Kit.Body);
            return;
        }
        var time = Now;
        if (Waiting && _introAt < 0 && Visible)
            Begin(time);
        Step();
        var area = CurveArea;
        g.Clear(Deep);
        Smooth(g);
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.CompositingQuality = CompositingQuality.HighSpeed;
        Sky(g, area, time);
        g.SetClip(area);
        Line(g, area, time);
        Hole(g, area, time);
        Ticks(g, area, time);
        Points(g, model, area, time);
        Flourish(g, area, time);
        g.ResetClip();
        if (CardSpace > 0)
            Fade(g, new Rectangle(area.Right - S(70), 0, S(70), Height), Deep, LinearGradientMode.Horizontal, false);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        var overlay = Overlay();
        g.DrawImage(overlay, new Rectangle(0, 0, overlay.Width, overlay.Height));
        g.InterpolationMode = InterpolationMode.Bilinear;
        Corner(g, area, time);
        Seal(g);
        Card(g, CardArea, time);
    }

    void Seal(Graphics g)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var edge = Math.Max(2, S(2));
        using var brush = new SolidBrush(Kit.Body);
        g.FillRectangle(brush, 0, 0, Width, edge);
        g.FillRectangle(brush, 0, 0, edge, Height);
        g.FillRectangle(brush, Width - edge, 0, edge, Height);
        g.FillRectangle(brush, 0, Height - edge, Width, edge);
        g.Restore(state);
    }

    void Corner(Graphics g, Rectangle area, double time)
    {
        var alpha = Ease((Opened(time) - 0.3) / 0.7);
        if (alpha <= 0 || _finished.Length == 0)
            return;
        var title = Label("100%", CornerFont, EmberHot);
        var line = Label(_finished, SmallFont, Kit.Faint);
        var right = area.Right - S(24);
        var top = S(16);
        Faded(g, title, right - title.Width, top, alpha);
        Faded(g, line, right - line.Width, top + title.Height, alpha);
    }

    Bitmap Overlay()
    {
        if (_overlay is { } kept)
            return kept;
        var bitmap = new Bitmap(Math.Max(1, Width), Math.Max(1, Height), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            var side = Math.Min(S(90), Width / 4);
            var top = Math.Min(S(56), Height / 4);
            Fade(g, new Rectangle(0, 0, side, Height), Kit.Body, LinearGradientMode.Horizontal, true);
            Fade(g, new Rectangle(Width - side, 0, side, Height), Kit.Body, LinearGradientMode.Horizontal, false);
            Fade(g, new Rectangle(0, 0, Width, top), Kit.Body, LinearGradientMode.Vertical, true);
            Fade(g, new Rectangle(0, Height - top, Width, top), Kit.Body, LinearGradientMode.Vertical, false);
        }
        return _overlay = bitmap;
    }

    void Sky(Graphics g, Rectangle area, double time)
    {
        var dawn = !Waiting ? 1 : Playing ? Ease((time - _introAt) / 1.2) : 0;
        if (dawn <= 0)
            return;
        using var brush = new SolidBrush(Kit.Muted);
        using var arc = new Pen(Kit.Muted, 1) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        var open = _spiral is not null ? Ease(Opened(time)) : 0;
        var c = open > 0 ? Screen(area, _spiral!.Center) : PointF.Empty;
        var rh = open > 0 ? (float)(_spiral!.Hole * _scale * open) : 0;
        var lens = rh >= 2;
        var einstein = rh * 1.45;
        foreach (var (x, y, size, phase) in _stars)
        {
            var alpha = (50 + 70 * (0.5 + 0.5 * Math.Sin(time * 0.8 + phase))) * dawn;
            var depth = 0.03 + 0.07 * (size - 0.6) / 1.2;
            var sx = Wrap(x * Width + _skyX * depth + time * S(4) * size, Width);
            var sy = Wrap(y * Height + _skyY * depth, Height);
            var r = S(1) * size * 0.8f;
            if (lens)
            {
                Lensed(g, brush, arc, c, rh, einstein, sx, sy, r, alpha);
                continue;
            }
            brush.Color = Color.FromArgb(Math.Clamp((int)alpha, 0, 255), Kit.Muted);
            g.FillEllipse(brush, (float)sx - r, (float)sy - r, r * 2, r * 2);
        }
        if (!Playing)
            return;
        var since = time - _introAt;
        var near = Math.Min(dawn, 1 - Ease((since - Pull) / (LineEnd - Pull)));
        if (near <= 0)
            return;
        var head = HeadAt(since);
        var at = Screen(area, head.At);
        var margin = S(20);
        foreach (var (x, y, size, depth) in _near)
        {
            var sx = (float)(Wrap(x * (Width + margin * 2) + _skyX * depth, Width + margin * 2) - margin);
            var sy = (float)(Wrap(y * (Height + margin * 2) + _skyY * depth, Height + margin * 2) - margin);
            var behind = -((sx - at.X) * head.Tx + (sy - at.Y) * head.Ty);
            var across = (sx - at.X) * -head.Ty + (sy - at.Y) * head.Tx;
            var lit = since >= Dawn && behind >= 0 && behind < S(Glint) ? (1 - behind / S(Glint)) * Math.Max(0, 1 - Math.Abs(across) / S(Glint)) : 0;
            var r = S(1) * size * (1.1f + (float)lit * 1.8f);
            var tint = Lerp(Kit.Text, EmberHot, lit);
            brush.Color = Color.FromArgb((int)((26 + 90 * lit) * near), tint);
            g.FillEllipse(brush, sx - r * 3, sy - r * 3, r * 6, r * 6);
            brush.Color = Color.FromArgb((int)((170 + 85 * lit) * near), tint);
            g.FillEllipse(brush, sx - r, sy - r, r * 2, r * 2);
        }
    }

    Bitmap Label(string text, Font font, Color colour)
    {
        var key = (text, colour.ToArgb());
        if (_labels.TryGetValue(key, out var kept))
            return kept;
        var size = Kit.MeasureText(text, font, Size.Empty, Single);
        var bitmap = new Bitmap(Math.Max(1, size.Width + S(4)), Math.Max(1, size.Height), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Kit.IsGameFace(font) ? Color.Transparent : Deep);
            Kit.DrawText(g, text, font, new Rectangle(0, 0, bitmap.Width, bitmap.Height), colour, Single);
        }
        return _labels[key] = bitmap;
    }

    void Line(Graphics g, Rectangle area, double time)
    {
        if (Waiting && !Playing)
            return;
        var y = Screen(area, new Spot(0, 0)).Y;
        var right = Math.Min(Screen(area, new Spot(HeroSpiral.Door, 0)).X, area.Right + S(40));
        var reach = double.MaxValue;
        PointF? head = null;
        if (Playing)
        {
            var since = time - _introAt;
            if (since < Dawn)
                return;
            var front = HeadAt(since);
            reach = front.Distance;
            if (since < LineEnd)
                head = Screen(area, front.At);
            if (reach < 0)
                right = Math.Min(right, Screen(area, front.At).X);
        }
        Beam(g, area.Left, right, y);
        if (reach > 0)
            Arm(g, area, reach);
        if (!Waiting)
            Fall(g, area, time);
        if (head is { } p)
        {
            var pulse = 0.5 + 0.5 * Math.Sin(time * 9);
            Halo(g, p, S(230), Ember, 0.8);
            Halo(g, p, S(84), EmberHot, 0.8 + 0.2 * pulse);
            Orb(g, p, S(26));
        }
    }

    void Arm(Graphics g, Rectangle area, double reach)
    {
        var spiral = _spiral!;
        var view = Rectangle.Inflate(area, S(60), S(60));
        var gap = Math.Max(2f, S(2));
        var whole = reach >= spiral.Length;
        var path = new List<(PointF At, float Fade)>();
        for (var k = 0; k < spiral.Count; k++)
        {
            var last = k == spiral.Count - 1 || spiral.LengthAt(k) >= reach;
            var spot = last && spiral.LengthAt(k) > reach ? spiral.Along(reach).At : spiral.Point(k);
            Keep(path, Screen(area, spot), (float)spiral.Fade(spot), gap, last && !whole);
            if (last)
                break;
        }
        if (whole)
            for (var k = 1; k < spiral.TailCount; k++)
            {
                var spot = spiral.TailPoint(k);
                Keep(path, Screen(area, spot), (float)spiral.Fade(spot), gap, k == spiral.TailCount - 1);
            }
        var chunks = new List<(List<PointF> Points, int Level)>();
        List<PointF>? chunk = null;
        var level = -1;
        for (var i = 1; i < path.Count; i++)
        {
            var (a, fa) = path[i - 1];
            var (b, fb) = path[i];
            var box = Rectangle.FromLTRB((int)Math.Floor(Math.Min(a.X, b.X)), (int)Math.Floor(Math.Min(a.Y, b.Y)), (int)Math.Ceiling(Math.Max(a.X, b.X)) + 1, (int)Math.Ceiling(Math.Max(a.Y, b.Y)) + 1);
            var l = (int)Math.Round((fa + fb) / 2 * FadeLevels);
            if (l <= 0 || !view.IntersectsWith(box))
            {
                chunk = null;
                continue;
            }
            if (chunk is null || l != level)
            {
                chunk = new List<PointF> { a };
                chunks.Add((chunk, l));
                level = l;
            }
            chunk.Add(b);
        }
        var layers = new (float Width, int Alpha, Color Tint)[]
        {
            (S(26), 14, Ember),
            (S(12), 38, Ember),
            (Math.Max(2f, S(3)), 95, Ember),
            (Math.Max(1f, S(1) * 1.2f), 215, EmberHot)
        };
        using var pen = new Pen(Color.Transparent, 1) { LineJoin = LineJoin.Round, StartCap = LineCap.Flat, EndCap = LineCap.Flat };
        foreach (var (width, alpha, tint) in layers)
            foreach (var (points, l) in chunks)
            {
                var f = l / (float)FadeLevels;
                var a = (int)Math.Round(alpha * f * f);
                if (a <= 0 || points.Count < 2)
                    continue;
                pen.Color = Color.FromArgb(a, tint);
                pen.Width = Math.Max(0.6f, width * (0.3f + 0.7f * f));
                g.DrawLines(pen, points.ToArray());
            }
    }

    void Fall(Graphics g, Rectangle area, double time)
    {
        var spiral = _spiral!;
        var total = spiral.Length + spiral.TailLength;
        using var brush = new SolidBrush(EmberHot);
        for (var i = 0; i < Motes; i++)
        {
            var f = Wrap(time / Infall + i / (double)Motes, 1);
            var distance = f * f * 0.35 * total + f * 0.65 * total;
            var spot = distance <= spiral.Length ? spiral.Along(distance).At : spiral.InTail(distance - spiral.Length);
            var p = Screen(area, spot);
            if (!area.Contains(Point.Round(p)))
                continue;
            var fade = spiral.Fade(spot);
            var r = S(1) * (float)((1.4 + 1.6 * f) * (0.4 + 0.6 * fade));
            var a = (int)(255 * (0.25 + 0.5 * f) * fade);
            if (a <= 0)
                continue;
            brush.Color = Color.FromArgb(a, EmberHot);
            g.FillEllipse(brush, p.X - r, p.Y - r, r * 2, r * 2);
        }
    }

    void Hole(Graphics g, Rectangle area, double time)
    {
        if (_spiral is not { } spiral)
            return;
        var open = Opened(time);
        if (open <= 0)
            return;
        var c = Screen(area, spiral.Center);
        var full = (float)(spiral.Hole * _scale);
        if (Playing && open < 1)
        {
            var flare = 1 - Ease(open);
            Glow(g, area, _flare ??= MakeHalo(GlowSprite, EmberHot), c, full * 4, flare);
            Bloom(g, c, open, Ember, EmberHot, Math.Max(S(90), full * 3));
        }
        var rh = full * (float)Ease(open);
        if (rh < 0.5f)
            return;
        if (Within(c, rh * 0.7f, area))
        {
            using var dark = new SolidBrush(Color.FromArgb((int)(251 * open), 0, 0, 0));
            g.FillRectangle(dark, area);
            return;
        }
        Glow(g, area, _accretion ??= MakeAccretion(GlowSprite), c, rh * 2.3f, open);
        Turn(g, area, _swirlFar ??= MakeSwirl(SwirlSprite, 2.8, 1.02, 1.5, 2.8, 7, 0.34), c, rh * 2.8f, time * 0.11, open);
        Turn(g, area, _swirlNear ??= MakeSwirl(SwirlSprite, 1.9, 0.95, 1.14, 1.9, 3, 0.5), c, rh * 1.9f, time * 0.33 + 1.3, open);
        Glow(g, area, _shadow ??= MakeShadow(GlowSprite), c, rh * 1.1f, open);
        Ring(g, area, c, rh, time, open);
    }

    internal static double Rim(double angle) => 1 - 0.07 * Math.Pow(Math.Max(0, Math.Cos(angle - Facing)), 3);

    void Ring(Graphics g, Rectangle area, PointF c, float rh, double time, double open)
    {
        var nx = Math.Clamp(c.X, area.Left, area.Right) - c.X;
        var ny = Math.Clamp(c.Y, area.Top, area.Bottom) - c.Y;
        var reach = rh * 1.3f;
        if (nx * nx + ny * ny > reach * reach || Within(c, rh * 0.9f, area))
            return;
        var inner = new PointF[RingPoints + 1];
        var outer = new PointF[RingPoints + 1];
        var lit = new float[RingPoints + 1];
        for (var k = 0; k <= RingPoints; k++)
        {
            var a = k * Math.PI * 2 / RingPoints;
            var rim = Rim(a);
            var r = rh * (1.035 * rim + 0.022 * Math.Sin(3 * a + 1.1 * time) + 0.014 * Math.Sin(5 * a - 1.9 * time + 1) + 0.008 * Math.Sin(11 * a + 3.1 * time + 2));
            var r2 = rh * (1.12 * rim + 0.016 * Math.Sin(4 * a - 0.8 * time + 2) + 0.011 * Math.Sin(7 * a + 2.3 * time));
            inner[k] = new PointF(c.X + (float)(r * Math.Cos(a)), c.Y + (float)(r * Math.Sin(a)));
            outer[k] = new PointF(c.X + (float)(r2 * Math.Cos(a)), c.Y + (float)(r2 * Math.Sin(a)));
            var beam = 0.5 + 0.5 * Math.Cos(a - Facing);
            var shimmer = 0.8 + 0.2 * Math.Sin(7 * a - 2.3 * time + 0.5 * Math.Sin(3 * a + time));
            var spot = Wrap(a - 0.5 * time, Math.PI * 2);
            var near = Math.Min(spot, Math.PI * 2 - spot);
            lit[k] = (float)Math.Clamp((0.16 + 0.84 * beam * beam) * shimmer + 0.6 * Math.Exp(-near * near / 0.05), 0, 1.25);
        }
        var view = Rectangle.Inflate(area, S(10), S(10));
        using var pen = new Pen(Color.Transparent, 1) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        var layers = new (PointF[] Points, float Width, double Alpha, Color Tint)[]
        {
            (outer, Math.Max(1f, S(1) * 1f), 0.3, Ember),
            (inner, S(8), 0.1, Ember),
            (inner, S(3), 0.38, Ember),
            (inner, Math.Max(1f, S(1) * 1.4f), 0.95, EmberHot)
        };
        foreach (var (points, width, alpha, tint) in layers)
            for (var k = 0; k < RingPoints; k += RingRun)
            {
                var run = points[k..Math.Min(RingPoints + 1, k + RingRun + 1)];
                var left = run.Min(p => p.X);
                var top = run.Min(p => p.Y);
                var box = Rectangle.FromLTRB((int)left, (int)top, (int)run.Max(p => p.X) + 1, (int)run.Max(p => p.Y) + 1);
                if (!view.IntersectsWith(box))
                    continue;
                var b = (lit[k] + lit[Math.Min(RingPoints, k + RingRun)]) / 2;
                pen.Color = Color.FromArgb((int)Math.Clamp(255 * alpha * Math.Min(1, b) * open, 0, 255), tint);
                pen.Width = width * (0.6f + 0.5f * b);
                g.DrawLines(pen, run);
            }
    }

    void Beam(Graphics g, float left, float right, float y)
    {
        if (right <= left)
            return;
        var glow = S(30);
        var box = new RectangleF(left, y - glow / 2f, right - left, glow);
        using (var brush = new LinearGradientBrush(new RectangleF(box.X, box.Y - 1, box.Width, box.Height + 2), Color.Transparent, Color.Transparent, LinearGradientMode.Vertical))
        {
            brush.InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.FromArgb(0, Ember), Color.FromArgb(8, Ember), Color.FromArgb(26, Ember), Color.FromArgb(62, Ember), Color.FromArgb(26, Ember), Color.FromArgb(8, Ember), Color.FromArgb(0, Ember) },
                Positions = new[] { 0f, 0.2f, 0.36f, 0.5f, 0.64f, 0.8f, 1f }
            };
            g.FillRectangle(brush, box);
        }
        var mid = Math.Max(2f, S(3));
        using (var brush = new SolidBrush(Color.FromArgb(95, Ember)))
            g.FillRectangle(brush, left, y - mid / 2, right - left, mid);
        var core = Math.Max(1f, S(1) * 1.2f);
        using (var brush = new SolidBrush(Color.FromArgb(215, EmberHot)))
            g.FillRectangle(brush, left, y - core / 2, right - left, core);
    }

    void Ticks(Graphics g, Rectangle area, double time)
    {
        double zero = 1;
        double door = 1;
        double others = 1;
        var reach = double.MaxValue;
        if (Waiting)
        {
            if (!Playing)
                return;
            var since = time - _introAt;
            zero = Ease((since - Reveal) / 0.5);
            door = Ease((since - Reveal - 0.35) / 0.5);
            others = Ease((since - Reveal - 0.8) / 0.8);
            reach = HeadAt(since).Distance;
            if (zero <= 0)
                return;
        }
        var y = Screen(area, new Spot(0, 0)).Y;
        var left = World(area, new Point(area.Left, 0)).X;
        var right = World(area, new Point(area.Right, 0)).X;
        var step = new[] { 1, 2, 5, 10, 20, 25, 50 }.FirstOrDefault(s => s * _scale >= S(80), 50);
        if (others > 0)
        {
            var font = SmallFont;
            using var pen = new Pen(Color.FromArgb((int)(70 * others), Kit.Faint));
            var first = (int)Math.Ceiling(Math.Max(1, left) / step) * step;
            for (var v = first; v < HeroSpiral.Door && v <= right; v += step)
            {
                var x = Screen(area, new Spot(v, 0)).X;
                var label = Label($"{v}%", font, Color.FromArgb(170, Kit.Faint));
                Faded(g, label, x - label.Width / 2f, y + S(18), others);
                g.DrawLine(pen, x, y + S(8), x, y + S(13));
            }
        }
        End(g, area, 0, y, zero, time - _introAt - Reveal);
        if (reach >= 0)
            End(g, area, (int)HeroSpiral.Door, y, door, time - _introAt - Reveal - 0.35);
        if (others > 0)
            Marks(g, area, y, others, reach);
    }

    void Marks(Graphics g, Rectangle area, float y, double alpha, double reach)
    {
        var spiral = _spiral!;
        var view = Rectangle.Inflate(area, S(40), S(40));
        var font = SmallFont;
        var doorLabel = Label($"{(int)HeroSpiral.Door}%", EndFont, Kit.Rim);
        var drawn = new List<PointF> { new(Screen(area, new Spot(HeroSpiral.Door, 0)).X, y + S(18) + doorLabel.Height / 2f) };
        using var pen = new Pen(Color.FromArgb((int)(115 * alpha), Kit.Faint));
        foreach (var v in ArmTicks)
        {
            if (spiral.Distance(v) > reach)
                continue;
            var (at, angle) = spiral.ArmAt(v);
            var p = Screen(area, at);
            if (!view.Contains(Point.Round(p)))
                continue;
            var nx = (float)Math.Cos(angle);
            var ny = (float)Math.Sin(angle);
            g.DrawLine(pen, p.X + nx * S(8), p.Y + ny * S(8), p.X + nx * S(12), p.Y + ny * S(12));
            var spot = new PointF(p.X + nx * S(21), p.Y + ny * S(21));
            var near = (float)S(32) * S(32);
            if (drawn.Any(q => (q.X - spot.X) * (q.X - spot.X) + (q.Y - spot.Y) * (q.Y - spot.Y) < near))
                continue;
            drawn.Add(spot);
            var label = Label($"{v}%", font, Kit.Rim);
            Faded(g, label, spot.X - label.Width / 2f, spot.Y - label.Height / 2f, alpha);
        }
    }

    void End(Graphics g, Rectangle area, int value, float y, double alpha, double since)
    {
        if (alpha <= 0)
            return;
        var x = Screen(area, new Spot(value, 0)).X;
        if (x < area.Left - S(60) || x > area.Right + S(60))
            return;
        if (Playing && since < 1.2)
        {
            var flare = 1 - Ease(since / 1.2);
            Halo(g, new PointF(x, y), S(150), Ember, 0.8 * flare);
            Spark(g, new PointF(x, y), S(26) + (float)(S(40) * flare), Ember, EmberHot, value == 0 ? 2 : 3);
        }
        using (var pen = new Pen(Color.FromArgb((int)(200 * alpha), EmberHot), Math.Max(1f, S(1) * 1.4f)))
            g.DrawLine(pen, x, y - S(7), x, y + S(13));
        var label = Label($"{value}%", EndFont, Kit.Rim);
        Faded(g, label, x - label.Width / 2f, y + S(18), alpha);
    }

    PointF Placed(Rectangle area, int index, double time)
    {
        var at = Screen(area, Where(index, time));
        var phase = index == OwnIndex ? 0 : _seeds[index].Phase;
        return new PointF(at.X, at.Y + (float)Math.Sin(time * 0.9 + phase) * S(2));
    }

    PointF Fly(Graphics g, Rectangle area, Flight flight, double t, Color tint, Color hot, float size, float width, int variant)
    {
        var trail = new List<PointF>(Samples);
        for (var k = 0; k < Samples; k++)
        {
            var at = t - k * Trail / flight.Length;
            trail.Add(Screen(area, Bezier(flight.Path, Progress(Math.Max(0, at)))));
            if (at <= 0)
                break;
        }
        Comet(g, trail, tint, hot, width);
        Spark(g, trail[0], size, tint, hot, variant);
        return trail[0];
    }

    void Points(Graphics g, HeroCurveModel model, Rectangle area, double time)
    {
        _placed.Clear();
        if (Waiting && !Playing)
            return;
        var playing = Playing;
        var since = time - _chosenAt;
        var view = Rectangle.Inflate(area, S(90), S(90));
        for (var i = 0; i < _homes.Length; i++)
        {
            var (_, _, phase, variant) = _seeds[i];
            var mark = model.Profiles[i].Mark;
            var falls = mark == RunMark.None && Falls(i);
            var (tint, hot) = mark switch
            {
                RunMark.Seeded => (Seed, SeedHot),
                RunMark.Modded => (Mod, ModHot),
                _ => falls ? (Red, RedHot) : (Ember, EmberHot)
            };
            var landed = double.MaxValue;
            if (playing && i < _flights.Length)
            {
                var flight = _flights[i];
                var t = (time - _introAt - flight.Launch) / flight.Length;
                if (t < 0)
                    continue;
                if (t < 1)
                {
                    Fly(g, area, flight, t, tint, hot, S(30), S(3), variant);
                    continue;
                }
                landed = (t - 1) * flight.Length;
            }
            var p = Placed(area, i, time);
            if (!view.Contains(Point.Round(p)))
                continue;
            if (!playing)
                _placed.Add((p, i));
            var profile = model.Profiles[i];
            var standout = profile.Fast.Count + profile.Rare.Count + profile.Standout.Count;
            var size = i == _selected || i == _hover ? 58 : standout >= 3 ? 38 : standout > 0 ? 30 : 22;
            var twinkle = 1f + 0.16f * (float)Math.Sin(time * (1.3 + variant * 0.25) + phase);
            if (i == _selected && since < Burst)
                twinkle *= 1f + 0.9f * (float)(1 - Ease(since / Burst));
            if (landed < Landing)
                twinkle *= 1f + 1.3f * (float)(1 - Ease(landed / Landing));
            Spark(g, p, S(size) * twinkle * (falls ? 0.55f : 1f), tint, hot, variant);
        }
        if (model.Percent is not null)
            Own(g, area, time, since, view);
    }

    void Own(Graphics g, Rectangle area, double time, double since, Rectangle view)
    {
        var playing = Playing;
        if (playing)
        {
            if (_ownFlight is not { } flight)
                return;
            var t = (time - _introAt - flight.Launch) / flight.Length;
            if (t < 0)
                return;
            if (t < 1)
            {
                var glow = (float)(0.5 + 0.5 * Math.Sin(time * 7));
                var head = Fly(g, area, flight, t, Kit.Leaf, LeafHot, S(96) * (0.94f + glow * 0.12f), S(7), 1);
                Halo(g, head, S(300), Kit.Leaf, 0.5 + 0.15 * glow);
                return;
            }
        }
        var p = Placed(area, OwnIndex, time);
        if (!view.Contains(Point.Round(p)))
            return;
        if (!playing)
            _placed.Add((p, OwnIndex));
        var pulse = (float)(0.5 + 0.5 * Math.Sin(time * 2.2));
        var size = S(_selected == OwnIndex || _hover == OwnIndex ? 76 : 64) * (0.92f + pulse * 0.16f);
        if (_selected == OwnIndex && since < Burst)
            size *= 1f + 0.7f * (float)(1 - Ease(since / Burst));
        if (Falls(OwnIndex))
            size *= 0.8f;
        var landed = time - _landAt;
        if (landed >= 0 && landed < 1.6)
        {
            var fade = 1 - Ease(landed / 1.6);
            Halo(g, p, S(300) * (float)(0.6 + 0.4 * fade), Kit.Leaf, 0.6 * fade);
            Bloom(g, p, landed / 1.1, Kit.Leaf, LeafHot, S(150));
            size *= 1f + 0.5f * (float)fade;
        }
        Spark(g, p, size, Kit.Leaf, LeafHot, 1);
        var label = Label("You", StrongFont, Kit.Leaf);
        Faded(g, label, p.X - label.Width / 2f, p.Y - S(26) - label.Height, landed >= 0 && landed < 1.2 ? Ease((landed - 0.25) / 0.6) : 1);
    }

    void Flourish(Graphics g, Rectangle area, double time)
    {
        if (_selected == -1 || _model is null || Waiting)
            return;
        var own = _selected == OwnIndex;
        if (!own && _selected >= _homes.Length)
            return;
        var p = Placed(area, _selected, time);
        var ring = S(own ? 17 : 14) + (float)Math.Sin(time * 3) * S(1);
        using (var pen = new Pen(Color.FromArgb(own ? 170 : 190, own ? Kit.Leaf : Kit.Text), Math.Max(1f, S(1) * 1.3f)))
            g.DrawEllipse(pen, p.X - ring, p.Y - ring, ring * 2, ring * 2);
        Bloom(g, p, (time - _chosenAt) / Burst, own ? Kit.Leaf : Kit.Gold, own ? LeafHot : EmberHot, S(90));
    }

    void Bloom(Graphics g, PointF p, double progress, Color tint, Color hot, float reach)
    {
        if (progress < 0 || progress >= 1)
            return;
        var e = Ease(progress);
        var wave = S(12) + (float)(e * reach);
        using (var pen = new Pen(Color.FromArgb((int)(200 * (1 - e)), tint), Math.Max(1f, S(3) * (float)(1 - e))))
            g.DrawEllipse(pen, p.X - wave, p.Y - wave, wave * 2, wave * 2);
        using var brush = new SolidBrush(Color.FromArgb((int)(230 * (1 - e)), hot));
        foreach (var (angle, speed, size) in _embers)
        {
            var distance = (float)(e * reach * 0.78 * speed);
            var dot = Math.Max(1f, S(3) * size * (float)(1 - e * 0.7));
            g.FillEllipse(brush, p.X + (float)Math.Cos(angle) * distance - dot / 2, p.Y + (float)Math.Sin(angle) * distance - dot / 2, dot, dot);
        }
    }

    void Spark(Graphics g, PointF p, float size, Color tint, Color hot, int variant)
    {
        var key = (Quantize(size), tint.ToArgb(), variant);
        if (!_sparks.TryGetValue(key, out var sprite))
        {
            if (_sparks.Count >= SparkCache)
                ForgetSparks();
            _sparks[key] = sprite = MakeSpark(key.Item1, tint, hot, variant);
        }
        g.DrawImage(sprite, p.X - sprite.Width / 2f, p.Y - sprite.Height / 2f, sprite.Width, sprite.Height);
    }

    void Halo(Graphics g, PointF p, float size, Color tint, double alpha)
    {
        if (alpha <= 0.01)
            return;
        var key = (Math.Max(8, (int)Math.Round(size / 8) * 8), tint.ToArgb());
        if (!_halos.TryGetValue(key, out var sprite))
            _halos[key] = sprite = MakeHalo(key.Item1, tint);
        var box = new RectangleF(p.X - sprite.Width / 2f, p.Y - sprite.Height / 2f, sprite.Width, sprite.Height);
        if (alpha >= 0.99)
        {
            g.DrawImage(sprite, box);
            return;
        }
        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix { Matrix33 = (float)Math.Min(1, alpha) });
        g.DrawImage(sprite, Rectangle.Round(box), 0, 0, sprite.Width, sprite.Height, GraphicsUnit.Pixel, attributes);
    }

    void Orb(Graphics g, PointF p, int size)
    {
        if (!_orbs.TryGetValue(size, out var sprite))
            _orbs[size] = sprite = MakeOrb(size);
        g.DrawImage(sprite, p.X - sprite.Width / 2f, p.Y - sprite.Height / 2f, sprite.Width, sprite.Height);
    }

    void ForgetBlocks()
    {
        foreach (var (image, _) in _blocks)
            image.Dispose();
        _blocks.Clear();
        _blocksFor = Size.Empty;
    }

    void ForgetSparks()
    {
        foreach (var sprite in _sparks.Values)
            sprite.Dispose();
        _sparks.Clear();
    }

    void Forget()
    {
        ForgetSparks();
        foreach (var halo in _halos.Values)
            halo.Dispose();
        _halos.Clear();
        foreach (var orb in _orbs.Values)
            orb.Dispose();
        _orbs.Clear();
        foreach (var label in _labels.Values)
            label.Dispose();
        _labels.Clear();
        _overlay?.Dispose();
        _overlay = null;
        _accretion?.Dispose();
        _accretion = null;
        _flare?.Dispose();
        _flare = null;
        _shadow?.Dispose();
        _shadow = null;
        _swirlNear?.Dispose();
        _swirlNear = null;
        _swirlFar?.Dispose();
        _swirlFar = null;
        ForgetBlocks();
    }

    int Runs(Graphics? g, IReadOnlyList<(string Text, bool Strong)> runs, int x, int y, int width, Color plain)
    {
        var regular = BodyFont;
        var bold = StrongFont;
        var space = Math.Max(1, Kit.MeasureText("x x", regular, Size.Empty, Single).Width - Kit.MeasureText("xx", regular, Size.Empty, Single).Width);
        var line = Math.Max(regular.Height, bold.Height) + S(3);
        var cx = 0;
        var cy = 0;
        var spaced = false;
        foreach (var (text, strong) in runs)
        {
            var font = strong ? bold : regular;
            var words = text.Split(' ');
            for (var i = 0; i < words.Length; i++)
            {
                if (i > 0)
                    spaced = true;
                if (words[i].Length == 0)
                    continue;
                var w = Kit.MeasureText(words[i], font, Size.Empty, Single).Width;
                var lead = spaced && cx > 0 ? space : 0;
                if (cx > 0 && cx + lead + w > width)
                {
                    cx = 0;
                    cy += line;
                    lead = 0;
                }
                if (g is not null)
                    Kit.DrawText(g, words[i], font, new Rectangle(x + cx + lead, y + cy, w + S(4), line), strong ? Kit.Text : plain, Single | TextFormatFlags.VerticalCenter);
                cx += lead + w;
                spaced = false;
            }
        }
        return cy + line;
    }

    void Card(Graphics g, Rectangle area, double time)
    {
        if (_card is not { } card || area.Width <= 0 || area.Height <= 0 || _open <= 0.01)
            return;
        var pad = S(Pad);
        var inner = Math.Max(1, area.Width - pad * 2);
        var size = new Size(inner, Height);
        if (_blocksFor != size || _blocks.Count == 0)
        {
            ForgetBlocks();
            _blocksFor = size;
            Lay(card, inner, 0, _blocks);
        }
        var height = _blocks.Count == 0 ? 0 : _blocks[^1].Y + _blocks[^1].Image.Height;
        var top = area.Top + Math.Max(pad, (area.Height - height) / 2);
        var since = time - _chosenAt;
        var own = _selected == OwnIndex;
        using var attributes = new ImageAttributes();
        for (var i = 0; i < _blocks.Count; i++)
        {
            var (image, y) = _blocks[i];
            var e = Ease((since - i * Stagger) / Entrance);
            if (e <= 0)
                continue;
            var x = area.Left + pad + (int)Math.Round((1 - e) * S(48));
            var box = new Rectangle(x, top + y, image.Width, image.Height);
            if (e >= 1)
            {
                g.DrawImage(image, box);
                continue;
            }
            attributes.SetColorMatrix(new ColorMatrix { Matrix33 = (float)e });
            g.DrawImage(image, box, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
        }
        if (_blocks.Count > 1)
        {
            var sweep = Ease((since - Stagger) / (Entrance * 1.6));
            var ruleY = top + _blocks[1].Y - S(4);
            var length = (int)(inner * 0.6 * sweep);
            if (length > 0)
            {
                var rule = new Rectangle(area.Left + pad, ruleY, length, Math.Max(1, S(2)));
                using var brush = new LinearGradientBrush(Rectangle.Inflate(rule, 1, 0), own ? Kit.Leaf : Kit.Gold, Color.FromArgb(0, own ? Kit.Leaf : Kit.Gold), LinearGradientMode.Horizontal);
                g.FillRectangle(brush, rule);
            }
        }
    }

    Bitmap Block(int width, int height, Action<Graphics> draw)
    {
        var bitmap = new Bitmap(Math.Max(1, width), Math.Max(1, height), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Kit.IsGameFace(BodyFont) ? Color.Transparent : Deep);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        draw(g);
        return bitmap;
    }

    int Lay(ProfileCard card, int width, int y, List<(Bitmap Image, int Y)>? blocks)
    {
        var start = y;
        var over = OverFont;
        var own = _selected == OwnIndex;
        void Add(int height, Action<Graphics> draw)
        {
            if (blocks is not null && height > 0)
                blocks.Add((Block(width, height, draw), y));
        }
        var overHeight = over.Height;
        Add(overHeight, b => Kit.DrawText(b, card.Over.ToUpperInvariant(), over, new Rectangle(0, 0, width, overHeight), own ? Kit.Leaf : Kit.Rim, Single));
        y += overHeight + S(10);
        var titleHeight = Kit.MeasureText(card.Title, TitleFont, new Size(width, 0), Wrapping).Height;
        Add(titleHeight, b => Kit.DrawText(b, card.Title, TitleFont, new Rectangle(0, 0, width, titleHeight), Kit.Text, Wrapping));
        y += titleHeight + S(12);
        if (card.Lines.Count == 0)
        {
            var quiet = "Nothing in it stands far from the heroes around it.";
            var quietHeight = Kit.MeasureText(quiet, BodyFont, new Size(width, 0), Wrapping).Height;
            Add(quietHeight, b => Kit.DrawText(b, quiet, BodyFont, new Rectangle(0, 0, width, quietHeight), Kit.Muted, Wrapping));
            y += quietHeight + S(8);
        }
        foreach (var line in card.Lines)
        {
            var lineHeight = Runs(null, line, S(16), 0, width - S(16), Kit.Muted);
            Add(lineHeight, b =>
            {
                var dot = S(6);
                using var brush = new SolidBrush(own ? Kit.Leaf : Kit.Gold);
                b.FillEllipse(brush, S(1), (BodyFont.Height + S(3) - dot) / 2f, dot, dot);
                Runs(b, line, S(16), 0, width - S(16), Kit.Muted);
            });
            y += lineHeight + S(6);
        }
        if (card.Counts.Count > 0)
        {
            y += S(6);
            var countsHeight = Counts(null, card.Counts, 0, 0, width);
            Add(countsHeight, b => Counts(b, card.Counts, 0, 0, width));
            y += countsHeight;
        }
        return y - start + S(4);
    }

    int Counts(Graphics? g, IReadOnlyList<ProfileCount> counts, int x, int y, int width)
    {
        var font = StrongFont;
        var icon = S(26);
        var height = Math.Max(icon, font.Height);
        var cx = 0;
        var cy = 0;
        var art = Kit.Art;
        foreach (var count in counts)
        {
            var text = count.Count.ToString("#,0", CultureInfo.CurrentCulture);
            var bitmap = Kit.Piece(art, count.Marker);
            var label = bitmap is null ? $"{text} {count.Noun}" : text;
            var w = (bitmap is null ? 0 : icon + S(4)) + Kit.MeasureText(label, font, Size.Empty, Single).Width + S(18);
            if (cx > 0 && cx + w > width)
            {
                cx = 0;
                cy += height + S(6);
            }
            if (g is not null)
            {
                var left = x + cx;
                if (bitmap is not null)
                {
                    var source = Kit.Opaque(art, count.Marker);
                    if (source.IsEmpty)
                        source = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
                    var scale = Math.Min(icon / (float)source.Width, icon / (float)source.Height);
                    var dw = source.Width * scale;
                    var dh = source.Height * scale;
                    var state = g.Save();
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(bitmap, new RectangleF(left + (icon - dw) / 2, y + cy + (height - dh) / 2, dw, dh), source, GraphicsUnit.Pixel);
                    g.Restore(state);
                    left += icon + S(4);
                }
                Kit.DrawText(g, label, font, new Rectangle(left, y + cy, width, height), Kit.Text, Single | TextFormatFlags.VerticalCenter);
            }
            cx += w;
        }
        return cy + height;
    }

    int HitAt(Point point)
    {
        var best = -1;
        var reach = (float)S(11) * S(11);
        foreach (var (at, index) in _placed)
        {
            var dx = at.X - point.X;
            var dy = at.Y - point.Y;
            var d = dx * dx + dy * dy;
            if (d <= reach)
            {
                reach = d;
                best = index;
            }
        }
        return best;
    }

    void Choose(int index)
    {
        var fresh = index != _selected;
        (_velX, _velY) = (0, 0);
        _selected = index;
        SetCard(CardOf(index), fresh);
        if (index != -1 && _model is not null)
        {
            var home = Where(index, Now);
            var area = new Rectangle(0, 0, Math.Max(1, Width - CardFull), Height);
            _framing = Framing.Free;
            Aim(new Camera(home.X, home.Y, Math.Min(Math.Max(_aimScale, Room(area).Width / FocusRoom), Tightest(area))));
        }
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || Waiting)
            return;
        _pressed = true;
        _dragging = false;
        _down = e.Location;
        (_downX, _downY) = (_cx, _cy);
        (_velX, _velY) = (0, 0);
        (_lastX, _lastY, _movedAt) = (_cx, _cy, Now);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Waiting)
            return;
        if (_pressed && (_dragging || Math.Abs(e.X - _down.X) > S(Drag) || Math.Abs(e.Y - _down.Y) > S(Drag)) && CurveArea.Contains(_down))
        {
            _dragging = true;
            _framing = Framing.Free;
            _aimX = _downX - (e.X - _down.X) / _scale;
            _aimY = _downY - (e.Y - _down.Y) / _scale;
            Hold(CurveArea);
            var now = Now;
            if (now - _movedAt > 0.001)
            {
                _velX = _velX * 0.5 + (_aimX - _lastX) / (now - _movedAt) * 0.5;
                _velY = _velY * 0.5 + (_aimY - _lastY) / (now - _movedAt) * 0.5;
                (_lastX, _lastY, _movedAt) = (_aimX, _aimY, now);
            }
            Cursor = Cursors.SizeAll;
            Invalidate();
            return;
        }
        var hit = HitAt(e.Location);
        if (hit == _hover)
            return;
        _hover = hit;
        Cursor = hit != -1 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover == -1)
            return;
        _hover = -1;
        Cursor = Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !_pressed)
            return;
        _pressed = false;
        if (_dragging)
        {
            _dragging = false;
            if (Now - _movedAt > 0.08)
                (_velX, _velY) = (0, 0);
            Cursor = Cursors.Default;
            return;
        }
        if (_model is null || Waiting)
            return;
        var hit = HitAt(e.Location);
        if (hit == -1 && !CurveArea.Contains(e.Location))
            return;
        Choose(hit == _selected ? -1 : hit);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e is HandledMouseEventArgs handled)
            handled.Handled = true;
        if (Waiting || _model is null)
            return;
        var area = CurveArea;
        var anchor = World(area, e.Location);
        var scale = Math.Clamp(_aimScale * Math.Pow(Notch, e.Delta / 120.0), Widest(area), Tightest(area));
        (_velX, _velY) = (0, 0);
        _framing = Framing.Free;
        _aimX = anchor.X - (e.X - area.Left - area.Width / 2.0) / scale;
        _aimY = anchor.Y - (e.Y - area.Top - area.Height / 2.0) / scale;
        _aimScale = scale;
        Hold(area);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            Forget();
        }
        base.Dispose(disposing);
    }
}
