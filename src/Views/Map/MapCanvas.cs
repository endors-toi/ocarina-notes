using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace OcarinaNotes;

public sealed class MapCanvas : Control
{
    const double ViewMargin = 24;
    const float MaxZoom = 4f;
    const float WheelStep = 1.2f;
    const int DragAfter = 4;
    const int SettleMs = 160;
    const int GlideMs = 450;
    const int GlideInterval = 15;
    const int MarkerSize = 44;
    const int LinkSize = 64;
    const int ListSize = 40;
    const float HitShare = 0.6f;
    const float StackShare = 0.45f;
    const int IconSource = 128;
    const float DoneShade = 0.82f;
    const float UnknownAlpha = 0.5f;
    const string MapIconPrefix = "MapIcon";
    const float LockedShade = 0.35f;
    const float LockedAlpha = 0.85f;
    const float RingShare = 0.06f;
    const float CheckShare = 0.62f;
    static readonly Color Outline = Color.FromArgb(0x52, 0x1C, 0x07);
    static readonly RectangleF Disc = new(28, 28, 72, 72);
    static readonly RectangleF CheckDisc = new(69.5f, 30f, 31f, 31f);
    static readonly RectangleF QuestionBox = new(64, 8, 56, 56);
    static readonly Rectangle Whole = new(0, 0, IconSource, IconSource);
    static readonly Dictionary<ItemKind, (string? Shown, string? Done, string Letter)> Kinds = new()
    {
        [ItemKind.Chest] = (KitArt.ChestMarker, KitArt.ChestDoneMarker, "C"),
        [ItemKind.HeartPiece] = (KitArt.HeartPieceMarker, KitArt.HeartPieceDoneMarker, "H"),
        [ItemKind.GoldSkulltula] = (KitArt.SkulltulaMarker, KitArt.SkulltulaDoneMarker, "S"),
        [ItemKind.DekuScrub] = (KitArt.ScrubMarker, null, "D"),
        [ItemKind.GossipStone] = (KitArt.GossipIcon, null, "G"),
        [ItemKind.HiddenHole] = (null, null, "O"),
        [ItemKind.SoftSoil] = (KitArt.SoilMarker, null, "B")
    };
    static readonly Dictionary<ItemKind, string> Pictures = new()
    {
        [ItemKind.HiddenHole] = "icons.hole.png"
    };
    static readonly Dictionary<ItemKind, Bitmap?> Embedded = new();
    static readonly Dictionary<(ItemKind, int), Bitmap> Plain = new();

    string? _message;
    string? _detail;
    string? _listTitle;
    IReadOnlyList<(ItemKind Kind, ItemState State, string Text)> _list = Array.Empty<(ItemKind, ItemState, string)>();
    MapArt? _art;
    IReadOnlyList<MapMarker> _markers = Array.Empty<MapMarker>();
    (double U, double V, double FX, double FZ)? _link;
    RectangleF _view;
    Bitmap? _scaled;
    (MapArt? Art, RectangleF View, Size Size, float Zoom, PointF Pan) _scaledFor;
    bool _scaledFine;
    float _zoom = 1f;
    PointF _pan;
    Point? _press;
    PointF _pressPan;
    bool _dragging;
    RectangleF? _frame;
    bool _home = true;
    (float Zoom, PointF Pan, float ToZoom, PointF ToPan, DateTime Started)? _glide;
    readonly System.Windows.Forms.Timer _glider;
    readonly System.Windows.Forms.Timer _settle;
    readonly List<(RectangleF Bounds, ItemKind Kind, ItemState State, int? Age)> _hits = new();
    int _over = -1;
    static readonly Dictionary<(ItemKind, ItemState, int), Bitmap> Marked = new();
    Bitmap? _linkIcon;
    Bitmap? _linkScaled;
    Bitmap? _paper;
    (Bitmap? Source, Size Size) _paperFor;
    bool _bare;

    static MapCanvas() => Kit.Changed += Forget;

