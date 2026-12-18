using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed record StudioSection(string Title, IReadOnlyList<StudioStamp> Stamps, string Message);

public sealed class StudioTiles : ScrollableControl
{
    const int LogicalTile = 56;
    const int LogicalGap = 4;
    const int LogicalInset = 6;
    const int LogicalHeaderGap = 6;

    readonly Dictionary<StudioStamp, Bitmap> _thumbs = new();
    readonly List<(Rectangle Bounds, string Title)> _headers = new();
    readonly List<(Rectangle Bounds, string Text)> _messages = new();
    readonly List<(Rectangle Bounds, StudioStamp Stamp)> _tiles = new();
    IReadOnlyList<StudioSection> _sections = Array.Empty<StudioSection>();
    int _hover = -1;
    int _pressed = -1;
    Point _pressedAt;
    bool _dragged;

    public const string DragFormat = "OcarinaNotes.Stamp";

    public static StudioStamp? Dragging { get; private set; }

    public event Action<StudioStamp>? Picked;

    public StudioTiles()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoScroll = true;
        BackColor = Kit.Raised;
        KitScrollbar.Thin(this);
        Kit.Follow(this, () =>
        {
            Arrange();
            Invalidate();
        });
    }

    int Tile => LogicalToDeviceUnits(LogicalTile);
    int Gap => LogicalToDeviceUnits(LogicalGap);
    int Inset => LogicalToDeviceUnits(LogicalInset);

    Font HeaderFont => Kit.Bold(Kit.BodySize, this);
    Font MessageFont => Kit.Regular(Kit.BodySize, this);

    public void Fill(IReadOnlyList<StudioSection> sections)
    {
        _sections = sections;
        AutoScrollPosition = Point.Empty;
        _hover = -1;
        Arrange();
        Invalidate();
    }

    public void Forget()
    {
        foreach (var thumb in _thumbs.Values)
            thumb.Dispose();
        _thumbs.Clear();
        _sections = Array.Empty<StudioSection>();
        Arrange();
        Invalidate();
    }

    void Arrange()
    {
        _headers.Clear();
        _messages.Clear();
        _tiles.Clear();
        var width = Math.Max(1, ClientSize.Width);
        var columns = Math.Max(1, (width - Gap) / (Tile + Gap));
        var used = columns * (Tile + Gap) - Gap;
        var left = Math.Max(Gap, (width - used) / 2);
        var headerHeight = Kit.MeasureText("Ag", HeaderFont, Size.Empty, TextFormatFlags.SingleLine).Height + LogicalToDeviceUnits(LogicalHeaderGap);
        var y = 0;
        foreach (var section in _sections)
        {
            y += Gap;
            _headers.Add((new Rectangle(left, y, used, headerHeight), section.Title));
            y += headerHeight + Gap;
            if (section.Stamps.Count == 0)
            {
                var text = section.Message;
                var height = Kit.MeasureText(text, MessageFont, new Size(used, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                _messages.Add((new Rectangle(left, y, used, height), text));
                y += height + Gap;
                continue;
            }
            for (var i = 0; i < section.Stamps.Count; i++)
                _tiles.Add((new Rectangle(left + i % columns * (Tile + Gap), y + i / columns * (Tile + Gap), Tile, Tile), section.Stamps[i]));
            y += (section.Stamps.Count + columns - 1) / columns * (Tile + Gap);
        }
        AutoScrollMinSize = new Size(0, y + Gap);
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        Arrange();
        Invalidate();
    }

    Rectangle OnScreen(Rectangle r) => new(r.X, r.Y + AutoScrollPosition.Y, r.Width, r.Height);

    int IndexAt(Point p)
    {
        for (var i = 0; i < _tiles.Count; i++)
            if (OnScreen(_tiles[i].Bounds).Contains(p))
                return i;
        return -1;
    }

    Bitmap Thumb(StudioStamp stamp)
    {
        if (_thumbs.TryGetValue(stamp, out var known))
            return known;
        var room = Tile - Inset * 2;
        var source = stamp.Bitmap;
        var scale = Math.Min(room / (float)source.Width, room / (float)source.Height);
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var thumb = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(thumb))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(source, new Rectangle(0, 0, width, height));
        }
        _thumbs[stamp] = thumb;
        return thumb;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Kit.Raised);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var (bounds, title) in _headers)
        {
            var r = OnScreen(bounds);
            if (r.Bottom < e.ClipRectangle.Top || r.Top > e.ClipRectangle.Bottom)
                continue;
            Kit.DrawText(g, title, HeaderFont, r, Kit.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using var line = new Pen(Kit.Frame, 1f);
            g.DrawLine(line, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);
        }
        foreach (var (bounds, text) in _messages)
            Kit.DrawText(g, text, MessageFont, OnScreen(bounds), Kit.Faint, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        for (var i = 0; i < _tiles.Count; i++)
        {
            var tile = OnScreen(_tiles[i].Bounds);
            if (tile.Bottom < e.ClipRectangle.Top || tile.Top > e.ClipRectangle.Bottom)
                continue;
            using (var path = Kit.Rounded(new RectangleF(tile.X + 0.5f, tile.Y + 0.5f, tile.Width - 1, tile.Height - 1), 5))
            {
                using (var fill = new SolidBrush(i == _hover ? Kit.HeaderBottom : Kit.Button))
                    g.FillPath(fill, path);
                using var edge = new Pen(i == _hover ? Kit.Rim : Kit.Frame, 1f);
                g.DrawPath(edge, path);
            }
            var thumb = Thumb(_tiles[i].Stamp);
            g.DrawImage(thumb, tile.X + (tile.Width - thumb.Width) / 2, tile.Y + (tile.Height - thumb.Height) / 2, thumb.Width, thumb.Height);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _dragged = false;
        _pressed = e.Button == MouseButtons.Left ? IndexAt(e.Location) : -1;
        _pressedAt = e.Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _pressed = -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed >= 0 && (e.Button & MouseButtons.Left) != 0)
        {
            var drag = SystemInformation.DragSize;
            if (Math.Abs(e.X - _pressedAt.X) > drag.Width / 2 || Math.Abs(e.Y - _pressedAt.Y) > drag.Height / 2)
            {
                var stamp = _tiles[_pressed].Stamp;
                _pressed = -1;
                _dragged = true;
                Dragging = stamp;
                try
                {
                    DoDragDrop(new DataObject(DragFormat, stamp.Name), DragDropEffects.Copy);
                }
                finally
                {
                    Dragging = null;
                }
                return;
            }
        }
        var index = IndexAt(e.Location);
        if (index == _hover)
            return;
        _hover = index;
        Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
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
        if (_dragged)
        {
            _dragged = false;
            return;
        }
        if (e.Button == MouseButtons.Left && IndexAt(e.Location) is var index and >= 0)
            Picked?.Invoke(_tiles[index].Stamp);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Invalidate();
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            Forget();
        base.Dispose(disposing);
    }
}

