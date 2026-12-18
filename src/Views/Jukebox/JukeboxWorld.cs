using System.Drawing.Drawing2D;

namespace OcarinaNotes;

sealed class JukeboxWorld : Control
{
    const string Art = "MapTexWorldAll_00";
    const string LinkIcon = "MapIconPlayer_01";
    const int ArtWidth = 2304;
    const int ArtHeight = 1680;
    const float LayoutWidth = 7680;
    const float LayoutHeight = 5600;
    const float MaxZoom = 4;
    const float Glide = 0.5f;
    const int DragAfter = 4;
    const int LinkSide = 30;

    sealed record Pin(int Place, PointF At, RectangleF Plaque, bool Label);

    readonly Jukebox _jukebox;
    readonly MapCatalog _maps;
    readonly MessageNames _names;
    readonly Logger _log;
    readonly List<Pin> _pins = new();
    Bitmap? _art;
    Bitmap? _link;
    bool _loading;
    float _zoom = 1;
    PointF _centre = new(0.5f, 0.5f);
    Point _pressedAt;
    PointF _pressedCentre;
    bool _pressed;
    bool _dragging;
    int _hover = -1;
    int _shownPlace = -1;
    PointF _from;
    PointF _to;
    float _glide = 1;

    public JukeboxWorld(Jukebox jukebox, MapCatalog maps, MessageNames names, Logger log)
    {
        _jukebox = jukebox;
        _maps = maps;
        _names = names;
        _log = log;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Kit.Body;
        Kit.Follow(this, Invalidate);
    }

    int S(int value) => LogicalToDeviceUnits(value);

    static PointF Normal(JukeboxPlace place) => new((place.X + LayoutWidth / 2) / LayoutWidth, (LayoutHeight / 2 - place.Y) / LayoutHeight);

    float Fit => Math.Min(Width / (float)ArtWidth, Height / (float)ArtHeight);

    float Zoomed => Fit * _zoom;

    SizeF MapSize => new(ArtWidth * Zoomed, ArtHeight * Zoomed);

    PointF ToScreen(PointF n) => new(Width / 2f + (n.X - _centre.X) * MapSize.Width, Height / 2f + (n.Y - _centre.Y) * MapSize.Height);

    PointF ToMap(PointF p) => new(_centre.X + (p.X - Width / 2f) / MapSize.Width, _centre.Y + (p.Y - Height / 2f) / MapSize.Height);

    void Clamp()
    {
        var size = MapSize;
        var halfX = size.Width <= 0 ? 0.5f : Width / 2f / size.Width;
        var halfY = size.Height <= 0 ? 0.5f : Height / 2f / size.Height;
        _centre.X = halfX >= 0.5f ? 0.5f : Math.Clamp(_centre.X, halfX, 1 - halfX);
        _centre.Y = halfY >= 0.5f ? 0.5f : Math.Clamp(_centre.Y, halfY, 1 - halfY);
    }

