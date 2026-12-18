namespace OcarinaNotes;

public sealed record ChartPen(Graphics? G, Control Owner, Func<int, int> S, Action<Rectangle, Action> Act, Func<Rectangle, bool> Hovered, Color Surface);

public abstract class KitScrollView : ScrollableControl
{
    protected const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

    readonly List<(Rectangle Bounds, Action Act)> _acts = new();
    Rectangle _over;

    protected KitScrollView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Surface;
        AutoScroll = true;
        Kit.Theme(this, "DarkMode_Explorer");
        KitScrollbar.Thin(this);
        Kit.Follow(this, Relayout);
    }

    protected int S(int value) => LogicalToDeviceUnits(value);

    protected virtual Color Surface => Kit.Raised;

    protected ChartPen Pen(Graphics? g, Color surface) => new(g, this, S, (r, a) => Act(g, r, a), Hovered, surface);

    protected abstract int Lay(Graphics? g, int width);

    protected void Relayout()
    {
        AutoScrollMinSize = new Size(0, Lay(null, ClientSize.Width));
        Invalidate();
    }

    protected void Act(Graphics? g, Rectangle bounds, Action act)
    {
        if (g is not null)
            _acts.Add((bounds, act));
    }

    protected bool Hovered(Rectangle bounds) => !_over.IsEmpty && _over == bounds;

    protected void Draw(Graphics? g, string text, Font font, Rectangle bounds, Color colour, TextFormatFlags flags = TextFormatFlags.Default)
    {
        if (g is not null)
            Kit.DrawText(g, text, font, bounds, colour, Line | flags);
    }

    protected static void Bar(Graphics? g, Rectangle bounds, double share, Color colour)
    {
        if (g is null || bounds.Width <= 0)
            return;
        using (var track = new SolidBrush(Kit.Band))
            g.FillRectangle(track, bounds);
        var filled = (int)Math.Round(bounds.Width * Math.Clamp(share, 0, 1));
        if (filled > 0)
            using (var fill = new SolidBrush(colour))
                g.FillRectangle(fill, bounds.X, bounds.Y, filled, bounds.Height);
    }

    protected static void Tile(Graphics? g, Rectangle bounds)
    {
        if (g is null)
            return;
        using (var fill = new SolidBrush(Color.FromArgb(0x12, 0x0E, 0x0C)))
            g.FillRectangle(fill, bounds);
        using var edge = new Pen(Kit.Frame);
        g.DrawRectangle(edge, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Relayout();
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Surface);
        e.Graphics.TranslateTransform(0, AutoScrollPosition.Y);
        _acts.Clear();
        Lay(e.Graphics, ClientSize.Width);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left)
            return;
        var at = new Point(e.X, e.Y - AutoScrollPosition.Y);
        var act = _acts.LastOrDefault(a => a.Bounds.Contains(at)).Act;
        act?.Invoke();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var at = new Point(e.X, e.Y - AutoScrollPosition.Y);
        var over = _acts.LastOrDefault(a => a.Bounds.Contains(at)).Bounds;
        if (over != _over)
        {
            _over = over;
            Cursor = over.IsEmpty ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _over = Rectangle.Empty;
        Cursor = Cursors.Default;
        Invalidate();
    }
}
