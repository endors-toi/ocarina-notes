using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public readonly record struct CardStart(RectangleF Bounds, float Rot, PointF Tilt, float Shadow);

public readonly record struct CardRest(float Shadow, float Blur, float Drop, float Fade);

public sealed class CardFlight : Form
{
    const float GlideSeconds = 0.42f;
    const float MorphSeconds = 0.24f;
    const float Stiffness = 900f;
    const float Damping = 46f;
    const float SizeRate = 14f;
    const float SettleRate = 16f;
    const float TiltPerSpeed = 0.0009f;
    const float LeanPerSpeed = 0.008f;
    const float LeanMax = 12f;
    const float GlideLean = 5f;
    const float GlideReach = 240f;
    const float Reach = 1.12f;
    const float Slack = 1.25f;
    const int ExLayered = 0x80000;
    const int ExTransparent = 0x20;
    const int ExToolWindow = 0x80;
    const int ExNoActivate = 0x08000000;
    const int UlwAlpha = 2;

    static readonly SizeF ShadowCard = new(CardArt.Width, CardArt.Height);

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfo
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPels;
        public int YPels;
        public int Used;
        public int Important;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Blend
    {
        public byte Op;
        public byte Flags;
        public byte Alpha;
        public byte Format;
    }

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr dc, IntPtr handle);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr handle);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("user32.dll")]
    static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point at, ref Size size, IntPtr source, ref Point from, int key, ref Blend blend, int flags);

    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    readonly Stopwatch _watch = Stopwatch.StartNew();
    double _last;
    PointF _pos;
    PointF _vel;
    float _width;
    float _rot;
    PointF _tilt;
    float _alpha = 1f;
    float _shadow;
    float _blur;
    float _drop;
    Bitmap _from;
    object _fromKey;
    Bitmap? _to;
    object? _toKey;
    float _morph;
    float _morphTarget;
    bool _dragging;
    PointF _cursor;
    PointF _grab;
    float _dragWidth;
    CardRest _dragRest;
    Func<RectangleF>? _target;
    CardRest _rest;
    Action? _landed;
    float _elapsed;
    (PointF Pos, float Width, float Rot, PointF Tilt, float Shadow, float Blur, float Drop, float Alpha, float Morph) _start;
    IntPtr _screen;
    IntPtr _memory;
    IntPtr _dib;
    IntPtr _old;
    Bitmap? _canvas;
    Graphics? _g;
    Size _room;

    public CardFlight(CardStart start, CardRest rest, object key, Bitmap look)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        _pos = new PointF(start.Bounds.X + start.Bounds.Width / 2f, start.Bounds.Y + start.Bounds.Height / 2f);
        _width = start.Bounds.Width;
        _rot = start.Rot;
        _tilt = start.Tilt;
        _shadow = start.Shadow;
        _blur = rest.Blur;
        _drop = rest.Drop;
        _from = Own(look);
        _fromKey = key;
        _timer.Tick += (_, _) => Tick();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= ExLayered | ExTransparent | ExToolWindow | ExNoActivate;
            return cp;
        }
    }

    public void Fly(Form owner)
    {
        _ = Handle;
        Render();
        Show(owner);
        Render();
        Wake();
    }

    public void Drag(PointF cursor, float width, object key, Func<Bitmap> make, CardRest rest)
    {
        var height = _width * CardArt.Height / CardArt.Width;
        _grab = new PointF(Math.Clamp((cursor.X - _pos.X) / Math.Max(1f, _width), -0.5f, 0.5f), Math.Clamp((cursor.Y - _pos.Y) / Math.Max(1f, height), -0.5f, 0.5f));
        _cursor = cursor;
        _dragWidth = width;
        _dragRest = rest;
        _dragging = true;
        _target = null;
        _landed = null;
        Look(key, make);
        Wake();
    }

    public void Follow(PointF cursor)
    {
        _cursor = cursor;
        Wake();
    }

    public void Glide(Func<RectangleF> target, object key, Func<Bitmap> make, CardRest rest, Action landed)
    {
        _dragging = false;
        Look(key, make);
        _target = target;
        _rest = rest;
        _landed = landed;
        _elapsed = 0f;
        _start = (_pos, _width, _rot, _tilt, _shadow, _blur, _drop, _alpha, _morph);
        _vel = PointF.Empty;
        Wake();
    }

    public void Land()
    {
        if (_target is null)
            return;
        _elapsed = GlideSeconds;
        Step(0f);
    }

    static Bitmap Own(Bitmap look) => look.Clone(new Rectangle(Point.Empty, look.Size), PixelFormat.Format32bppPArgb);

    void Look(object key, Func<Bitmap> make)
    {
        if (Equals(key, _fromKey))
        {
            _morphTarget = 0f;
            return;
        }
        if (Equals(key, _toKey))
        {
            _morphTarget = 1f;
            return;
        }
        if (_to is not null)
        {
            if (_morph >= 0.5f)
            {
                _from.Dispose();
                _from = _to;
                _fromKey = _toKey!;
            }
            else
                _to.Dispose();
            _morph = 0f;
        }
        _to = Own(make());
        _toKey = key;
        _morphTarget = 1f;
    }

    void Collapse()
    {
        if (_to is null || _morph < 1f || _morphTarget < 1f)
            return;
        _from.Dispose();
        _from = _to;
        _fromKey = _toKey!;
        _to = null;
        _toKey = null;
        _morph = 0f;
        _morphTarget = 0f;
    }

    void Wake()
    {
        if (_timer.Enabled || IsDisposed)
            return;
        _last = _watch.Elapsed.TotalSeconds;
        _timer.Start();
    }

    void Tick()
    {
        var now = _watch.Elapsed.TotalSeconds;
        var dt = (float)(now - _last);
        _last = now;
        Step(dt);
        if (!IsDisposed)
            Render();
    }

    static float Lerp(float a, float b, float t) => a + (b - a) * t;

    static PointF Lerp(PointF a, PointF b, float t) => new(Lerp(a.X, b.X, t), Lerp(a.Y, b.Y, t));

    static float Toward(float value, float target, float step) =>
        target > value ? Math.Min(target, value + step) : Math.Max(target, value - step);

    void Step(float dt)
    {
        dt = Math.Clamp(dt, 0f, 1f / 30f);
        if (_dragging)
        {
            var height = _width * CardArt.Height / CardArt.Width;
            var aim = new PointF(_cursor.X - _grab.X * _width, _cursor.Y - _grab.Y * height);
            var damping = MathF.Exp(-Damping * dt);
            _vel = new PointF((_vel.X + (aim.X - _pos.X) * Stiffness * dt) * damping, (_vel.Y + (aim.Y - _pos.Y) * Stiffness * dt) * damping);
            _pos = new PointF(_pos.X + _vel.X * dt, _pos.Y + _vel.Y * dt);
            _width = Lerp(_width, _dragWidth, 1f - MathF.Exp(-SizeRate * dt));
            var settle = 1f - MathF.Exp(-SettleRate * dt);
            _rot = Lerp(_rot, Math.Clamp(_vel.X * LeanPerSpeed, -LeanMax, LeanMax), settle);
            var tilt = new PointF(Math.Clamp(_vel.X * TiltPerSpeed, -1f, 1f) * CardMotion.GridTilt, Math.Clamp(_vel.Y * TiltPerSpeed, -1f, 1f) * CardMotion.GridTilt);
            _tilt = Lerp(_tilt, tilt, settle);
            _shadow = Lerp(_shadow, _dragRest.Shadow, settle);
            _blur = Lerp(_blur, _dragRest.Blur, settle);
            _drop = Lerp(_drop, _dragRest.Drop, settle);
            _alpha = Lerp(_alpha, 1f, settle);
            _morph = Toward(_morph, _morphTarget, dt / MorphSeconds);
            Collapse();
            return;
        }
        if (_target is null)
            return;
        _elapsed += dt;
        var t = Math.Clamp(_elapsed / GlideSeconds, 0f, 1f);
        var e = 1f - MathF.Pow(1f - t, 3f);
        var target = _target();
        if (target.IsEmpty || target.Width <= 0f)
            target = new RectangleF(_start.Pos.X - _start.Width / 2f, _start.Pos.Y, _start.Width, 0f);
        var centre = new PointF(target.X + target.Width / 2f, target.Y + target.Height / 2f);
        _pos = Lerp(_start.Pos, centre, e);
        _width = Lerp(_start.Width, target.Width, e);
        var reach = Math.Clamp((centre.X - _start.Pos.X) / GlideReach, -1f, 1f);
        _rot = _start.Rot * (1f - e) + GlideLean * reach * MathF.Sin(MathF.PI * t);
        _tilt = Lerp(_start.Tilt, PointF.Empty, e);
        _shadow = Lerp(_start.Shadow, _rest.Shadow, e);
        _blur = Lerp(_start.Blur, _rest.Blur, e);
        _drop = Lerp(_start.Drop, _rest.Drop, e);
        _alpha = Lerp(_start.Alpha, _rest.Fade, e);
        _morph = Lerp(_start.Morph, _morphTarget, t * t * (3f - 2f * t));
        if (t < 1f)
            return;
        Collapse();
        _timer.Stop();
        _target = null;
        var landed = _landed;
        _landed = null;
        landed?.Invoke();
    }

    void Render()
    {
        if (IsDisposed || !IsHandleCreated || _width < 1f)
            return;
        var w = _width;
        var h = w * CardArt.Height / CardArt.Width;
        var blur = _blur * w;
        var drop = _drop * h;
        var reach = 0.5f * MathF.Sqrt(w * w + h * h) * Reach;
        var size = new Size((int)MathF.Ceiling(2f * (reach + blur)) + 4, (int)MathF.Ceiling(2f * (reach + blur + Math.Abs(drop))) + 4);
        if (!Ensure(size))
            return;
        var g = _g!;
        var origin = new Point((int)MathF.Floor(_pos.X - size.Width / 2f), (int)MathF.Floor(_pos.Y - size.Height / 2f));
        var centre = new PointF(_pos.X - origin.X, _pos.Y - origin.Y);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.FillRectangle(Brushes.Transparent, 0, 0, size.Width, size.Height);
        g.CompositingMode = CompositingMode.SourceOver;
        CardDraw.Shadow(g, centre, ShadowCard, w / CardArt.Width, _blur * CardArt.Width, CardArt.Radius, _shadow * _alpha, new PointF(0f, drop));
        var distance = CardMotion.TiltDistance * w / CardArt.Width;
        if (_to is null || _morph < 1f)
            Draw(g, _from, centre, w, distance, 1f);
        if (_to is not null && _morph > 0f)
            Draw(g, _to, centre, w, distance, _morph * _morph * (3f - 2f * _morph));
        var blend = new Blend { Alpha = 255, Format = 1 };
        var source = Point.Empty;
        UpdateLayeredWindow(Handle, _screen, ref origin, ref size, _memory, ref source, 0, ref blend, UlwAlpha);
    }

    void Draw(Graphics g, Bitmap look, PointF centre, float width, float distance, float alpha) =>
        CardDraw.Warped(g, look, centre, width / Math.Max(1, look.Width - CardArt.Pad * 2), _rot, _tilt, alpha * _alpha, distance);

    bool Ensure(Size need)
    {
        if (_g is not null && need.Width <= _room.Width && need.Height <= _room.Height)
            return true;
        Release();
        _room = new Size((int)(need.Width * Slack), (int)(need.Height * Slack));
        if (_screen == IntPtr.Zero)
            _screen = GetDC(IntPtr.Zero);
        _memory = CreateCompatibleDC(_screen);
        var info = new BitmapInfo { Size = Marshal.SizeOf<BitmapInfo>(), Width = _room.Width, Height = -_room.Height, Planes = 1, BitCount = 32 };
        _dib = CreateDIBSection(_screen, ref info, 0, out var bits, IntPtr.Zero, 0);
        if (_memory == IntPtr.Zero || _dib == IntPtr.Zero || bits == IntPtr.Zero)
        {
            Release();
            return false;
        }
        _old = SelectObject(_memory, _dib);
        _canvas = new Bitmap(_room.Width, _room.Height, _room.Width * 4, PixelFormat.Format32bppPArgb, bits);
        _g = Graphics.FromImage(_canvas);
        return true;
    }

    void Release()
    {
        _g?.Dispose();
        _g = null;
        _canvas?.Dispose();
        _canvas = null;
        if (_memory != IntPtr.Zero)
        {
            if (_old != IntPtr.Zero)
                SelectObject(_memory, _old);
            DeleteDC(_memory);
        }
        if (_dib != IntPtr.Zero)
            DeleteObject(_dib);
        _memory = IntPtr.Zero;
        _dib = IntPtr.Zero;
        _old = IntPtr.Zero;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _from.Dispose();
            _to?.Dispose();
        }
        Release();
        if (_screen != IntPtr.Zero)
        {
            ReleaseDC(IntPtr.Zero, _screen);
            _screen = IntPtr.Zero;
        }
        base.Dispose(disposing);
    }
}
