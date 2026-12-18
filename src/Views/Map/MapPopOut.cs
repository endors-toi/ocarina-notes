using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public sealed class MapPopOut : Form
{
    const int EdgeBand = 8;
    const int BarMargin = 12;
    const double LayoutWidth = 3840;
    const double LayoutHeight = 2160;
    const double MiniMapX = 1536;
    const double MiniMapY = 690;
    const double MiniMapSize = 552;
    const double Cover = 1.2;
    const int ChromeSeconds = 5;
    const int FadeInterval = 33;
    const float FadeStep = 0.1f;
    const byte ResizingOpacity = 140;
    const int Corner = 18;
    static readonly Size Least = new(240, 180);

    readonly MapCanvas _canvas;
    readonly Config _config;
    readonly Action _saveConfig;
    readonly PopOutBar _bar;
    bool _released;
    bool _closing;
    bool _absent;
    bool _pending;
    bool _resizing;
    float _chrome = 1f;
    DateTime _chromeUntil;
    Point _lastCursor;
    readonly System.Windows.Forms.Timer _fade = new() { Interval = FadeInterval };

    public event Action? PopInRequested;

    public MapPopOut(MapCanvas canvas, Config config, Action saveConfig, double aspect)
    {
        _canvas = canvas;
        _config = config;
        _saveConfig = saveConfig;
        Text = "Map — Ocarina Notes";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        Kit.Apply(this);
        BackColor = Kit.Band;
        MinimumSize = LogicalToDeviceUnits(Least);
        Bounds = Placement(aspect);
        TopMost = config.MapPopOutPinned;

        canvas.Dock = DockStyle.Fill;
        canvas.Bare = true;
        Controls.Add(canvas);
        canvas.Invalidated += Repaint;
        canvas.PassThrough = point => Edge(PointToClient(canvas.PointToScreen(point))) != 0;
        canvas.MouseDown += Drag;
        _bar = new PopOutBar(TopMost);
        _bar.PinChanged += Pin;
        _bar.PopIn += () => BeginInvoke(() =>
        {
            if (!_released)
                PopInRequested?.Invoke();
        });
        _bar.Invalidated += Repaint;
        canvas.Controls.Add(_bar);
        canvas.Resize += PlaceBar;
        PlaceBar(null, EventArgs.Empty);
        ResizeEnd += (_, _) => Remember();
        _chromeUntil = DateTime.UtcNow.AddSeconds(ChromeSeconds);
        _lastCursor = Cursor.Position;
        _fade.Tick += (_, _) => Fade();
        _fade.Start();
    }

    void Fade()
    {
        if (_released || IsDisposed)
            return;
        var cursor = Cursor.Position;
        if (cursor != _lastCursor && Bounds.Contains(cursor))
            _chromeUntil = DateTime.UtcNow.AddSeconds(ChromeSeconds);
        _lastCursor = cursor;
        var target = _resizing || DateTime.UtcNow < _chromeUntil ? 1f : 0f;
        if (_chrome == target)
            return;
        _chrome = target > _chrome ? Math.Min(target, _chrome + FadeStep * 2) : Math.Max(target, _chrome - FadeStep);
        Repaint(null, EventArgs.Empty);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= Layered;
            return parameters;
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Absent
    {
        get => _absent;
        set
        {
            if (value == _absent)
                return;
            _absent = value;
            Repaint(null, EventArgs.Empty);
        }
    }

    void Repaint(object? sender, EventArgs e)
    {
        if (_pending || _released || !IsHandleCreated)
            return;
        _pending = true;
        BeginInvoke(Present);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Repaint(null, EventArgs.Empty);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Repaint(null, EventArgs.Empty);
    }

    void Present()
    {
        _pending = false;
        if (_released || IsDisposed || !IsHandleCreated || Width < 1 || Height < 1)
            return;
        using var bitmap = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        if (!_absent)
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.FromArgb(1, 0, 0, 0));
                _canvas.Render(g);
                if (_chrome > 0 && _bar.Width > 0 && _bar.Height > 0)
                {
                    using (var bar = new Bitmap(_bar.Width, _bar.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                    {
                        using (var bg = Graphics.FromImage(bar))
                            _bar.Render(bg);
                        using var attributes = new System.Drawing.Imaging.ImageAttributes();
                        attributes.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = _chrome });
                        g.DrawImage(bar, new Rectangle(_bar.Left, _bar.Top, bar.Width, bar.Height), 0, 0, bar.Width, bar.Height, GraphicsUnit.Pixel, attributes);
                    }
                    PaintBorder(g);
                }
            }
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var picture = bitmap.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(memory, picture);
        try
        {
            var size = new NativeSize(Width, Height);
            var source = new NativePoint(0, 0);
            var target = new NativePoint(Left, Top);
            var blend = new Blend { Op = 0, Flags = 0, Constant = _resizing ? ResizingOpacity : (byte)255, Format = 1 };
            UpdateLayeredWindow(Handle, screen, ref target, ref size, memory, ref source, 0, ref blend, UlwAlpha);
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(picture);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    void PaintBorder(Graphics g)
    {
        var alpha = (int)Math.Round(255 * _chrome);
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        using (var shade = new Pen(Color.FromArgb(alpha * 140 / 255, 0x10, 0x0A, 0x06), 3f) { Alignment = PenAlignment.Inset })
            g.DrawRectangle(shade, 0, 0, Width - 1, Height - 1);
        using (var rim = new Pen(Color.FromArgb(alpha, Kit.Rim), 1f))
            g.DrawRectangle(rim, 1, 1, Width - 3, Height - 3);
        var corner = LogicalToDeviceUnits(Corner);
        var thick = LogicalToDeviceUnits(4);
        using var brush = new SolidBrush(Color.FromArgb(alpha, Kit.Gold));
        foreach (var (x, y, dx, dy) in new[] { (0, 0, 1, 1), (Width, 0, -1, 1), (0, Height, 1, -1), (Width, Height, -1, -1) })
        {
            g.FillRectangle(brush, dx > 0 ? x : x - corner, dy > 0 ? y : y - thick, corner, thick);
            g.FillRectangle(brush, dx > 0 ? x : x - thick, dy > 0 ? y : y - corner, thick, corner);
        }
        g.SmoothingMode = smoothing;
    }

    Rectangle Placement(double aspect)
    {
        if (Parse(_config.MapPopOutBounds) is { } kept && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(kept)))
            return kept;
        var game = GameClient() ?? Screen.FromPoint(Cursor.Position).Bounds;
        var scale = Math.Min(game.Width / LayoutWidth, game.Height / LayoutHeight);
        var centreX = game.X + game.Width / 2.0 + MiniMapX * scale;
        var centreY = game.Y + game.Height / 2.0 + MiniMapY * scale;
        var half = MiniMapSize * Cover * scale / 2;
        var least = LogicalToDeviceUnits(Least);
        var height = Math.Max((int)Math.Round(half * 2), least.Height);
        var width = Math.Max((int)Math.Round(height * Math.Max(1, aspect)), least.Width);
        var bounds = new Rectangle((int)Math.Round(centreX + half) - width, (int)Math.Round(centreY + half) - height, width, height);
        var screen = Screen.FromRectangle(bounds).Bounds;
        bounds.X = Math.Clamp(bounds.X, screen.X, Math.Max(screen.X, screen.Right - width));
        bounds.Y = Math.Clamp(bounds.Y, screen.Y, Math.Max(screen.Y, screen.Bottom - height));
        return bounds;
    }

    Rectangle? GameClient()
    {
        foreach (var process in Process.GetProcessesByName(_config.Selected.ProcessName))
            using (process)
            {
                var window = process.MainWindowHandle;
                if (window == IntPtr.Zero || IsIconic(window) || !GetClientRect(window, out var client) || client.Right <= 0 || client.Bottom <= 0)
                    continue;
                var origin = new NativePoint(0, 0);
                if (ClientToScreen(window, ref origin))
                    return new Rectangle(origin.X, origin.Y, client.Right, client.Bottom);
            }
        return null;
    }

    static Rectangle? Parse(string text)
    {
        var parts = text.Split(',');
        if (parts.Length != 4)
            return null;
        var numbers = new int[4];
        for (var i = 0; i < 4; i++)
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out numbers[i]))
                return null;
        return numbers[2] > 0 && numbers[3] > 0 ? new Rectangle(numbers[0], numbers[1], numbers[2], numbers[3]) : null;
    }

    void Remember()
    {
        if (WindowState != FormWindowState.Normal)
            return;
        var text = string.Join(",", new[] { Left, Top, Width, Height }.Select(n => n.ToString(CultureInfo.InvariantCulture)));
        if (text == _config.MapPopOutBounds)
            return;
        _config.MapPopOutBounds = text;
        _saveConfig();
    }

    public void SetPinned(bool pinned)
    {
        if (TopMost == pinned)
            return;
        TopMost = pinned;
        _bar.ShowPinned(pinned);
    }

    void Pin(bool pinned)
    {
        TopMost = pinned;
        _config.MapPopOutPinned = pinned;
        _saveConfig();
    }

    void PlaceBar(object? sender, EventArgs e)
    {
        var margin = LogicalToDeviceUnits(BarMargin);
        _bar.Location = new Point(Math.Max(0, _canvas.ClientSize.Width - _bar.Width - margin), Math.Max(0, _canvas.ClientSize.Height - _bar.Height - margin));
    }

    void Drag(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || _canvas.Zoomed || _canvas.HitsMarker(e.Location))
            return;
        ReleaseCapture();
        SendMessage(Handle, NcLeftDown, (IntPtr)Caption, IntPtr.Zero);
    }

    int Edge(Point client)
    {
        var band = LogicalToDeviceUnits(EdgeBand);
        var left = client.X < band;
        var right = client.X >= ClientSize.Width - band;
        var top = client.Y < band;
        var bottom = client.Y >= ClientSize.Height - band;
        return (top, bottom, left, right) switch
        {
            (true, _, true, _) => TopLeft,
            (true, _, _, true) => TopRight,
            (_, true, true, _) => BottomLeft,
            (_, true, _, true) => BottomRight,
            (true, _, _, _) => TopEdge,
            (_, true, _, _) => BottomEdge,
            (_, _, true, _) => LeftEdge,
            (_, _, _, true) => RightEdge,
            _ => 0
        };
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NcHitTest)
        {
            var screen = new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16)));
            var edge = Edge(PointToClient(screen));
            m.Result = (IntPtr)(edge != 0 ? edge : Client);
            return;
        }
        if (m.Msg == Sizing && !_resizing)
        {
            _resizing = true;
            Repaint(null, EventArgs.Empty);
        }
        else if (m.Msg == ExitSizeMove && _resizing)
        {
            _resizing = false;
            _chromeUntil = DateTime.UtcNow.AddSeconds(ChromeSeconds);
            Repaint(null, EventArgs.Empty);
        }
        base.WndProc(ref m);
    }

    public void Release()
    {
        if (_released)
            return;
        _released = true;
        _fade.Stop();
        _canvas.Invalidated -= Repaint;
        _bar.Invalidated -= Repaint;
        _canvas.Bare = false;
        _canvas.Resize -= PlaceBar;
        _canvas.MouseDown -= Drag;
        _canvas.PassThrough = null;
        _canvas.Controls.Remove(_bar);
        Controls.Remove(_canvas);
    }

    public void CloseQuietly()
    {
        if (!_closing)
            Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel)
            return;
        _closing = true;
        Remember();
        if (!_released)
            PopInRequested?.Invoke();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _fade.Dispose();
            _bar.Dispose();
        }
        base.Dispose(disposing);
    }

    const int Sizing = 0x214;
    const int ExitSizeMove = 0x232;
    const int NcHitTest = 0x84;
    const int NcLeftDown = 0xA1;
    const int Client = 1;
    const int Caption = 2;
    const int LeftEdge = 10;
    const int RightEdge = 11;
    const int TopEdge = 12;
    const int TopLeft = 13;
    const int TopRight = 14;
    const int BottomEdge = 15;
    const int BottomLeft = 16;
    const int BottomRight = 17;
    const int Layered = 0x80000;
    const int UlwAlpha = 2;

    [StructLayout(LayoutKind.Sequential)]
    readonly record struct NativePoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    readonly record struct NativeSize(int Width, int Height);

    [StructLayout(LayoutKind.Sequential)]
    readonly record struct NativeRect(int Left, int Top, int Right, int Bottom);

    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr hwnd);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Blend
    {
        public byte Op;
        public byte Flags;
        public byte Constant;
        public byte Format;
    }

    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref NativePoint pptDst, ref NativeSize psize, IntPtr hdcSrc, ref NativePoint pptSrc, int crKey, ref Blend pblend, int dwFlags);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr obj);
}