    public MapCanvas()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Parchment;
        ForeColor = Kit.Ink;
        _settle = new System.Windows.Forms.Timer { Interval = SettleMs };
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            Invalidate();
        };
        _glider = new System.Windows.Forms.Timer { Interval = GlideInterval };
        _glider.Tick += (_, _) => Glide();
        Kit.Follow(this, () =>
        {
            _scaledFor = default;
            Invalidate(true);
        });
    }

    void PaintPaper(Graphics g)
    {
        var source = Kit.Piece(Kit.ArtOf(this), KitArt.Paper);
        if (source is null || ClientSize.Width < 1 || ClientSize.Height < 1)
        {
            g.Clear(Kit.Parchment);
            return;
        }
        if (_paper is null || _paperFor != (source, ClientSize))
        {
            _paper?.Dispose();
            _paper = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
            using var pg = Graphics.FromImage(_paper);
            pg.Clear(Kit.Parchment);
            pg.InterpolationMode = InterpolationMode.HighQualityBicubic;
            pg.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var scale = Math.Max(ClientSize.Width / (float)source.Width, ClientSize.Height / (float)source.Height);
            var width = source.Width * scale;
            var height = source.Height * scale;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            pg.DrawImage(source, Rectangle.Round(new RectangleF((ClientSize.Width - width) / 2, (ClientSize.Height - height) / 2, width, height)),
                0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
            _paperFor = (source, ClientSize);
        }
        g.DrawImageUnscaled(_paper, 0, 0);
    }

    public void ShowMessage(string message, string? detail = null)
    {
        _message = message;
        _detail = detail;
        _art = null;
        _listTitle = null;
        _markers = Array.Empty<MapMarker>();
        _link = null;
        _over = -1;
        Invalidate(true);
    }

    public void ShowList(string title, IReadOnlyList<(ItemKind Kind, ItemState State, string Text)> rows)
    {
        _message = null;
        _art = null;
        _listTitle = title;
        _list = rows;
        _markers = Array.Empty<MapMarker>();
        _link = null;
        _over = -1;
        Invalidate(true);
    }

    public void ShowMap(MapArt art, IReadOnlyList<MapMarker> markers, (double U, double V, double FX, double FZ)? link, RectangleF? frame = null)
    {
        _message = null;
        _listTitle = null;
        var view = new RectangleF(art.Opaque.X, art.Opaque.Y, art.Opaque.Width, art.Opaque.Height);
        foreach (var marker in markers)
            view = RectangleF.Union(view, new RectangleF((float)(marker.U - ViewMargin), (float)(marker.V - ViewMargin), (float)(ViewMargin * 2), (float)(ViewMargin * 2)));
        var glide = frame != _frame && _frame is not null && frame is not null && ReferenceEquals(_art, art) && _view == view;
        var moved = frame != _frame || _view != view;
        _art = art;
        _view = view;
        _markers = markers;
        _link = link;
        _frame = frame;
        if (_home && moved)
            GoHome(glide);
        Invalidate(true);
    }

    (float Zoom, PointF Pan) Home()
    {
        if (_frame is not { } frame || _view.Width <= 0 || _view.Height <= 0 || frame.Width <= 0 || frame.Height <= 0 || ClientSize.Width < 1 || ClientSize.Height < 1)
            return (1f, PointF.Empty);
        var whole = Math.Min(ClientSize.Width / _view.Width, ClientSize.Height / _view.Height);
        var zoom = Math.Clamp(Math.Min(ClientSize.Width / frame.Width, ClientSize.Height / frame.Height) / whole, 1f, MostZoom(1f));
        var x = (ClientSize.Width - _view.Width * whole) / 2 - _view.X * whole;
        var y = (ClientSize.Height - _view.Height * whole) / 2 - _view.Y * whole;
        var centre = new PointF(frame.X + frame.Width / 2, frame.Y + frame.Height / 2);
        var pan = new PointF(ClientSize.Width / 2f - (x + centre.X * whole) * zoom, ClientSize.Height / 2f - (y + centre.Y * whole) * zoom);
        return (zoom, Clamped(pan, zoom));
    }

    float HomeZoom => Home().Zoom;

    float MostZoom(float home) => Math.Max(MaxZoom, home * 2);

    void GoHome(bool glide)
    {
        _home = true;
        var (zoom, pan) = Home();
        if (!glide || !IsHandleCreated || !Visible)
        {
            _glider.Stop();
            _glide = null;
            _zoom = zoom;
            _pan = pan;
            Moved();
            return;
        }
        _glide = (_zoom, _pan, zoom, pan, DateTime.UtcNow);
        _glider.Start();
    }

    void Glide()
    {
        if (_glide is not { } glide)
        {
            _glider.Stop();
            return;
        }
        var t = Math.Clamp((float)(DateTime.UtcNow - glide.Started).TotalMilliseconds / GlideMs, 0f, 1f);
        var eased = 1 - (1 - t) * (1 - t) * (1 - t);
        _zoom = glide.Zoom + (glide.ToZoom - glide.Zoom) * eased;
        _pan = new PointF(glide.Pan.X + (glide.ToPan.X - glide.Pan.X) * eased, glide.Pan.Y + (glide.ToPan.Y - glide.Pan.Y) * eased);
        if (t >= 1)
        {
            _glide = null;
            _glider.Stop();
        }
        Moved();
    }

    void StopGlide()
    {
        _glider.Stop();
        _glide = null;
    }

    public bool Showing(MapArt art) => ReferenceEquals(_art, art) || ReferenceEquals(_scaledFor.Art, art);

    public MapArt? Art => _art;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<Point, bool>? PassThrough { get; set; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Bare
    {
        get => _bare;
        set
        {
            if (value == _bare)
                return;
            _bare = value;
            _scaledFor = default;
            Invalidate(true);
        }
    }

    public bool HitsMarker(Point point) => _hits.Any(h => h.Bounds.Contains(point));

    public bool Zoomed => !_home && _zoom > HomeZoom + 1e-3f;

    public void ResetZoom()
    {
        _frame = null;
        _dragging = false;
        _press = null;
        StopGlide();
        _home = true;
        if (_zoom == 1f && _pan == PointF.Empty)
            return;
        _zoom = 1f;
        _pan = PointF.Empty;
        Invalidate(true);
    }

    void ZoomAt(PointF at, float zoom)
    {
        StopGlide();
        zoom = Math.Clamp(zoom, 1f, MostZoom(HomeZoom));
        if (zoom == _zoom)
            return;
        var fx = (at.X - _pan.X) / _zoom;
        var fy = (at.Y - _pan.Y) / _zoom;
        _zoom = zoom;
        _pan = Clamped(new PointF(at.X - fx * zoom, at.Y - fy * zoom));
        _home = false;
        Moved();
    }

    PointF Clamped(PointF pan) => Clamped(pan, _zoom);

    PointF Clamped(PointF pan, float zoom) => new(
        Math.Clamp(pan.X, ClientSize.Width * (1 - zoom), 0f),
        Math.Clamp(pan.Y, ClientSize.Height * (1 - zoom), 0f));

    void Moved()
    {
        _settle.Stop();
        _settle.Start();
        Invalidate(true);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_art is null || _listTitle is not null)
            return;
        ZoomAt(e.Location, _zoom * MathF.Pow(WheelStep, e.Delta / 120f));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _zoom <= 1f)
            return;
        _press = e.Location;
        _pressPan = _pan;
        _dragging = false;
        if (_over >= 0)
        {
            _over = -1;
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_press is { } press && (e.Button & MouseButtons.Left) != 0)
        {
            var dx = e.X - press.X;
            var dy = e.Y - press.Y;
            if (!_dragging && Math.Abs(dx) <= LogicalToDeviceUnits(DragAfter) && Math.Abs(dy) <= LogicalToDeviceUnits(DragAfter))
                return;
            _dragging = true;
            _home = false;
            StopGlide();
            Cursor = Cursors.SizeAll;
            _pan = Clamped(new PointF(_pressPan.X + dx, _pressPan.Y + dy));
            Moved();
            return;
        }
        var over = AtMarker(e.Location);
        if (over == _over)
            return;
        _over = over;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_over < 0)
            return;
        _over = -1;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _press = null;
        if (!_dragging)
            return;
        _dragging = false;
        Cursor = Cursors.Default;
    }

    protected override void OnDoubleClick(EventArgs e)
    {
        base.OnDoubleClick(e);
        GoHome(false);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_home)
        {
            StopGlide();
            (_zoom, _pan) = Home();
        }
        else
            _pan = Clamped(_pan);
    }

    protected override void WndProc(ref Message m)
    {
        const int hitTest = 0x84;
        const int transparent = -1;
        if (m.Msg == hitTest && PassThrough is { } through)
        {
            var at = PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16))));
            if (through(at))
            {
                m.Result = (IntPtr)transparent;
                return;
            }
        }
        base.WndProc(ref m);
    }

    public static Bitmap KindIcon(ItemKind kind, int size)
    {
        lock (Plain)
        {
            if (Plain.TryGetValue((kind, size), out var known))
                return known;
            using var full = new Bitmap(IconSource, IconSource, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(full))
            {
                Smooth(g);
                using var face = Face(kind, Kit.Art);
                g.DrawImage(face, Whole);
            }
            var icon = Scaled(full, size);
            Plain[(kind, size)] = icon;
            return icon;
        }
    }

    static void Forget()
    {
        lock (Plain)
        {
            foreach (var icon in Plain.Values)
                icon.Dispose();
            Plain.Clear();
        }
        lock (Marked)
        {
            foreach (var icon in Marked.Values)
                icon.Dispose();
            Marked.Clear();
        }
    }

    (float Scale, float X, float Y) Fit()
    {
        var scale = Math.Min(ClientSize.Width / _view.Width, ClientSize.Height / _view.Height);
        var x = (ClientSize.Width - _view.Width * scale) / 2 - _view.X * scale;
        var y = (ClientSize.Height - _view.Height * scale) / 2 - _view.Y * scale;
        return (scale * _zoom, x * _zoom + _pan.X, y * _zoom + _pan.Y);
    }

    protected override void OnPaint(PaintEventArgs e) => Render(e.Graphics);

    public void Render(Graphics g)
    {
        if (!_bare || _art is null || _listTitle is not null)
            PaintPaper(g);
        _hits.Clear();
        if (_listTitle is not null)
        {
            PaintList(g);
            return;
        }
        if (_art is null || ClientSize.Width < 8 || ClientSize.Height < 8)
        {
            PaintMessage(g);
            return;
        }
        var (scale, ox, oy) = Fit();
        var fine = !_settle.Enabled;
        var key = (_art, _view, ClientSize, _zoom, _pan);
        if (_scaled is null || _scaledFor != key || (fine && !_scaledFine))
        {
            if (_scaled is null || _scaled.Size != ClientSize)
            {
                _scaled?.Dispose();
                _scaled = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
            }
            using (var sg = Graphics.FromImage(_scaled))
            {
                sg.Clear(Color.Transparent);
                if (!_bare)
                    PaintPaper(sg);
                sg.InterpolationMode = fine ? InterpolationMode.HighQualityBicubic : InterpolationMode.Bilinear;
                sg.PixelOffsetMode = fine ? PixelOffsetMode.HighQuality : PixelOffsetMode.Half;
                sg.CompositingQuality = fine ? CompositingQuality.HighQuality : CompositingQuality.HighSpeed;
                using var attributes = new ImageAttributes();
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                var bitmap = _art.Bitmap;
                var source = RectangleF.Intersect(new RectangleF(-ox / scale, -oy / scale, ClientSize.Width / scale, ClientSize.Height / scale), new RectangleF(0, 0, bitmap.Width, bitmap.Height));
                if (source.Width > 0 && source.Height > 0)
                {
                    var target = Rectangle.Round(new RectangleF(ox + source.X * scale, oy + source.Y * scale, source.Width * scale, source.Height * scale));
                    sg.DrawImage(bitmap, target, (target.X - ox) / scale, (target.Y - oy) / scale, target.Width / scale, target.Height / scale, GraphicsUnit.Pixel, attributes);
                }
            }
            _scaledFor = key;
            _scaledFine = fine;
        }
        g.DrawImageUnscaled(_scaled, 0, 0);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var size = (int)Math.Round(MarkerSize * DeviceDpi / 96f);
        var reach = size * HitShare / 2;
        var stacked = new List<PointF>();
        foreach (var marker in _markers.OrderBy(m => m.Locked ? 0 : 1).ThenBy(m => m.State switch { ItemState.Shown => 0, ItemState.Done => 1, _ => 2 }))
        {
            var at = new PointF(ox + (float)marker.U * scale, oy + (float)marker.V * scale);
            if (marker.State != ItemState.Shown)
            {
                var below = stacked.Count(p => Math.Abs(p.X - at.X) < size * StackShare && Math.Abs(p.Y - at.Y) < size * StackShare);
                stacked.Add(at);
                at = new PointF(at.X + below * size * StackShare, at.Y);
            }
            PaintMarker(g, marker.Kind, marker.State, marker.FloorUnknown, at, size, marker.Locked);
            _hits.Add((new RectangleF(at.X - reach, at.Y - reach, reach * 2, reach * 2), marker.Kind, marker.State, marker.Age));
        }
        if (_link is { } link)
            PaintLink(g, new PointF(ox + (float)link.U * scale, oy + (float)link.V * scale), link.FX, link.FZ, (int)Math.Round(LinkSize * DeviceDpi / 96f));
        g.SmoothingMode = SmoothingMode.None;
        PaintLegend(g);
    }

    int AtMarker(Point point)
    {
        for (var i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].Bounds.Contains(point))
                return i;
        return -1;
    }

    void PaintLegend(Graphics g)
    {
        if (_over < 0 || _over >= _hits.Count)
            return;
        var (bounds, kind, state, age) = _hits[_over];
        var text = LinkWatch.Legend(kind, state) + LinkWatch.AgeText(age);
        var font = Kit.Regular(Kit.BodySize, this);
        var size = Kit.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        var pad = LogicalToDeviceUnits(6);
        var gap = LogicalToDeviceUnits(4);
        var width = size.Width + pad * 2;
        var height = size.Height + pad;
        var marker = (int)Math.Round(MarkerSize * DeviceDpi / 96f);
        var centre = bounds.Y + bounds.Height / 2;
        var x = (int)Math.Round(bounds.X + bounds.Width / 2 - width / 2f);
        var y = (int)Math.Round(centre - marker / 2f - height - gap);
        if (y < 0)
            y = (int)Math.Round(centre + marker / 2f + gap);
        x = Math.Clamp(x, 0, Math.Max(0, ClientSize.Width - width));
        y = Math.Clamp(y, 0, Math.Max(0, ClientSize.Height - height));
        var box = new Rectangle(x, y, width, height);
        var state0 = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Kit.Rounded(box, LogicalToDeviceUnits(4)))
        using (var fill = new SolidBrush(Color.FromArgb(235, Kit.Parchment)))
        using (var edge = new Pen(Kit.InkLine))
        {
            g.FillPath(fill, path);
            g.DrawPath(edge, path);
        }
        g.Restore(state0);
        Kit.DrawText(g, text, font, new Rectangle(box.X + pad, box.Y + pad / 2, size.Width + 1, size.Height), Kit.Ink,
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    void PaintMessage(Graphics g)
    {
        var text = _message ?? "";
        if (_detail is not null)
            text += Environment.NewLine + _detail;
        Kit.DrawText(g, text, Font, ClientRectangle, Kit.Ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }

    void PaintList(Graphics g)
    {
        var line = Font.Height + 6;
        var y = 12;
        var bold = Kit.Bold(Font.SizeInPoints, this);
        Kit.DrawText(g, _listTitle, bold, new Point(14, y), Kit.Ink);
        y += line + 4;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var size = (int)Math.Round(ListSize * DeviceDpi / 96f);
        line = Math.Max(line, size * 7 / 10);
        foreach (var (kind, state, text) in _list)
        {
            PaintMarker(g, kind, state, false, new PointF(10 + size / 2f, y + line / 2f), size, false);
            Kit.DrawText(g, text, Font, new Point(4 + size, y + (line - Font.Height) / 2), state == ItemState.Done ? Kit.InkLine : Kit.Ink);
            y += line;
            if (y > ClientSize.Height)
                break;
        }
    }

    void PaintMarker(Graphics g, ItemKind kind, ItemState state, bool floorUnknown, PointF at, int size, bool locked)
    {
        var icon = MarkerIcon(kind, state, size);
        var x = (int)Math.Round(at.X - size / 2f);
        var y = (int)Math.Round(at.Y - size / 2f);
        if (locked)
        {
            using var tone = Matrix(LockedShade, LockedShade, LockedShade, LockedAlpha);
            g.DrawImage(icon, new Rectangle(x, y, icon.Width, icon.Height), 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, tone);
        }
        else
            g.DrawImageUnscaled(icon, x, y);
        if (!floorUnknown)
            return;
        using var ring = new Pen(Color.FromArgb(230, 255, 255, 222), Math.Max(1.5f, size / 22f)) { DashStyle = DashStyle.Dash };
        var r = size * 0.42f;
        g.DrawEllipse(ring, at.X - r, at.Y - r, r * 2, r * 2);
    }

    public static Bitmap MarkerIcon(ItemKind kind, ItemState state, int size)
    {
        lock (Marked)
            return Marking(kind, state, size);
    }

    static Bitmap Marking(ItemKind kind, ItemState state, int size)
    {
        if (Marked.TryGetValue((kind, state, size), out var cached))
            return cached;
        var art = Kit.Art;
        var done = Kinds[kind].Done;
        using var full = new Bitmap(IconSource, IconSource, PixelFormat.Format32bppPArgb);
        using (var fg = Graphics.FromImage(full))
        {
            Smooth(fg);
            if (state == ItemState.Done && done is not null && Usable(kind, state, art) && art!.Piece(done) is { } finished)
                fg.DrawImage(finished.Bitmap, Whole);
            else
            {
                var game = Usable(kind, state, art);
                using (var face = Face(kind, game ? art : null))
                {
                    var shade = state == ItemState.Done ? DoneShade : 1f;
                    var alpha = state == ItemState.Unknown ? UnknownAlpha : 1f;
                    using var tone = Matrix(shade, shade, shade, alpha);
                    fg.DrawImage(face, Whole, 0, 0, IconSource, IconSource, GraphicsUnit.Pixel, tone);
                }
                if (state == ItemState.Done)
                    Badge(fg, game ? art : null);
                else if (state == ItemState.Unknown)
                    Question(fg, game ? art : null);
            }
        }
        var icon = Scaled(full, size);
        Marked[(kind, state, size)] = icon;
        return icon;
    }

    static bool Usable(ItemKind kind, ItemState state, KitAssets? art)
    {
        if (art is null)
            return false;
        var (shown, done, _) = Kinds[kind];
        if (shown is null || art.Piece(shown) is null)
            return false;
        if (state == ItemState.Done && art.Piece(done ?? KitArt.ChestDoneMarker) is null)
            return false;
        return state != ItemState.Unknown || art.Piece(KitArt.QuizIcon) is not null;
    }

    static Bitmap Face(ItemKind kind, KitAssets? art)
    {
        var (shown, done, letter) = Kinds[kind];
        var face = new Bitmap(IconSource, IconSource, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(face);
        Smooth(g);
        if (Picture(kind) is { } picture)
        {
            g.DrawImage(picture, Whole);
            return face;
        }
        if (shown is null || art?.Piece(shown) is not { } piece)
        {
            Ringed(g, Kit.Parchment, Kit.Rim);
            using var path = LetterPath(letter, RectangleF.Inflate(Disc, -Disc.Width * 0.24f, -Disc.Height * 0.24f));
            using var ink = new SolidBrush(Kit.Ink);
            g.FillPath(ink, path);
            return face;
        }
        if (done is not null || shown.StartsWith(MapIconPrefix, StringComparison.Ordinal))
        {
            g.DrawImage(piece.Bitmap, Whole);
            return face;
        }
        var source = piece.Opaque.IsEmpty ? new Rectangle(Point.Empty, piece.Bitmap.Size) : piece.Opaque;
        var room = Disc.Width;
        var k = room / Math.Max(source.Width, source.Height);
        var width = source.Width * k;
        var height = source.Height * k;
        var target = new RectangleF(Disc.X + (Disc.Width - width) / 2f, Disc.Y + (Disc.Height - height) / 2f, width, height);
        g.DrawImage(piece.Bitmap, target, source, GraphicsUnit.Pixel);
        return face;
    }

    static Bitmap? Picture(ItemKind kind)
    {
        if (!Pictures.TryGetValue(kind, out var name))
            return null;
        lock (Embedded)
        {
            if (Embedded.TryGetValue(kind, out var known))
                return known;
            using var stream = typeof(MapCanvas).Assembly.GetManifestResourceStream(name);
            Bitmap? picture = null;
            if (stream is not null)
                using (var decoded = new Bitmap(stream))
                    picture = new Bitmap(decoded);
            Embedded[kind] = picture;
            return picture;
        }
    }

    static void Ringed(Graphics g, Color fill, Color ring)
    {
        var width = Disc.Width * RingShare;
        var inner = RectangleF.Inflate(Disc, -width / 2f, -width / 2f);
        using (var brush = new SolidBrush(fill))
            g.FillEllipse(brush, inner);
        using var pen = new Pen(ring, width);
        g.DrawEllipse(pen, inner);
    }

    static void Badge(Graphics g, KitAssets? art)
    {
        using (var disc = new SolidBrush(Outline))
            g.FillEllipse(disc, CheckDisc);
        if (art?.Piece(KitArt.ChestDoneMarker) is { } done)
        {
            using var inner = new GraphicsPath();
            inner.AddEllipse(RectangleF.Inflate(CheckDisc, -1f, -1f));
            var state = g.Save();
            g.SetClip(inner);
            g.DrawImage(done.Bitmap, Whole);
            g.Restore(state);
            return;
        }
        var box = RectangleF.Inflate(CheckDisc, -CheckDisc.Width * (1 - CheckShare) / 2f, -CheckDisc.Height * (1 - CheckShare) / 2f);
        using var pen = new Pen(Color.White, CheckDisc.Width * 0.12f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLines(pen, new[]
        {
            new PointF(box.Left + box.Width * 0.08f, box.Top + box.Height * 0.55f),
            new PointF(box.Left + box.Width * 0.38f, box.Top + box.Height * 0.85f),
            new PointF(box.Left + box.Width * 0.95f, box.Top + box.Height * 0.15f)
        });
    }

    static void Question(Graphics g, KitAssets? art)
    {
        if (Kit.Tinted(art, KitArt.QuizIcon, Kit.Ink) is { } mark)
        {
            DrawFitted(g, mark, Kit.Opaque(art, KitArt.QuizIcon), QuestionBox);
            return;
        }
        using var path = LetterPath("?", RectangleF.Inflate(QuestionBox, -QuestionBox.Width * 0.12f, -QuestionBox.Height * 0.12f));
        using var ink = new SolidBrush(Kit.Ink);
        g.FillPath(ink, path);
    }

    static void DrawFitted(Graphics g, Bitmap mark, Rectangle opaque, RectangleF box)
    {
        var source = opaque.IsEmpty ? new Rectangle(Point.Empty, mark.Size) : opaque;
        var k = Math.Min(box.Width / source.Width, box.Height / source.Height);
        var width = source.Width * k;
        var height = source.Height * k;
        g.DrawImage(mark, new RectangleF(box.X + (box.Width - width) / 2f, box.Y + (box.Height - height) / 2f, width, height), source, GraphicsUnit.Pixel);
    }

    static GraphicsPath LetterPath(string text, RectangleF box)
    {
        var path = new GraphicsPath();
        path.AddString(text, Kit.Bold(Kit.BodySize).FontFamily, (int)FontStyle.Regular, 100f, PointF.Empty, StringFormat.GenericTypographic);
        var bounds = path.GetBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return path;
        var k = Math.Min(box.Width / bounds.Width, box.Height / bounds.Height);
        using var fit = new Matrix();
        fit.Translate(box.X + box.Width / 2f, box.Y + box.Height / 2f);
        fit.Scale(k, k);
        fit.Translate(-(bounds.X + bounds.Width / 2f), -(bounds.Y + bounds.Height / 2f));
        path.Transform(fit);
        return path;
    }

    static void Smooth(Graphics g)
    {
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.SmoothingMode = SmoothingMode.AntiAlias;
    }

    static Bitmap Scaled(Image source, int size)
    {
        var icon = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(icon);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(source, new Rectangle(0, 0, size, size));
        return icon;
    }

    static ImageAttributes Matrix(float r, float gr, float b, float a)
    {
        var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix(new[]
        {
            new[] { r, 0f, 0f, 0f, 0f },
            new[] { 0f, gr, 0f, 0f, 0f },
            new[] { 0f, 0f, b, 0f, 0f },
            new[] { 0f, 0f, 0f, a, 0f },
            new[] { 0f, 0f, 0f, 0f, 1f }
        }));
        return attributes;
    }

    void PaintLink(Graphics g, PointF at, double fx, double fz, int size)
    {
        var length = Math.Sqrt(fx * fx + fz * fz);
        var angle = length > 1e-6 ? (float)(Math.Atan2(fx, -fz) * 180 / Math.PI) : 0f;
        if (_linkIcon is not null)
        {
            if (_linkScaled is null || _linkScaled.Width != size)
            {
                _linkScaled?.Dispose();
                _linkScaled = Scaled(_linkIcon, size);
            }
            var state = g.Save();
            g.TranslateTransform(at.X, at.Y);
            g.RotateTransform(angle);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(_linkScaled, -size / 2f, -size / 2f, size, size);
            g.Restore(state);
            return;
        }
        var (dx, dy) = length > 1e-6 ? ((float)(fx / length), (float)(fz / length)) : (0f, -1f);
        var (px, py) = (-dy, dx);
        var arm = size * 0.25f;
        var points = new[]
        {
            new PointF(at.X + dx * arm * 1.3f, at.Y + dy * arm * 1.3f),
            new PointF(at.X - dx * arm * 0.8f + px * arm * 0.85f, at.Y - dy * arm * 0.8f + py * arm * 0.85f),
            new PointF(at.X - dx * arm * 0.35f, at.Y - dy * arm * 0.35f),
            new PointF(at.X - dx * arm * 0.8f - px * arm * 0.85f, at.Y - dy * arm * 0.8f - py * arm * 0.85f)
        };
        using var fill = new SolidBrush(Color.FromArgb(200, 30, 30));
        using var outline = new Pen(Color.FromArgb(240, 255, 255, 222), 2f) { LineJoin = LineJoin.Round };
        g.FillPolygon(fill, points);
        g.DrawPolygon(outline, points);
    }

    public void SetLinkIcon(Bitmap icon)
    {
        _linkIcon?.Dispose();
        _linkIcon = icon;
        _linkScaled?.Dispose();
        _linkScaled = null;
        Invalidate(true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _settle.Dispose();
            _glider.Dispose();
            _scaled?.Dispose();
            _paper?.Dispose();
            _linkIcon?.Dispose();
            _linkScaled?.Dispose();
        }
        base.Dispose(disposing);
    }
}
