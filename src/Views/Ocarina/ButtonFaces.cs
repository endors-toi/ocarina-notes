using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace OcarinaNotes;

public enum FaceStyle
{
    Game,
    Xbox,
    N64
}

public static class ButtonFaces
{
    const int Resolution = 160;
    static readonly Dictionary<(FaceStyle, string, bool), Bitmap> Made = new();
    static readonly Color N64Blue = Color.FromArgb(0x2D, 0x52, 0xD6);
    static readonly Color N64BlueDeep = Color.FromArgb(0x15, 0x2B, 0x8E);
    static readonly Color N64Yellow = Color.FromArgb(0xFF, 0xD3, 0x2E);
    static readonly Color N64YellowDeep = Color.FromArgb(0xEC, 0x9F, 0x00);
    static readonly Color Outline = Color.FromArgb(0x14, 0x10, 0x0C);
    static readonly Color XboxDisc = Color.FromArgb(0x40, 0x3E, 0x3B);
    static readonly Color XboxDiscDeep = Color.FromArgb(0x17, 0x16, 0x15);
    static readonly Dictionary<string, Color> XboxColours = new(StringComparer.Ordinal)
    {
        ["A"] = Color.FromArgb(0x6C, 0xC2, 0x2B),
        ["B"] = Color.FromArgb(0xE5, 0x3B, 0x2C),
        ["X"] = Color.FromArgb(0x2F, 0x7F, 0xE8),
        ["Y"] = Color.FromArgb(0xF5, 0xC2, 0x1B)
    };
    static Dictionary<OcarinaNote, int> _pads = new();

    static ButtonFaces() => Kit.Changed += Forget;

    public static FaceStyle Style { get; private set; } = FaceStyle.Game;

    public static bool Use(FaceStyle style, IEnumerable<NoteBinding> bindings)
    {
        var pads = bindings.ToDictionary(b => b.Note, b => b.Pad);
        var same = style == Style && pads.Count == _pads.Count && pads.All(p => _pads.TryGetValue(p.Key, out var pad) && pad == p.Value);
        Style = style;
        _pads = pads;
        return !same;
    }

    public static string Name(OcarinaNote note) => Style switch
    {
        FaceStyle.N64 => note switch
        {
            OcarinaNote.L => "A",
            OcarinaNote.R => "C-Down",
            OcarinaNote.A => "C-Right",
            OcarinaNote.Y => "C-Left",
            _ => "C-Up"
        },
        FaceStyle.Xbox => XboxName(_pads.GetValueOrDefault(note, -1)) ?? NoteTable.Letter(note),
        _ => NoteTable.Letter(note)
    };

    static string? XboxName(int pad) => pad switch
    {
        0 => "A",
        1 => "B",
        2 => "X",
        3 => "Y",
        4 => "View",
        6 => "Menu",
        7 => "LS",
        8 => "RS",
        9 => "LB",
        10 => "RB",
        11 => "Up",
        12 => "Down",
        13 => "Left",
        14 => "Right",
        15 => "LT",
        16 => "RT",
        _ => null
    };

    public static Bitmap Face(OcarinaNote note, bool lit)
    {
        var name = Style == FaceStyle.Xbox ? Name(note) : note.ToString();
        var key = (Style, name, lit);
        if (!Made.TryGetValue(key, out var bitmap))
            Made[key] = bitmap = Paint(note, name, lit);
        return bitmap;
    }

    public static void Forget()
    {
        foreach (var bitmap in Made.Values)
            bitmap.Dispose();
        Made.Clear();
    }

