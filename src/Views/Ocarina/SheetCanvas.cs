using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace OcarinaNotes;

public enum NoteMark
{
    Idle,
    Lit,
    Missed,
    Pending
}

public sealed record SheetState
{
    public IReadOnlyList<OcarinaNote> Notes { get; init; } = Array.Empty<OcarinaNote>();
    public IReadOnlyList<NoteMark>? Marks { get; init; }
    public IReadOnlyList<float>? Bends { get; init; }
    public float Offset { get; init; }
    public string Title { get; init; } = "";
    public bool Hidden { get; init; }
    public float Glow { get; init; }
    public float Miss { get; init; }
    public string? Count { get; init; }
    public bool Paged { get; init; }
}

public sealed record SheetHits(Rectangle Sheet, Rectangle Previous, Rectangle Next);

public sealed class SheetCanvas : Control
{
    readonly StudioArt _studio;
    SheetState _state = new();
    SheetHits? _hits;
    bool _compact;

    public SheetCanvas(StudioArt studio)
    {
        _studio = studio;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Kit.Raised;
        TabStop = true;
    }

    public event Action<int>? Paged;
    public event Action? Expand;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Compact
    {
        get => _compact;
        set
        {
            if (_compact == value)
                return;
            _compact = value;
            Cursor = value ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    public int Shown => _compact ? SheetPainter.StreamSlots(Strip) : SheetPainter.Shown;

    Rectangle Strip => SheetPainter.StreamStrip(ClientRectangle, LogicalToDeviceUnits(SheetPainter.StreamHeight));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Select();
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public SheetState State
    {
        get => _state;
        set
        {
            if (Equals(_state, value))
                return;
            _state = value;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        if (_compact)
        {
            _hits = null;
            SheetPainter.PaintStream(e.Graphics, Strip, _state, _studio.Current, BackColor);
            return;
        }
        _hits = SheetPainter.Paint(e.Graphics, ClientRectangle, _state, _studio.Current);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_compact)
            return;
        var over = _hits is { } hits && (hits.Previous.Contains(e.Location) || hits.Next.Contains(e.Location));
        Cursor = over ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_compact)
        {
            if (e.Button == MouseButtons.Left)
                Expand?.Invoke();
            return;
        }
        if (e.Button != MouseButtons.Left || _hits is not { } hits)
            return;
        if (hits.Previous.Contains(e.Location))
            Paged?.Invoke(-1);
        else if (hits.Next.Contains(e.Location))
            Paged?.Invoke(1);
    }
}
