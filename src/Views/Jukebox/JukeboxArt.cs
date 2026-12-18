using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace OcarinaNotes;

public sealed class JukeboxArt : IDisposable
{
    const int CoverSide = 256;
    const float Hole = 0.06f;
    const float HoleRing = 0.13f;
    static readonly Color[] Tiles =
    {
        Color.FromArgb(0x5B, 0x7A, 0x3A), Color.FromArgb(0x8A, 0x4B, 0x2B), Color.FromArgb(0x3D, 0x6A, 0x5C), Color.FromArgb(0x7A, 0x5A, 0x2A),
        Color.FromArgb(0x4E, 0x46, 0x6E), Color.FromArgb(0x7E, 0x2F, 0x2F), Color.FromArgb(0x6A, 0x5A, 0x3C), Color.FromArgb(0x35, 0x55, 0x78),
        Color.FromArgb(0x8C, 0x6A, 0x1E)
    };

    readonly MapCatalog _maps;
    readonly Logger _log;
    readonly object _lock = new();
    readonly Dictionary<JukeboxAlbum, Bitmap?> _covers = new();
    readonly HashSet<JukeboxAlbum> _asked = new();
    readonly Dictionary<(JukeboxAlbum? Cover, int Side), Bitmap> _discs = new();
    int _version;
    bool _reading;

    public event Action? Ready;

    public JukeboxArt(MapCatalog maps, Logger log)
    {
        _maps = maps;
        _log = log;
        maps.Ready += Load;
        if (maps.Current is not null)
            Load();
    }

    public bool Loaded { get; private set; }

    void Load()
    {
        var version = Interlocked.Increment(ref _version);
        lock (_lock)
        {
            foreach (var cover in _covers.Values)
                cover?.Dispose();
            _covers.Clear();
            foreach (var disc in _discs.Values)
                disc.Dispose();
            _discs.Clear();
            foreach (var album in JukeboxTable.Albums)
                _asked.Add(album);
            _reading = true;
        }
        Read(version);
    }

    void Read(int version)
    {
        Task.Run(() =>
        {
            var watch = Stopwatch.StartNew();
            var data = _maps.Current;
            var made = 0;
            var total = 0;
            while (true)
            {
                JukeboxAlbum? next;
                lock (_lock)
                    next = _asked.FirstOrDefault(a => !_covers.ContainsKey(a));
                if (next is null || version != _version)
                    break;
                var bitmap = Read(data, next);
                total++;
                if (bitmap is not null)
                    made++;
                lock (_lock)
                {
                    if (version != _version)
                    {
                        bitmap?.Dispose();
                        break;
                    }
                    _covers[next] = bitmap;
                    foreach (var key in _discs.Keys.Where(k => k.Cover == next).ToList())
                    {
                        _discs[key].Dispose();
                        _discs.Remove(key);
                    }
                }
            }
            lock (_lock)
            {
                _reading = false;
                Loaded = true;
            }
            if (total > 0)
            {
                _log.Write($"Jukebox: {made} of {total} cover(s) read from the game's map art in {watch.ElapsedMilliseconds} ms");
                MemoryTrim.Soon();
                Ready?.Invoke();
            }
            var again = false;
            lock (_lock)
                if (version == _version && !_reading && _asked.Any(a => !_covers.ContainsKey(a)))
                    again = _reading = true;
            if (again)
                Read(version);
        });
    }

