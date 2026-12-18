using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed class KitStrip
{
    readonly Control _owner;
    readonly Func<Point, int> _hit;
    readonly Action<int> _pick;
    readonly Func<bool> _still;

    public KitStrip(Control owner, Func<Point, int> hit, Action<int> pick, Func<bool>? still = null)
    {
        _owner = owner;
        _hit = hit;
        _pick = pick;
        _still = still ?? (() => true);
        owner.MouseMove += (_, e) => Move(e.Location);
        owner.MouseLeave += (_, _) => Leave();
        owner.MouseClick += (_, e) => Click(e);
    }

    public int Hover { get; private set; } = -1;

    public void Forget() => Hover = -1;

    void Move(Point point)
    {
        if (!_still())
            return;
        var hit = _hit(point);
        if (hit == Hover)
            return;
        Hover = hit;
        _owner.Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
        _owner.Invalidate();
    }

    void Leave()
    {
        Hover = -1;
        _owner.Cursor = Cursors.Default;
        _owner.Invalidate();
    }

    void Click(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !_still())
            return;
        if (_hit(e.Location) is >= 0 and var hit)
            _pick(hit);
    }

    public static void Pill(Graphics g, Rectangle bounds, bool selected, bool hover)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Kit.Pill(new RectangleF(bounds.X + 0.75f, bounds.Y + 0.75f, bounds.Width - 2f, bounds.Height - 2f)))
        {
            using (var fill = new SolidBrush(selected ? Kit.TabSelected : hover ? Kit.Tab : Kit.Button))
                g.FillPath(fill, path);
            using var edge = new Pen(selected || hover ? Kit.Rim : Kit.Frame, 1.5f);
            g.DrawPath(edge, path);
        }
        g.Restore(state);
    }

    public static void Tab(Graphics g, Rectangle bounds, string text, Font font, bool selected, bool hover)
    {
        Pill(g, bounds, selected, hover);
        Kit.DrawText(g, text, font, bounds, selected ? Kit.Text : Kit.Muted, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}