    static Bitmap Paint(OcarinaNote note, string name, bool lit)
    {
        var bitmap = new Bitmap(Resolution, Resolution, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var s = (float)Resolution;
        if (Style == FaceStyle.N64)
        {
            if (note == OcarinaNote.L)
                Disc(g, s, N64Blue, N64BlueDeep, lit, box =>
                {
                    using var cut = LetterPath("A", box);
                    Engrave(g, cut, N64Blue, N64BlueDeep, lit, s);
                });
            else
                Disc(g, s, N64Yellow, N64YellowDeep, lit, box =>
                {
                    using var cut = ArrowPath(box, Pointing(note));
                    Engrave(g, cut, N64Yellow, N64YellowDeep, lit, s);
                });
        }
        else if (XboxColours.TryGetValue(name, out var colour))
            Disc(g, s, XboxDisc, XboxDiscDeep, lit, box => Letter(g, name, box, lit ? Color.White : colour, Outline, s));
        else if (name is "Up" or "Down" or "Left" or "Right")
            Disc(g, s, XboxDisc, XboxDiscDeep, lit, box => Arrow(g, box, name, lit ? Kit.Gold : Color.White, Outline, s));
        else if (name is "LS" or "RS")
            Disc(g, s, XboxDisc, XboxDiscDeep, lit, box => Letter(g, name, box, lit ? Kit.Gold : Color.White, Outline, s));
        else
            Cap(g, s, lit, name);
        return bitmap;
    }

    static string Pointing(OcarinaNote note) => note switch
    {
        OcarinaNote.R => "Down",
        OcarinaNote.A => "Right",
        OcarinaNote.Y => "Left",
        _ => "Up"
    };

    static void Disc(Graphics g, float s, Color top, Color bottom, bool lit, Action<RectangleF> content)
    {
        var disc = new RectangleF(s * 0.08f, s * 0.06f, s * 0.84f, s * 0.84f);
        using (var shadow = new SolidBrush(Color.FromArgb(80, 0, 0, 0)))
            g.FillEllipse(shadow, disc.X, disc.Y + s * 0.05f, disc.Width, disc.Height);
        if (lit)
            using (var glow = new SolidBrush(Color.FromArgb(120, Kit.Gold)))
                g.FillEllipse(glow, RectangleF.Inflate(disc, s * 0.05f, s * 0.05f));
        var light = lit ? Blend(top, Color.White, 0.22f) : top;
        var deep = lit ? Blend(bottom, Color.White, 0.22f) : bottom;
        using (var fill = new LinearGradientBrush(disc, light, deep, LinearGradientMode.Vertical))
            g.FillEllipse(fill, disc);
        using (var gloss = new SolidBrush(Color.FromArgb(lit ? 70 : 45, Color.White)))
            g.FillEllipse(gloss, disc.X + disc.Width * 0.2f, disc.Y + disc.Height * 0.07f, disc.Width * 0.6f, disc.Height * 0.32f);
        using (var edge = new Pen(Outline, s * 0.035f))
            g.DrawEllipse(edge, disc);
        content(RectangleF.Inflate(disc, -disc.Width * 0.2f, -disc.Height * 0.2f));
    }

    static void Cap(Graphics g, float s, bool lit, string name)
    {
        var cap = new RectangleF(s * 0.06f, s * 0.24f, s * 0.88f, s * 0.52f);
        using (var shadow = new SolidBrush(Color.FromArgb(80, 0, 0, 0)))
        using (var path = Kit.Rounded(new RectangleF(cap.X, cap.Y + s * 0.05f, cap.Width, cap.Height), s * 0.16f))
            g.FillPath(shadow, path);
        using var body = Kit.Rounded(cap, s * 0.16f);
        if (lit)
            using (var glow = new Pen(Color.FromArgb(120, Kit.Gold), s * 0.1f))
                g.DrawPath(glow, body);
        var light = lit ? Blend(XboxDisc, Color.White, 0.22f) : XboxDisc;
        var deep = lit ? Blend(XboxDiscDeep, Color.White, 0.22f) : XboxDiscDeep;
        using (var fill = new LinearGradientBrush(cap, light, deep, LinearGradientMode.Vertical))
            g.FillPath(fill, body);
        using (var edge = new Pen(Outline, s * 0.035f))
            g.DrawPath(edge, body);
        Letter(g, name, RectangleF.Inflate(cap, -cap.Width * 0.14f, -cap.Height * 0.2f), lit ? Kit.Gold : Color.White, Outline, s);
    }

    static void Engrave(Graphics g, GraphicsPath cut, Color top, Color bottom, bool lit, float s)
    {
        if (cut.PointCount == 0)
            return;
        var surface = lit ? Blend(top, Color.White, 0.22f) : top;
        var deep = lit ? Blend(bottom, Color.White, 0.22f) : bottom;
        var middle = Blend(surface, deep, 0.5f);
        var shade = Blend(deep, Color.Black, 0.4f);
        var depth = s * 0.024f;
        using var below = Shifted(cut, depth);
        using var above = Shifted(cut, -depth);
        using (var wall = new SolidBrush(shade))
            g.FillPath(wall, cut);
        var state = g.Save();
        g.SetClip(cut);
        using (var catchLight = new SolidBrush(Blend(surface, Color.White, 0.32f)))
            g.FillPath(catchLight, below);
        g.SetClip(below, CombineMode.Intersect);
        g.SetClip(above, CombineMode.Intersect);
        var bounds = cut.GetBounds();
        using (var floor = new LinearGradientBrush(RectangleF.Inflate(bounds, 1f, 1f), Blend(middle, Color.Black, 0.24f), Blend(middle, Color.Black, 0.08f), LinearGradientMode.Vertical))
            g.FillPath(floor, cut);
        g.Restore(state);
        using var rim = new Pen(Color.FromArgb(110, shade), s * 0.008f) { LineJoin = LineJoin.Round };
        g.DrawPath(rim, cut);
    }

    static GraphicsPath Shifted(GraphicsPath path, float dy)
    {
        var copy = (GraphicsPath)path.Clone();
        using var move = new Matrix();
        move.Translate(0, dy);
        copy.Transform(move);
        return copy;
    }

    static GraphicsPath LetterPath(string text, RectangleF box)
    {
        var path = new GraphicsPath();
        var family = Kit.Art?.Bold ?? FontFamily.GenericSansSerif;
        path.AddString(text, family, (int)FontStyle.Regular, 100f, PointF.Empty, StringFormat.GenericTypographic);
        var bounds = path.GetBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            path.Reset();
            return path;
        }
        var k = Math.Min(box.Width / bounds.Width, box.Height * 0.85f / bounds.Height);
        using var fit = new Matrix();
        fit.Translate(box.X + box.Width / 2f, box.Y + box.Height / 2f);
        fit.Scale(k, k);
        fit.Translate(-(bounds.X + bounds.Width / 2f), -(bounds.Y + bounds.Height / 2f));
        path.Transform(fit);
        return path;
    }

