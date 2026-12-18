using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace OcarinaNotes;

public sealed class JournalRail : Control
{
    const int FullWidth = 248;
    const int NarrowWidth = 64;
    public const int HeadHeight = 76;
    const int Crest = 52;
    const float NameScale = 2.2f;
    const float NameLeast = 1f;
    const float NameStep = 0.1f;
    const int SlideMs = 300;
    const int SlideTick = 15;
    const string AppName = "Ocarina Notes";
    const int RowHeight = 44;
    const int RowLeast = 34;
    const int RowGap = 2;
    const int IconSize = 30;
    const int FootHeight = 48;
    const int Side = 12;
    const int Gap = 12;
    static readonly Color Back = Color.FromArgb(0x0F, 0x0B, 0x0A);

    enum Kind
    {
        Feature,
        Toggle,
        Foot
    }

    sealed record Row(Kind Kind, string Text, string? Icon, Color Tint, Action? Open, JournalPage? Page = null, bool Dim = false);

    readonly List<Row> _rows;
    readonly List<(Rectangle Bounds, Row Row)> _hits = new();
    readonly HashSet<JournalPage> _hidden = new();
    readonly ToolTip _tip = new() { ShowAlways = true };
    readonly Action<bool> _collapse;
    readonly Action<bool> _slide;
    readonly System.Windows.Forms.Timer _slideTimer = new() { Interval = SlideTick };
    JournalPage _selected = JournalPage.Overview;
    int _hover = -1;
    int _focus;
    string? _tipShown;
    bool _narrow;
    float _open;
    float _slideFrom;
    float _slideTo;
    long _slideStart;
    int _slideDur = 1;
    Font? _titleFont;
    Size _titleSize;
    bool _titleReady;

    public JournalRail(Action<JournalPage> navigate, bool narrow, Action<bool> collapse, Action<bool> slide)
    {
        _narrow = narrow;
        _open = narrow ? 0f : 1f;
        _slideFrom = _open;
        _slideTo = _open;
        _collapse = collapse;
        _slide = slide;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Back;
        TabStop = true;
        AccessibleRole = AccessibleRole.List;
        AccessibleName = "Ocarina Notes features";
        Kit.Style(_tip, this);
        _slideTimer.Tick += (_, _) =>
        {
            var t = Math.Clamp((Environment.TickCount64 - _slideStart) / (float)_slideDur, 0f, 1f);
            var done = t >= 1f;
            if (done)
            {
                _open = _slideTo;
                _slideTimer.Stop();
            }
            else
            {
                var e = 1f - t;
                _open = _slideFrom + (_slideTo - _slideFrom) * (1f - e * e * e);
            }
            Width = WidthFor(_open);
            Place();
            Invalidate();
            if (done)
                _slide(false);
            Parent?.Update();
        };
        _rows = JournalViews.All
            .Where(v => v.Offered && v.Row is not null && v.Page != JournalPage.Settings)
            .Select(v => new Row(Kind.Feature, v.Row!, v.Icon, v.Muted ? Kit.Muted : Kit.Text, () => navigate(v.Page), v.Page))
            .ToList();
        _rows.Add(new(Kind.Toggle, "Collapse", null, Kit.Muted, Toggle));
        _rows.Add(new(Kind.Foot, JournalViews.Of(JournalPage.Settings).Row!, null, Kit.Text, () => navigate(JournalPage.Settings), JournalPage.Settings));
        Width = WidthFor(_open);
        Kit.Follow(this, () =>
        {
            _titleReady = false;
            Width = WidthFor(_open);
            Place();
            Invalidate();
        });
    }

    int S(int value) => LogicalToDeviceUnits(value);

    int Header => S(HeadHeight);

    void Toggle()
    {
        _narrow = !_narrow;
        _tipShown = null;
        _tip.Hide(this);
        Kit.Forget(_tip);
        _slideFrom = _open;
        _slideTo = _narrow ? 0f : 1f;
        _slideStart = Environment.TickCount64;
        _slideDur = Math.Max(1, (int)Math.Round(SlideMs * Math.Abs(_slideTo - _slideFrom)));
        _slide(true);
        _slideTimer.Start();
        _collapse(_narrow);
    }

