namespace OcarinaNotes;

public abstract class JournalView : Control
{
    protected JournalView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Raised;
        Kit.Follow(this, Invalidate);
    }

    protected int S(int value) => LogicalToDeviceUnits(value);

    protected const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

    protected void Draw(Graphics g, string text, Font font, Rectangle bounds, Color colour, TextFormatFlags flags = TextFormatFlags.Default) =>
        Kit.DrawText(g, text, font, bounds, colour, Line | flags);
}

public sealed class MapFrame : Panel
{
    const int Frame = 3;

    public MapFrame(MapCanvas canvas)
    {
        BackColor = Kit.Parchment;
        Padding = new Padding(LogicalToDeviceUnits(Frame));
        canvas.Dock = DockStyle.Fill;
        Controls.Add(canvas);
    }
}
