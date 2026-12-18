using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed class LibraryButton : Control
{
    const string Label = "Library";
    const int SidePad = 12;
    const int TextGap = 4;
    const float Rise = 1.4f;
    const float Inset = 0.24f;
    const float PillStart = 0.8f;
    const float SlideRest = 0.1f;
    const float SlideHover = 0.18f;
    const float SlideOpen = 0.26f;
    const float Reach = 0.42f + 0.5f + SlideOpen + 0.44f;
    const float SlideRate = 9f;
    static readonly Color Vinyl = Color.FromArgb(0x14, 0x11, 0x10);
    static readonly Color Groove = Color.FromArgb(0x3D, 0x36, 0x2E);

    readonly System.Windows.Forms.Timer _timer;
    bool _hover;
    bool _pressed;
    bool _open;
    float _slide = SlideRest;
    DateTime _last;

    public LibraryButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        TabStop = false;
        AccessibleRole = AccessibleRole.PushButton;
        AccessibleName = Label;
        _timer = new System.Windows.Forms.Timer { Interval = 15 };
        _timer.Tick += (_, _) => Step();
        Kit.Follow(this, () =>
        {
            Size = GetPreferredSize(Size.Empty);
            Invalidate();
        });
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Open
    {
        get => _open;
        set
        {
            if (_open == value)
                return;
            _open = value;
            Animate();
        }
    }

    Font TextFont => Kit.Bold(Kit.BodySize, this);

    float SleeveSize(int height) => Math.Max(6f, (height - LogicalToDeviceUnits(2)) / 1.24f);

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = Kit.MeasureText(Label, TextFont, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        var height = (int)Math.Ceiling((text.Height + LogicalToDeviceUnits(12)) * Rise);
        var q = SleeveSize(height);
        return new Size((int)Math.Ceiling(q * (Inset + Reach)) + LogicalToDeviceUnits(TextGap) + text.Width + LogicalToDeviceUnits(SidePad), height);
    }

    float Goal => _open ? SlideOpen : _hover ? SlideHover : SlideRest;

    void Animate()
    {
        _last = DateTime.UtcNow;
        _timer.Start();
        Invalidate();
    }

    void Step()
    {
        var now = DateTime.UtcNow;
        var dt = (float)Math.Clamp((now - _last).TotalSeconds, 0, 0.1);
        _last = now;
        var goal = Goal;
        _slide += (goal - _slide) * Math.Min(1f, dt * SlideRate);
        if (Math.Abs(goal - _slide) < 0.004f)
        {
            _slide = goal;
            _timer.Stop();
        }
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Animate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        _pressed = false;
        Animate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;
        _pressed = true;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _pressed = false;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var q = SleeveSize(Height);
        var x = q * Inset;
        var pillHeight = (int)Math.Round(Height / Rise);
        var pillLeft = (int)Math.Round(x + q * PillStart);
        var pill = new Rectangle(pillLeft, (Height - pillHeight) / 2, Width - pillLeft, pillHeight);
        KitButton.PaintPill(g, pill, "", TextFont, true, false, _hover || _open, _pressed);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        if (_open)
            using (var rim = new Pen(Kit.Gold, 1.5f))
            using (var path = Kit.Pill(new RectangleF(pill.X + 1.25f, pill.Y + 1.25f, pill.Width - 2.5f, pill.Height - 2.5f)))
                g.DrawPath(rim, path);
        Crate(g, x, LogicalToDeviceUnits(1) + q * 1.1f, q, _slide);
        var left = (int)Math.Round(x + q * Reach) + LogicalToDeviceUnits(TextGap);
        Kit.DrawText(g, Label, TextFont, new Rectangle(left, pill.Y, Math.Max(0, Width - left), pill.Height), _open ? Kit.Gold : Kit.Text,
            TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
    }

    static void Crate(Graphics g, float x, float bottom, float q, float slide)
    {
        Sleeve(g, new RectangleF(x, bottom - q, q, q), -12f, Kit.Tab, null);
        Sleeve(g, new RectangleF(x + q * 0.2f, bottom - q, q, q), -6f, Kit.TabSelected, null);
        var front = new RectangleF(x + q * 0.42f, bottom - q, q, q);
        Disc(g, new PointF(front.X + q * (0.5f + slide), front.Y + q * 0.46f), q * 0.44f);
        Sleeve(g, front, 0f, Kit.Parchment, Kit.InkLine);
    }

    static void Sleeve(Graphics g, RectangleF r, float lean, Color fill, Color? print)
    {
        var state = g.Save();
        g.TranslateTransform(r.X + r.Width / 2f, r.Bottom);
        g.RotateTransform(lean);
        var local = new RectangleF(-r.Width / 2f, -r.Height, r.Width, r.Height);
        using (var path = Kit.Rounded(local, r.Width * 0.08f))
        {
            using (var brush = new SolidBrush(fill))
                g.FillPath(brush, path);
            using var edge = new Pen(Kit.Body, Math.Max(1f, r.Width * 0.05f));
            g.DrawPath(edge, path);
        }
        if (print is { } ink)
        {
            var ring = r.Width * 0.46f;
            using var pen = new Pen(ink, Math.Max(1f, r.Width * 0.05f));
            g.DrawEllipse(pen, -ring / 2f, -r.Height / 2f - ring / 2f, ring, ring);
            using var dot = new SolidBrush(ink);
            var hole = r.Width * 0.1f;
            g.FillEllipse(dot, -hole / 2f, -r.Height / 2f - hole / 2f, hole, hole);
        }
        g.Restore(state);
    }

    static void Disc(Graphics g, PointF c, float r)
    {
        using (var vinyl = new SolidBrush(Vinyl))
            g.FillEllipse(vinyl, c.X - r, c.Y - r, r * 2, r * 2);
        using (var groove = new Pen(Groove, Math.Max(0.8f, r * 0.05f)))
            foreach (var share in new[] { 0.82f, 0.66f })
                g.DrawEllipse(groove, c.X - r * share, c.Y - r * share, r * share * 2, r * share * 2);
        using (var sheen = new Pen(Color.FromArgb(70, Color.White), Math.Max(0.8f, r * 0.08f)))
            g.DrawArc(sheen, c.X - r * 0.9f, c.Y - r * 0.9f, r * 1.8f, r * 1.8f, 200f, 50f);
        var label = r * 0.36f;
        using (var red = new SolidBrush(KitGlyphs.RecordRed))
            g.FillEllipse(red, c.X - label, c.Y - label, label * 2, label * 2);
        var hole = r * 0.08f;
        using var spindle = new SolidBrush(Kit.Body);
        g.FillEllipse(spindle, c.X - hole, c.Y - hole, hole * 2, hole * 2);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _timer.Dispose();
        base.Dispose(disposing);
    }
}