    public void Load()
    {
        if (_art is not null || _loading || _maps.Current is null)
            return;
        _loading = true;
        var romfs = Path.Combine(_maps.GameFolder, "romfs");
        Task.Run(() =>
        {
            Bitmap? art = null;
            Bitmap? link = null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var decoded = Bntx.Decode(UiPack.Textures(romfs, new[] { Art }).Find(Art));
                art = Scaled(decoded);
                _log.Write($"Jukebox: the world map read in {watch.ElapsedMilliseconds} ms ({decoded.Width} × {decoded.Height}, shown at {ArtWidth} × {ArtHeight})");
            }
            catch (Exception e)
            {
                _log.Write($"Jukebox: the world map could not be read ({e.GetType().Name}: {e.Message}); the map is drawn plain");
            }
            try
            {
                link = Bitmap(_maps.ReadIcons(new[] { LinkIcon })[LinkIcon]);
            }
            catch (Exception e)
            {
                _log.Write($"Jukebox: Link's marker could not be read ({e.GetType().Name}: {e.Message}); a plain marker stands in");
            }
            MemoryTrim.Soon();
            try
            {
                BeginInvoke(() =>
                {
                    _loading = false;
                    if (IsDisposed)
                    {
                        art?.Dispose();
                        link?.Dispose();
                        return;
                    }
                    _art = art;
                    _link = link;
                    Invalidate();
                });
            }
            catch (InvalidOperationException)
            {
                art?.Dispose();
                link?.Dispose();
            }
        });
    }

    static Bitmap Bitmap(DecodedTexture texture)
    {
        var bgra = new byte[texture.Rgba.Length];
        for (var i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = texture.Rgba[i + 2];
            bgra[i + 1] = texture.Rgba[i + 1];
            bgra[i + 2] = texture.Rgba[i];
            bgra[i + 3] = texture.Rgba[i + 3];
        }
        return KitArt.ToBitmap(bgra, texture.Width, texture.Height);
    }

    static Bitmap Scaled(DecodedTexture texture)
    {
        using var full = Bitmap(texture);
        var scaled = new Bitmap(ArtWidth, ArtHeight, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(scaled);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(full, new Rectangle(0, 0, ArtWidth, ArtHeight));
        return scaled;
    }

    public void Advance(float step)
    {
        var place = _jukebox.State.Mode == JukeboxMode.Place ? _jukebox.State.Place : -1;
        if (place != _shownPlace)
        {
            var target = place >= 0 ? Normal(JukeboxTable.Places[place]) : _to;
            _from = _shownPlace < 0 ? target : Current();
            _to = target;
            _glide = _shownPlace < 0 ? 1 : 0;
            _shownPlace = place;
            Invalidate();
        }
        if (_glide < 1)
        {
            _glide = Math.Min(1, _glide + step / Glide);
            Invalidate();
        }
    }

    PointF Current()
    {
        var t = _glide < 0.5f ? 2 * _glide * _glide : 1 - MathF.Pow(-2 * _glide + 2, 2) / 2;
        return new PointF(_from.X + (_to.X - _from.X) * t, _from.Y + (_to.Y - _from.Y) * t);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Clamp();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Kit.Body);
        Clamp();
        var origin = ToScreen(PointF.Empty);
        var size = MapSize;
        var bounds = new RectangleF(origin, size);
        g.InterpolationMode = _zoom > 1.5f ? InterpolationMode.HighQualityBilinear : InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        if (_art is not null)
            g.DrawImage(_art, bounds);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Pins(g);
        Marker(g);
    }

    void Pins(Graphics g)
    {
        _pins.Clear();
        var state = _jukebox.State;
        var here = state.Mode == JukeboxMode.Place ? state.Place : -1;
        var font = Kit.Bold(Kit.BodySize * 0.92f, this);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
        var order = Enumerable.Range(0, JukeboxTable.Places.Length)
            .OrderBy(i => i == here ? 0 : JukeboxTable.Places[i].Dungeon ? 2 : 1)
            .ToList();
        var taken = new List<RectangleF>();
        var drawn = new List<(int Place, RectangleF Plaque, bool Label, PointF At)>();
        foreach (var i in order)
        {
            var place = JukeboxTable.Places[i];
            var at = ToScreen(Normal(place));
            var name = JukeboxNames.Place(_names, _maps, place, state.Age);
            var text = Kit.MeasureText(name, font, Size.Empty, flags);
            var plaque = new RectangleF(at.X - text.Width / 2f - S(8), at.Y - text.Height / 2f - S(3), text.Width + S(16), text.Height + S(6));
            var label = !taken.Any(t => t.IntersectsWith(RectangleF.Inflate(plaque, S(2), S(2))));
            if (label)
                taken.Add(plaque);
            drawn.Add((i, label ? plaque : new RectangleF(at.X - S(6), at.Y - S(6), S(12), S(12)), label, at));
        }
        foreach (var (i, plaque, label, at) in Enumerable.Reverse(drawn))
        {
            var place = JukeboxTable.Places[i];
            var offered = place.Offers(state.Age);
            var fill = i == here ? Kit.TabSelected : place.Dungeon ? Kit.Band : Kit.Raised;
            var alpha = offered ? 0xF0 : 0x78;
            using var path = label ? Kit.Rounded(plaque, S(5)) : Ellipse(plaque);
            using (var brush = new SolidBrush(Color.FromArgb(alpha, fill)))
                g.FillPath(brush, path);
            using (var edge = new Pen(Color.FromArgb(alpha, i == here || i == _hover ? Kit.Rim : Kit.Frame), i == here ? 2f : 1f))
                g.DrawPath(edge, path);
            if (label)
            {
                var name = JukeboxNames.Place(_names, _maps, place, state.Age);
                Kit.DrawText(g, name, font, Rectangle.Round(plaque), Color.FromArgb(offered ? 0xFF : 0x90, i == here ? Kit.Text : Kit.Muted), flags);
            }
            _pins.Add(new Pin(i, at, plaque, label));
        }
    }

    static GraphicsPath Ellipse(RectangleF r)
    {
        var path = new GraphicsPath();
        path.AddEllipse(r);
        return path;
    }

    void Marker(Graphics g)
    {
        if (_shownPlace < 0)
            return;
        var at = ToScreen(Current());
        var plaque = _pins.FirstOrDefault(p => p.Place == _shownPlace)?.Plaque ?? new RectangleF(at, SizeF.Empty);
        var side = S(LinkSide);
        var box = new RectangleF(at.X - side / 2f, at.Y - plaque.Height / 2f - side + S(4), side, side);
        if (_link is not null)
            g.DrawImage(_link, box);
        else
        {
            var tip = new PointF(box.X + side / 2f, box.Bottom);
            var arrow = new[] { tip, new PointF(box.X + side * 0.2f, box.Y + side * 0.3f), new PointF(box.Right - side * 0.2f, box.Y + side * 0.3f) };
            using var fill = new SolidBrush(Kit.Leaf);
            g.FillPolygon(fill, arrow);
            using var edge = new Pen(Kit.Ink, 1.5f);
            g.DrawPolygon(edge, arrow);
        }
    }

    int PinAt(Point p) => _pins.LastOrDefault(pin => RectangleF.Inflate(pin.Plaque, S(2), S(2)).Contains(p))?.Place ?? -1;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button != MouseButtons.Left)
            return;
        _pressed = true;
        _dragging = false;
        _pressedAt = e.Location;
        _pressedCentre = _centre;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed && e.Button == MouseButtons.Left)
        {
            if (!_dragging && (Math.Abs(e.X - _pressedAt.X) > S(DragAfter) || Math.Abs(e.Y - _pressedAt.Y) > S(DragAfter)))
                _dragging = true;
            if (_dragging)
            {
                var size = MapSize;
                _centre = new PointF(_pressedCentre.X - (e.X - _pressedAt.X) / size.Width, _pressedCentre.Y - (e.Y - _pressedAt.Y) / size.Height);
                Clamp();
                Invalidate();
            }
            return;
        }
        var hit = PinAt(e.Location);
        Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
        if (hit == _hover)
            return;
        _hover = hit;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !_pressed)
            return;
        _pressed = false;
        if (_dragging)
        {
            _dragging = false;
            return;
        }
        if (PinAt(e.Location) is >= 0 and var hit)
            Choose(hit);
    }

    void Choose(int index)
    {
        var place = JukeboxTable.Places[index];
        var state = _jukebox.State;
        var age = place.Offers(state.Age) ? state.Age : state.Age == JukeboxAge.Child ? JukeboxAge.Adult : JukeboxAge.Child;
        if (state.Mode == JukeboxMode.Place && state.Place == index && age == state.Age)
            return;
        _jukebox.Move(index, -1, age);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover < 0)
            return;
        _hover = -1;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        var before = ToMap(e.Location);
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.2f : 1 / 1.2f), 1, MaxZoom);
        var after = ToMap(e.Location);
        _centre = new PointF(_centre.X + before.X - after.X, _centre.Y + before.Y - after.Y);
        Clamp();
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _art?.Dispose();
            _art = null;
            _link?.Dispose();
            _link = null;
        }
        base.Dispose(disposing);
    }
}