    public static JukeboxAlbum PlaceCover(JukeboxPlace place, JukeboxAge age, string title)
    {
        var at = place.At(age) ?? place.Child ?? place.Adult;
        var initials = new string(title.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsUpper(w[0])).Select(w => w[0]).Take(3).ToArray());
        return new JukeboxAlbum(title, initials.Length > 0 ? initials : title[..Math.Min(1, title.Length)], at?.Location, age == JukeboxAge.Adult ? "adult" : "child", null);
    }

    void Ask(JukeboxAlbum cover)
    {
        bool start;
        int version;
        lock (_lock)
        {
            if (!Loaded || _covers.ContainsKey(cover) || !_asked.Add(cover))
                return;
            start = !_reading;
            if (start)
                _reading = true;
            version = _version;
        }
        if (start)
            Read(version);
    }

    Bitmap? Read(MapCatalogData? data, JukeboxAlbum album)
    {
        if (album.Area is null || data?.Areas.FirstOrDefault(a => a.Label == album.Area && !a.ListOnly) is not { } area)
            return null;
        try
        {
            string? name;
            if (area.IsDungeon)
                name = (album.Floor is { } token ? area.Floor(token) : null)?.Texture ?? area.Floors.FirstOrDefault(f => f.Texture is not null)?.Texture;
            else
            {
                var age = album.Age == "adult" ? 1 : 0;
                name = area.Ages.TryGetValue(age, out var texture) ? texture : area.Ages.Count > 0 ? area.Ages[area.Ages.Keys.Min()] : null;
            }
            if (name is null)
                return null;
            using var cropped = QuizPictures.Crop(_maps.ReadTexture(area.Folder, name, false));
            return cropped is null ? null : Square(cropped, CoverSide);
        }
        catch (Exception e)
        {
            _log.Write($"Jukebox: the cover of {album.Title} could not be read ({e.GetType().Name}: {e.Message}); its initials stand in");
            return null;
        }
    }

    static Bitmap Square(Bitmap source, int side)
    {
        var bitmap = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using (var back = new SolidBrush(Kit.Raised))
            g.FillRectangle(back, 0, 0, side, side);
        var edge = Math.Min(source.Width, source.Height);
        g.DrawImage(source, new Rectangle(0, 0, side, side), new Rectangle((source.Width - edge) / 2, (source.Height - edge) / 2, edge, edge), GraphicsUnit.Pixel);
        return bitmap;
    }

    public static Color TileColour(JukeboxAlbum album) => Tiles[(int)((uint)StableHash(album.Title) % (uint)Tiles.Length)];

    static int StableHash(string text)
    {
        var hash = 17;
        foreach (var c in text)
            hash = unchecked(hash * 31 + c);
        return hash;
    }

    static JukeboxAlbum? Album(int album) => album >= 0 && album < JukeboxTable.Albums.Length ? JukeboxTable.Albums[album] : null;

    public void PaintCover(Graphics g, int album, RectangleF box) => PaintCover(g, Album(album), box);

    public void PaintCover(Graphics g, JukeboxAlbum? album, RectangleF box)
    {
        if (album is not null)
        {
            Ask(album);
            lock (_lock)
                if (_covers.GetValueOrDefault(album) is { } cover)
                {
                    g.DrawImage(cover, box);
                    return;
                }
        }
        Tile(g, album, box);
    }

    public static void Tile(Graphics g, JukeboxAlbum? album, RectangleF box)
    {
        using (var fill = new SolidBrush(album is not null ? TileColour(album) : Kit.Band))
            g.FillRectangle(fill, box);
        var initials = album?.Initials ?? "";
        if (initials.Length == 0)
            return;
        var font = Kit.Display(MathF.Round(Math.Max(6f, box.Height * 0.32f * 72f / 96f)));
        Kit.DrawText(g, initials, font, Rectangle.Round(box), Color.FromArgb(0xE8, Kit.Text), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    Bitmap Disc(JukeboxAlbum? album, int side)
    {
        side = Math.Max(8, side);
        if (album is not null)
            Ask(album);
        lock (_lock)
        {
            if (_discs.TryGetValue((album, side), out var cached))
                return cached;
            if (_discs.Count > 24)
            {
                foreach (var old in _discs.Values)
                    old.Dispose();
                _discs.Clear();
            }
            var made = MakeDisc(album, side);
            _discs[(album, side)] = made;
            return made;
        }
    }

    Bitmap MakeDisc(JukeboxAlbum? album, int side)
    {
        var bitmap = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var box = new RectangleF(0.5f, 0.5f, side - 1, side - 1);
        var r = box.Width / 2;
        var c = new PointF(box.X + r, box.Y + r);
        using var disc = new GraphicsPath();
        disc.AddEllipse(box);
        disc.AddEllipse(c.X - r * Hole, c.Y - r * Hole, r * Hole * 2, r * Hole * 2);
        disc.FillMode = FillMode.Alternate;
        var state = g.Save();
        g.SetClip(disc);
        if (album is not null && _covers.GetValueOrDefault(album) is { } cover)
            g.DrawImage(cover, box);
        else if (album is not null)
            Tile(g, album, box);
        else
        {
            using (var fill = new SolidBrush(Kit.Raised))
                g.FillRectangle(fill, box);
            if (Kit.Piece(Kit.Art, KitArt.JukeboxIcon) is { } icon)
            {
                var size = r * 0.9f;
                using var faint = new ImageAttributes();
                faint.SetColorMatrix(new ColorMatrix { Matrix33 = 0.28f });
                g.DrawImage(icon, Rectangle.Round(new RectangleF(c.X - size / 2, c.Y - size / 2, size, size)), 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, faint);
            }
        }
        for (var ring = 0.2f; ring < 0.97f; ring += 0.035f)
        {
            var alpha = ring is > 0.42f and < 0.46f or > 0.71f and < 0.75f ? 0x40 : 0x16;
            using var groove = new Pen(Color.FromArgb(alpha, 0, 0, 0), Math.Max(1f, side / 400f));
            g.DrawEllipse(groove, c.X - r * ring, c.Y - r * ring, r * ring * 2, r * ring * 2);
        }
        g.Restore(state);
        using (var ring = new Pen(Color.FromArgb(0xC8, 0x0E, 0x0A, 0x08), r * (HoleRing - Hole)))
        {
            var mid = r * (HoleRing + Hole) / 2;
            g.DrawEllipse(ring, c.X - mid, c.Y - mid, mid * 2, mid * 2);
        }
        using (var inner = new Pen(Color.FromArgb(0x70, Kit.Rim), Math.Max(1f, side / 220f)))
            g.DrawEllipse(inner, c.X - r * HoleRing, c.Y - r * HoleRing, r * HoleRing * 2, r * HoleRing * 2);
        using (var rim = new Pen(Color.FromArgb(0xB0, Kit.Rim), Math.Max(1.2f, side / 120f)))
            g.DrawEllipse(rim, box.X + side / 240f, box.Y + side / 240f, box.Width - side / 120f, box.Height - side / 120f);
        using (var edge = new Pen(Color.FromArgb(0xC0, 0, 0, 0), 1f))
            g.DrawEllipse(edge, box);
        return bitmap;
    }

    public static void Sheen(Graphics g, RectangleF box)
    {
        var r = box.Width / 2;
        var c = new PointF(box.X + r, box.Y + r);
        using var clip = new GraphicsPath();
        clip.AddEllipse(box);
        clip.AddEllipse(c.X - r * HoleRing, c.Y - r * HoleRing, r * HoleRing * 2, r * HoleRing * 2);
        clip.FillMode = FillMode.Alternate;
        var state = g.Save();
        g.SetClip(clip, CombineMode.Intersect);
        foreach (var start in new[] { -70f, 110f })
        {
            using var lobe = new GraphicsPath();
            lobe.AddPie(box.X, box.Y, box.Width, box.Height, start, 40);
            using var brush = new PathGradientBrush(lobe)
            {
                CenterPoint = c,
                CenterColor = Color.FromArgb(0, 255, 255, 255),
                SurroundColors = new[] { Color.FromArgb(0x46, 255, 255, 255) }
            };
            g.FillPath(brush, lobe);
        }
        g.Restore(state);
    }

    public void PaintDisc(Graphics g, int album, RectangleF box, float angle) => PaintDisc(g, Album(album), box, angle);

    public void PaintDisc(Graphics g, JukeboxAlbum? album, RectangleF box, float angle)
    {
        var side = (int)Math.Round(box.Width);
        if (side < 4)
            return;
        var disc = Disc(album, side);
        lock (_lock)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(box.X + box.Width / 2, box.Y + box.Height / 2);
            g.RotateTransform(angle);
            g.DrawImage(disc, -box.Width / 2, -box.Height / 2, box.Width, box.Height);
            g.Restore(state);
        }
        Sheen(g, box);
    }

    public static void PaintCase(Graphics g, RectangleF box, Action<RectangleF> art, bool selected, bool hover)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var spine = box.Width * 20f / 156f;
        var front = new RectangleF(box.X + spine, box.Y, box.Width - spine, box.Height);
        using (var back = new SolidBrush(Color.FromArgb(0x10, 0x0C, 0x0A)))
            g.FillRectangle(back, box);
        var artBox = RectangleF.Inflate(front, -front.Width * 0.05f, -box.Height * 0.06f);
        art(artBox);
        using (var spineFill = new LinearGradientBrush(new RectangleF(box.X, box.Y, spine, box.Height), Color.FromArgb(0x2C, 0x26, 0x20), Color.FromArgb(0x16, 0x12, 0x0F), LinearGradientMode.Horizontal))
            g.FillRectangle(spineFill, box.X, box.Y, spine, box.Height);
        using (var rib = new Pen(Color.FromArgb(0x50, 0, 0, 0), Math.Max(1f, spine / 20f)))
            for (var x = box.X + spine * 0.2f; x < box.X + spine * 0.9f; x += spine / 7f)
                g.DrawLine(rib, x, box.Y + 2, x, box.Bottom - 2);
        using (var hinge = new Pen(Color.FromArgb(0x90, Kit.Frame), Math.Max(1f, spine / 14f)))
            g.DrawLine(hinge, box.X + spine, box.Y, box.X + spine, box.Bottom);
        using (var sheen = new LinearGradientBrush(box, Color.FromArgb(0x30, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 35f))
        {
            var band = new RectangleF(front.X, front.Y, front.Width * 0.42f, front.Height);
            g.FillRectangle(sheen, band);
        }
        using (var frame = new Pen(selected ? Kit.Rim : hover ? Kit.Faint : Kit.Frame, selected ? 2f : 1f))
            g.DrawRectangle(frame, box.X, box.Y, box.Width - 1, box.Height - 1);
        g.Restore(state);
    }

    public Bitmap NoticePicture(JukeboxAlbum? album)
    {
        const int width = 480;
        const int height = 270;
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var back = new SolidBrush(Kit.Body))
            g.FillRectangle(back, 0, 0, width, height);
        var side = height - 24;
        PaintDisc(g, album, new RectangleF((width - side) / 2f, 12, side, side), 0);
        return bitmap;
    }

    public void Dispose()
    {
        _maps.Ready -= Load;
        Interlocked.Increment(ref _version);
        lock (_lock)
        {
            foreach (var cover in _covers.Values)
                cover?.Dispose();
            _covers.Clear();
            foreach (var disc in _discs.Values)
                disc.Dispose();
            _discs.Clear();
        }
    }
}