    static void Letter(Graphics g, string text, RectangleF box, Color fill, Color edge, float s)
    {
        using var path = LetterPath(text, box);
        if (path.PointCount == 0)
            return;
        using (var pen = new Pen(edge, s * 0.03f) { LineJoin = LineJoin.Round })
            g.DrawPath(pen, path);
        using var brush = new SolidBrush(fill);
        g.FillPath(brush, path);
    }

    static GraphicsPath ArrowPath(RectangleF box, string direction)
    {
        var cx = box.X + box.Width / 2f;
        var cy = box.Y + box.Height / 2f;
        var half = box.Width * 0.42f;
        var reach = box.Height * 0.36f;
        var up = new[] { new PointF(0, -reach), new PointF(half, reach), new PointF(-half, reach) };
        var angle = direction switch
        {
            "Right" => 90f,
            "Down" => 180f,
            "Left" => 270f,
            _ => 0f
        };
        using var turn = new Matrix();
        turn.Translate(cx, cy);
        turn.Rotate(angle);
        turn.TransformPoints(up);
        var path = new GraphicsPath();
        path.AddPolygon(up);
        return path;
    }

    static void Arrow(Graphics g, RectangleF box, string direction, Color fill, Color edge, float s)
    {
        using var path = ArrowPath(box, direction);
        using (var brush = new SolidBrush(fill))
            g.FillPath(brush, path);
        using var pen = new Pen(edge, s * 0.025f) { LineJoin = LineJoin.Round };
        g.DrawPath(pen, path);
    }

    static Color Blend(Color from, Color to, float t) => Color.FromArgb(
        (int)Math.Round(from.R + (to.R - from.R) * t),
        (int)Math.Round(from.G + (to.G - from.G) * t),
        (int)Math.Round(from.B + (to.B - from.B) * t));
}