public sealed class StudioStack : Panel
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Control? Filler { get; set; }

    public StudioStack()
    {
        Margin = Padding.Empty;
        BackColor = Kit.Raised;
    }

    int HeightOf(Control control, int width)
    {
        if (control == Filler)
            return 0;
        if (control is Label label && !label.AutoSize)
            return Kit.MeasureText(label.Text, label.Font, new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 2;
        if (control.AutoSize)
            return control.GetPreferredSize(new Size(width, 0)).Height;
        return control.Height;
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var width = Math.Max(1, ClientSize.Width - Padding.Horizontal);
        var visible = Controls.Cast<Control>().Where(c => c.Visible).ToList();
        var heights = visible.Select(c => HeightOf(c, width - c.Margin.Horizontal)).ToList();
        var taken = visible.Select((c, i) => heights[i] + c.Margin.Vertical).Sum();
        var y = Padding.Top;
        for (var i = 0; i < visible.Count; i++)
        {
            var control = visible[i];
            var height = control == Filler ? Math.Max(0, ClientSize.Height - Padding.Vertical - taken) : heights[i];
            y += control.Margin.Top;
            control.SetBounds(Padding.Left + control.Margin.Left, y, width - control.Margin.Horizontal, height);
            y += height + control.Margin.Bottom;
        }
    }
}

public sealed class StudioChoice : Control
{
    bool _hover;
    bool _chosen;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Action<Graphics, Rectangle>? Preview { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int PreviewWidth { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Centered { get; set; }

    public StudioChoice()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        BackColor = Kit.Raised;
        Kit.Follow(this, Invalidate);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Chosen
    {
        get => _chosen;
        set
        {
            if (_chosen == value)
                return;
            _chosen = value;
            Invalidate();
        }
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(KitButton.Background(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rim = _chosen ? 2.5f : 1f;
        var bounds = new RectangleF(rim / 2 + 0.5f, rim / 2 + 0.5f, Width - rim - 1.5f, Height - rim - 1.5f);
        using (var path = Kit.Rounded(bounds, 6))
        {
            using (var fill = new SolidBrush(Enabled && (_hover || _chosen && Centered) ? Kit.HeaderBottom : Kit.Button))
                g.FillPath(fill, path);
            using var pen = new Pen(_chosen && Enabled ? Kit.Rim : Kit.Frame, rim);
            g.DrawPath(pen, path);
        }
        var left = LogicalToDeviceUnits(8);
        if (Preview is not null && Text.Length == 0)
        {
            var inset = LogicalToDeviceUnits(6);
            var icon = Rectangle.Inflate(ClientRectangle, -inset, -inset);
            if (icon.Width > 0 && icon.Height > 0)
                Preview(g, icon);
            return;
        }
        if (Preview is not null && PreviewWidth > 0)
        {
            var preview = new Rectangle(left, LogicalToDeviceUnits(6), LogicalToDeviceUnits(PreviewWidth), Math.Max(1, Height - LogicalToDeviceUnits(12)));
            var state = g.Save();
            g.SetClip(preview);
            Preview(g, preview);
            g.Restore(state);
            left = preview.Right + LogicalToDeviceUnits(10);
        }
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        var text = Centered
            ? new Rectangle(2, 0, Math.Max(0, Width - 4), Height)
            : new Rectangle(left, 0, Math.Max(0, Width - left - 6), Height);
        if (Centered)
            flags |= TextFormatFlags.HorizontalCenter;
        Kit.DrawText(g, Text, Kit.Bold(Kit.BodySize, this), text, Enabled ? Kit.Text : Kit.Faint, flags);
    }
}
