using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed class KitInfo : KitHover
{
    const int Gap = 8;
    const TextFormatFlags LineFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

    readonly bool _inline;
    bool _open;
    Point _anchor;
    int _limit = int.MaxValue;

    public event Action? Toggled;

    public KitInfo(string line, bool inline = true)
    {
        _line = line;
        _inline = inline;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = false;
        ApplyKit();
        Kit.Follow(this, ApplyKit);
    }

    string _line;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Line
    {
        get => _line;
        set
        {
            if (_line == value)
                return;
            _line = value;
            Fit();
            Invalidate();
        }
    }

    public bool Open => _open;

    public Font LineFont => Kit.Regular(Kit.BodySize, this);

    int Mark => Math.Max(LogicalToDeviceUnits(12), LineFont.Height - LogicalToDeviceUnits(1));

    void ApplyKit()
    {
        Font = LineFont;
        Fit();
        Invalidate();
    }

    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);
        ApplyKit();
    }

    public void Place(int left, int middle, int limit)
    {
        _anchor = new Point(left, middle);
        _limit = Math.Max(0, limit);
        Fit();
    }

    public void Beside(KitHeading heading, Func<int>? right = null)
    {
        void Follow()
        {
            if (heading.Parent is null || Parent != heading.Parent)
                return;
            var area = heading.Padding;
            var text = Kit.MeasureText(heading.Text, heading.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            var left = heading.Left + area.Left + text.Width + LogicalToDeviceUnits(Gap);
            var middle = heading.Top + area.Top + text.Height / 2;
            Place(left, middle, (right?.Invoke() ?? heading.Right) - left);
            BringToFront();
        }
        heading.Resize += (_, _) => Follow();
        heading.Move += (_, _) => Follow();
        heading.TextChanged += (_, _) => Follow();
        heading.FontChanged += (_, _) => Follow();
        heading.PaddingChanged += (_, _) => Follow();
        ParentChanged += (_, _) => Follow();
        Follow();
    }

    public void Close()
    {
        if (!_open)
            return;
        _open = false;
        Fit();
        Invalidate();
        Toggled?.Invoke();
    }

    void Fit()
    {
        var mark = Mark;
        var width = mark;
        if (_open && _inline)
            width += LogicalToDeviceUnits(Gap) + Kit.MeasureText(Line, LineFont, Size.Empty, LineFlags).Width + LogicalToDeviceUnits(2);
        width = Math.Max(mark, Math.Min(width, _limit));
        var height = Math.Max(mark, LineFont.Height) + LogicalToDeviceUnits(2);
        var bounds = new Rectangle(_anchor.X, _anchor.Y - height / 2, width, height);
        if (Bounds != bounds)
            Bounds = bounds;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left)
            return;
        _open = !_open;
        Fit();
        Invalidate();
        Toggled?.Invoke();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(KitButton.Background(Parent));
        if (Parent is { } parent)
        {
            var state = g.Save();
            g.TranslateTransform(-Left, -Top);
            var behind = new PaintEventArgs(g, Bounds);
            InvokePaintBackground(parent, behind);
            InvokePaint(parent, behind);
            g.Restore(state);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var mark = Mark;
        var top = (Height - mark) / 2f;
        var colour = Hover || _open ? Kit.Text : Kit.Muted;
        var stroke = Math.Max(1.2f, mark / 11f);
        var ring = new RectangleF(stroke / 2 + 0.5f, top + stroke / 2, mark - stroke - 1, mark - stroke);
        using (var pen = new Pen(colour, stroke))
            g.DrawEllipse(pen, ring);
        var cx = ring.X + ring.Width / 2;
        using (var brush = new SolidBrush(colour))
        {
            var dot = stroke * 1.35f;
            g.FillEllipse(brush, cx - dot / 2, ring.Y + ring.Height * 0.24f - dot / 2, dot, dot);
            g.FillRectangle(brush, cx - stroke / 2, ring.Y + ring.Height * 0.40f, stroke, ring.Height * 0.36f);
        }
        if (!_open || !_inline)
            return;
        var left = mark + LogicalToDeviceUnits(Gap);
        Kit.DrawText(g, Line, LineFont, new Rectangle(left, 0, Math.Max(0, Width - left), Height), Kit.Faint, LineFlags);
    }
}