public sealed class PopOutBar : Control
{
    const int Cell = 28;
    const int Glyph = 18;
    const int Pad = 6;

    bool _pinned;
    int _hover = -1;

    public event Action<bool>? PinChanged;
    public event Action? PopIn;

    public PopOutBar(bool pinned)
    {
        _pinned = pinned;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        Size =new Size(LogicalToDeviceUnits(Cell) * 2 + LogicalToDeviceUnits(Pad) * 2, LogicalToDeviceUnits(Cell) + LogicalToDeviceUnits(Pad));
    }

    Rectangle CellAt(int index)
    {
        var cell = LogicalToDeviceUnits(Cell);
        return new Rectangle(LogicalToDeviceUnits(Pad) + index * cell, (Height - cell) / 2, cell, cell);
    }

    int HitAt(Point point) => CellAt(0).Contains(point) ? 0 : CellAt(1).Contains(point) ? 1 : -1;

    public void ShowPinned(bool pinned)
    {
        _pinned = pinned;
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Parent is not { } parent)
            return;
        var state = e.Graphics.Save();
        e.Graphics.TranslateTransform(-Left, -Top);
        var behind = new PaintEventArgs(e.Graphics, Bounds);
        InvokePaintBackground(parent, behind);
        InvokePaint(parent, behind);
        e.Graphics.Restore(state);
    }

    protected override void OnPaint(PaintEventArgs e) => Render(e.Graphics);

    public void Render(Graphics g)
    {
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Kit.Pill(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f)))
        {
            using (var back = new SolidBrush(Color.FromArgb(_hover >= 0 ? 130 : 80, 0x10, 0x0A, 0x06)))
                g.FillPath(back, path);
            using var edge = new Pen(Color.FromArgb(_hover >= 0 ? 200 : 110, Kit.Rim));
            g.DrawPath(edge, path);
        }
        g.SmoothingMode = smoothing;
        var glyph = LogicalToDeviceUnits(Glyph);
        for (var i = 0; i < 2; i++)
        {
            var cell = CellAt(i);
            var box = new Rectangle(cell.X + (cell.Width - glyph) / 2, cell.Y + (cell.Height - glyph) / 2, glyph, glyph);
            KitGlyphs.Paint(g, i == 0 ? KitGlyph.Pin : KitGlyph.PopIn, box, i == _hover ? Kit.Gold : Color.FromArgb(_hover >= 0 ? 220 : 150, Kit.Rim), i == 0 && _pinned);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = HitAt(e.Location);
        if (hit != _hover)
        {
            _hover = hit;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left)
            return;
        switch (HitAt(e.Location))
        {
            case 0:
                _pinned = !_pinned;
                Invalidate();
                PinChanged?.Invoke(_pinned);
                break;
            case 1:
                PopIn?.Invoke();
                break;
        }
    }
}