    int WidthFor(float open) => (int)Math.Round(S(NarrowWidth) + (S(FullWidth) - S(NarrowWidth)) * open);

    int SlideX(int narrowX, int expandedX) => (int)Math.Round(narrowX + (expandedX - narrowX) * _open);

    string? TipOf(Row row) => row.Kind switch
    {
        _ when _slideTimer.Enabled => null,
        Kind.Toggle => _narrow ? "Expand" : null,
        _ when _narrow => row.Text,
        _ => null
    };

    public void Select(JournalPage page)
    {
        if (_selected == page)
            return;
        _selected = page;
        Invalidate();
    }

    public void Hide(JournalPage page, bool hidden)
    {
        if (hidden ? !_hidden.Add(page) : !_hidden.Remove(page))
            return;
        _focus = 0;
        Place();
        Invalidate();
    }

    bool Selected(Row row) => row.Page == _selected;

    bool Shown(Row row) => row.Page is not { } page || !_hidden.Contains(page);

    List<int> Clickable() => _hits.Select((h, i) => (h, i)).Where(x => x.h.Row.Open is not null).Select(x => x.i).ToList();

    void Place()
    {
        _hits.Clear();
        var side = SlideX(S(8), S(Side));
        var y = Header + S(8);
        var width = Width - side * 2;
        var features = _rows.Count(r => r.Kind == Kind.Feature && Shown(r));
        var room = Height - y - S(FootHeight) * 2 - S(8);
        var least = features > 0 ? Math.Min(S(RowLeast), Math.Max(S(24), room / features - S(RowGap))) : S(RowLeast);
        var height = Math.Clamp(features == 0 ? S(RowHeight) : room / features - S(RowGap), least, S(RowHeight));
        foreach (var row in _rows.Where(Shown))
        {
            switch (row.Kind)
            {
                case Kind.Feature:
                    _hits.Add((new Rectangle(side, y, width, height), row));
                    y += height + S(RowGap);
                    break;
                case Kind.Toggle:
                    _hits.Add((new Rectangle(0, Height - S(FootHeight) * 2, Width - 1, S(FootHeight)), row));
                    break;
                case Kind.Foot:
                    _hits.Add((new Rectangle(0, Height - S(FootHeight), Width - 1, S(FootHeight)), row));
                    break;
            }
        }
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        Place();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Place();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var art = Kit.ArtOf(this);
        if (_hits.Count == 0)
            Place();
        using (var top = new LinearGradientBrush(new Rectangle(0, -1, Width, Header + 2), Kit.HeaderTop, Kit.HeaderBottom, LinearGradientMode.Vertical))
            g.FillRectangle(top, 0, 0, Width, Header);
        PaintTitle(g, art);
        var clickable = Clickable();
        for (var i = 0; i < _hits.Count; i++)
        {
            var (bounds, row) = _hits[i];
            var hovered = i == _hover && row.Open is not null;
            var focused = Focused && clickable.Count > 0 && clickable[Math.Clamp(_focus, 0, clickable.Count - 1)] == i;
            switch (row.Kind)
            {
                case Kind.Feature:
                    if (Selected(row) || hovered)
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        using var path = Kit.Rounded(bounds, S(6));
                        using var fill = new SolidBrush(Selected(row) ? Kit.TabSelected : Kit.Tab);
                        g.FillPath(fill, path);
                        g.SmoothingMode = SmoothingMode.None;
                    }
                    var size = Math.Min(S(IconSize), bounds.Height - S(8));
                    var iconX = SlideX((S(NarrowWidth) - size) / 2, S(Side) + S(10));
                    var icon = new Rectangle(iconX, bounds.Y + (bounds.Height - size) / 2, size, size);
                    JournalArt.DrawIcon(g, art, row.Icon!, row.Tint, icon, row.Dim, row.Tint);
                    var textX = icon.Right + S(Gap);
                    var textWidth = bounds.Right - textX - S(4);
                    if (textWidth > 0)
                    {
                        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
                        if (_open >= 1f)
                            flags |= TextFormatFlags.EndEllipsis;
                        Kit.DrawText(g, row.Text, Kit.Bold(Kit.BodySize * 1.1f, this), new Rectangle(textX, bounds.Y, textWidth, bounds.Height), row.Dim ? Kit.Plain : row.Tint, flags);
                    }
                    break;
                case Kind.Toggle:
                    if (hovered)
                        using (var fill = new SolidBrush(Kit.Tab))
                            g.FillRectangle(fill, bounds);
                    using (var edge = new Pen(Kit.Band))
                        g.DrawLine(edge, 0, bounds.Top, Width, bounds.Top);
                    var mark = S(14);
                    var markX = SlideX((S(NarrowWidth) - mark) / 2, S(Side) + S(10) + (S(IconSize) - mark) / 2);
                    Chevrons(g, new Rectangle(markX, bounds.Y + (bounds.Height - mark) / 2, mark, mark), !_narrow, hovered ? Kit.Text : row.Tint);
                    var toggleX = S(Side) + S(10) + S(IconSize) + S(Gap);
                    var toggleWidth = Width - toggleX - S(4);
                    if (toggleWidth > 0)
                        Kit.DrawText(g, row.Text, Kit.Bold(Kit.BodySize * 1.1f, this), new Rectangle(toggleX, bounds.Y, toggleWidth, bounds.Height), hovered ? Kit.Text : row.Tint, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    break;
                case Kind.Foot:
                    if (Selected(row) || hovered)
                        using (var fill = new SolidBrush(Selected(row) ? Kit.TabSelected : Kit.Tab))
                            g.FillRectangle(fill, bounds);
                    var cog = Math.Min(S(22), bounds.Height - S(12));
                    var cogX = SlideX((S(NarrowWidth) - cog) / 2, S(Side) + S(10) + (S(IconSize) - cog) / 2);
                    Cog(g, new Rectangle(cogX, bounds.Y + (bounds.Height - cog) / 2, cog, cog), row.Tint);
                    var footX = S(Side) + S(10) + S(IconSize) + S(Gap);
                    var footWidth = bounds.Right - footX - S(4);
                    if (footWidth > 0)
                        Kit.DrawText(g, row.Text, Kit.Bold(Kit.BodySize * 1.1f, this), new Rectangle(footX, bounds.Y, footWidth, bounds.Height), row.Tint, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    break;
            }
            if (focused)
                using (var ring = new Pen(Kit.Rim) { DashStyle = DashStyle.Dot })
                    g.DrawRectangle(ring, bounds.X + 1, bounds.Y + 1, bounds.Width - 3, bounds.Height - 3);
        }
        using (var edge = new Pen(Kit.Band))
            g.DrawLine(edge, Width - 1, 0, Width - 1, Height);
    }

    void PaintTitle(Graphics g, KitAssets? art)
    {
        var crest = Math.Min(S(Crest), S(NarrowWidth) - S(16));
        var gap = S(Gap);
        var crestBox = new Rectangle(Width - crest - SlideX((S(NarrowWidth) - crest) / 2, S(Side)), (Header - crest) / 2, crest, crest);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        if (!_titleReady)
        {
            _titleReady = true;
            var room = S(FullWidth) - S(Side) * 2 - crest - gap;
            for (var scale = NameScale; scale >= NameLeast; scale -= NameStep)
            {
                _titleFont = Kit.Glyphs(Kit.BodySize * scale, this);
                _titleSize = Kit.MeasureText(AppName, _titleFont, Size.Empty, flags);
                if (_titleSize.Width <= room && _titleSize.Height <= Header - S(16))
                    break;
            }
        }
        var roomWidth = S(FullWidth) - S(Side) * 2 - crest - gap;
        var textX = S(Side) + Math.Max(0, (roomWidth - _titleSize.Width) / 2);
        var visibleRight = crestBox.X - gap;
        if (visibleRight > textX)
        {
            var state = g.Save();
            g.SetClip(new Rectangle(0, 0, visibleRight, Header), CombineMode.Replace);
            Kit.DrawText(g, AppName, _titleFont!, new Rectangle(textX, (Header - _titleSize.Height) / 2, _titleSize.Width, _titleSize.Height), Kit.Rim, flags);
            g.Restore(state);
        }
        JournalArt.DrawIcon(g, art, KitArt.Crest, Kit.Rim, crestBox, false, Kit.Rim);
    }

    void Chevrons(Graphics g, Rectangle box, bool left, Color colour)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(colour, Math.Max(1.5f, S(2))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var half = box.Height / 2f;
        var step = box.Width * 0.42f;
        for (var i = 0; i < 2; i++)
        {
            var x = box.X + box.Width * 0.18f + i * step;
            var tip = left ? x : x + step * 0.9f;
            var back = left ? x + step * 0.9f : x;
            g.DrawLines(pen, new[] { new PointF(back, box.Y + half - half * 0.7f), new PointF(tip, box.Y + half), new PointF(back, box.Y + half + half * 0.7f) });
        }
        g.Restore(state);
    }

    static void Cog(Graphics g, Rectangle box, Color colour)
    {
        const int teeth = 8;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var cx = box.X + box.Width / 2f;
        var cy = box.Y + box.Height / 2f;
        var outer = box.Width / 2f;
        var inner = outer * 0.74f;
        var points = new List<PointF>();
        for (var i = 0; i < teeth; i++)
        {
            var a = Math.PI * 2 * i / teeth;
            var w = Math.PI / teeth;
            foreach (var (angle, r) in new[] { (a - w * 0.95, inner), (a - w * 0.5, outer), (a + w * 0.5, outer), (a + w * 0.95, inner) })
                points.Add(new PointF(cx + (float)(Math.Cos(angle) * r), cy + (float)(Math.Sin(angle) * r)));
        }
        using var path = new GraphicsPath(FillMode.Alternate);
        path.AddPolygon(points.ToArray());
        var hole = outer * 0.34f;
        path.AddEllipse(cx - hole, cy - hole, hole * 2, hole * 2);
        using (var fill = new SolidBrush(colour))
            g.FillPath(fill, path);
        g.Restore(state);
    }

    int HitAt(Point point)
    {
        for (var i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].Bounds.Contains(point))
                return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = HitAt(e.Location);
        if (hit != _hover)
        {
            _hover = hit;
            Cursor = hit >= 0 && _hits[hit].Row.Open is not null ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
        var tip = hit >= 0 ? TipOf(_hits[hit].Row) : null;
        if (tip == _tipShown)
            return;
        _tipShown = tip;
        if (tip is null)
        {
            _tip.Hide(this);
            Kit.Forget(_tip);
            return;
        }
        var bounds = _hits[hit].Bounds;
        if (_narrow)
            Kit.ShowTip(_tip, tip, this, Width + S(4), bounds.Top + S(6));
        else
            Kit.ShowTip(_tip, tip, this, bounds.Left, bounds.Bottom + S(4));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        _tipShown = null;
        _tip.Hide(this);
        Kit.Forget(_tip);
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left)
            return;
        var hit = HitAt(e.Location);
        if (hit < 0 || _hits[hit].Row.Open is not { } open)
            return;
        var clickable = Clickable();
        _focus = Math.Max(0, clickable.IndexOf(hit));
        open();
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Up or Keys.Down or Keys.Enter or Keys.Space || base.IsInputKey(keyData);

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (Focused && (keyData == Keys.Tab || keyData == (Keys.Tab | Keys.Shift)))
        {
            var count = Clickable().Count;
            var next = _focus + (keyData == Keys.Tab ? 1 : -1);
            if (next >= 0 && next < count)
            {
                _focus = next;
                Invalidate();
                return true;
            }
        }
        return base.ProcessDialogKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var clickable = Clickable();
        if (clickable.Count == 0)
            return;
        switch (e.KeyCode)
        {
            case Keys.Up:
                _focus = Math.Max(0, _focus - 1);
                Invalidate();
                break;
            case Keys.Down:
                _focus = Math.Min(clickable.Count - 1, _focus + 1);
                Invalidate();
                break;
            case Keys.Enter or Keys.Space:
                _hits[clickable[Math.Clamp(_focus, 0, clickable.Count - 1)]].Row.Open?.Invoke();
                break;
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _slideTimer.Dispose();
            Kit.Forget(_tip);
            _tip.Dispose();
        }
        base.Dispose(disposing);
    }
}

public static class JournalArt
{
    const float Grey = 0.85f;
    const float Bright = 0.65f;

    public static void DrawIcon(Graphics g, KitAssets? art, string name, Color tint, Rectangle box, bool dim, Color plain)
    {
        var piece = art?.Piece(name);
        var bitmap = piece is null ? null : piece.Mask is not null ? Kit.Tinted(art, name, tint) : piece.Bitmap;
        if (bitmap is null)
        {
            PlainDiamond(g, new PointF(box.X + box.Width / 2f, box.Y + box.Height / 2f), plain);
            return;
        }
        var source = piece!.Opaque;
        var scale = Math.Min(box.Width / (float)source.Width, box.Height / (float)source.Height);
        var w = source.Width * scale;
        var h = source.Height * scale;
        var target = new RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        if (dim)
        {
            using var attributes = new ImageAttributes();
            attributes.SetColorMatrix(Dimmed());
            g.DrawImage(bitmap, Rectangle.Round(target), source.X, source.Y, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
        }
        else
            g.DrawImage(bitmap, target, source, GraphicsUnit.Pixel);
        g.Restore(state);
    }

    public static void PlainDiamond(Graphics g, PointF centre, Color colour) => PlainDiamond(g, centre, colour, 5f);

    public static void StruckEye(Graphics g, PointF centre, float width, Color colour)
    {
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var half = width / 2f;
        var lid = width * 0.32f;
        var stroke = Math.Max(1.2f, width * 0.08f);
        using var pen = new Pen(colour, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var left = new PointF(centre.X - half, centre.Y);
        var right = new PointF(centre.X + half, centre.Y);
        g.DrawBezier(pen, left, new PointF(centre.X - half * 0.45f, centre.Y - lid), new PointF(centre.X + half * 0.45f, centre.Y - lid), right);
        g.DrawBezier(pen, left, new PointF(centre.X - half * 0.45f, centre.Y + lid), new PointF(centre.X + half * 0.45f, centre.Y + lid), right);
        var iris = width * 0.13f;
        g.DrawEllipse(pen, centre.X - iris, centre.Y - iris, iris * 2f, iris * 2f);
        g.DrawLine(pen, centre.X - half * 0.78f, centre.Y + half * 0.62f, centre.X + half * 0.78f, centre.Y - half * 0.62f);
        g.SmoothingMode = smoothing;
    }

    public static void PlainDiamond(Graphics g, PointF centre, Color colour, float r)
    {
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(colour);
        g.FillPolygon(fill, new[]
        {
            new PointF(centre.X, centre.Y - r), new PointF(centre.X + r, centre.Y),
            new PointF(centre.X, centre.Y + r), new PointF(centre.X - r, centre.Y)
        });
        g.SmoothingMode = smoothing;
    }

    static ColorMatrix Dimmed()
    {
        float[] luma = { 0.299f, 0.587f, 0.114f };
        var m = new float[5][];
        for (var i = 0; i < 5; i++)
            m[i] = new float[5];
        for (var row = 0; row < 3; row++)
            for (var col = 0; col < 3; col++)
            {
                var identity = row == col ? 1f : 0f;
                m[row][col] = (identity * (1 - Grey) + luma[row] * Grey) * Bright;
            }
        m[3][3] = 1;
        m[4][4] = 1;
        return new ColorMatrix(m);
    }
}
