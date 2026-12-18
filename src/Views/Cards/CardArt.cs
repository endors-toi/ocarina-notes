using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace OcarinaNotes;

public sealed record CardPalette(Color Fill, Color Ink, Color Dim, Color Accent)
{
    public Color Back => (Accent.R * 0.299f + Accent.G * 0.587f + Accent.B * 0.114f) / 255f < 0.35f ? Fill : Accent;
}

public sealed record RevealFace(int Model, bool Back, string Description, bool Ready, int? Days, long? Scans, string? Button, bool ButtonEnabled, bool ButtonHover, string? Under, bool Veiled = false);

public sealed record RevealLayout(Rectangle Button);

public static class CardArt
{
    public const float Width = 118f;
    public const float Height = 164f;
    public const float Radius = 17f;
    public const float RevealWidth = 288f;
    public const float RevealHeight = 400f;
    public const float RevealRadius = 41.5f;
    public const int Pad = 2;
    const float SigilSize = 39f;
    const float SigilTop = 25f;
    const float BackSigil = 64f;
    const float LabelWidth = 106f;
    const float LabelHeight = 74f;
    const float LabelBottom = 14f;
    const float LabelSize = 18f;
    const float RevealSigil = 96f;
    const float RevealSigilTop = 62f;
    const float TextTop = 172f;
    const float Margin = 14f;
    const float DescriptionMargin = 18f;
    const int FaceKind = 0;
    const int BackKind = 1;

    static readonly Dictionary<(int, int, int, bool, bool, bool), Bitmap> Cache = new();
    static readonly Dictionary<(RevealFace, int, bool, bool), (Bitmap Bitmap, RevealLayout Layout)> Reveals = new();
    static float _dpi;

    static readonly Color Gold = Color.FromArgb(0xE9, 0xC0, 0x4A);
    static readonly CardPalette Masks = new(Gold, Kit.Ink, Color.FromArgb(0x5A, 0x43, 0x18), Kit.InkLine);
    static readonly CardPalette Start = new(Kit.Parchment, Kit.Ink, Color.FromArgb(0x5E, 0x50, 0x34), Kit.InkLine);
    static readonly CardPalette Story = new(Color.FromArgb(0x2F, 0x4A, 0x22), Kit.Text, Kit.Muted, Kit.Leaf);
    static readonly CardPalette Quests = new(Color.FromArgb(0x3E, 0x43, 0x50), Kit.Text, Kit.Muted, Color.FromArgb(0xB8, 0xC4, 0xD8));
    static readonly CardPalette Bought = new(Kit.Braid, Kit.Text, Kit.Faint, Kit.Rim);

    public static CardPalette Palette(CardSuit suit) => suit switch
    {
        CardSuit.Masks => Masks,
        CardSuit.Start => Start,
        CardSuit.Story => Story,
        CardSuit.Quests => Quests,
        _ => Bought
    };

    public static string SuitLine(CardSuit suit) => suit switch
    {
        CardSuit.Masks => "MASKS",
        CardSuit.Start => "START",
        CardSuit.Story => "STORY",
        CardSuit.Quests => "GOSSIP QUESTS",
        _ => "BOUGHT"
    };

    static float Dpi
    {
        get
        {
            if (_dpi <= 0f)
            {
                using var g = Graphics.FromHwnd(IntPtr.Zero);
                _dpi = g.DpiX;
            }
            return _dpi;
        }
    }

    static float Points(float px) => MathF.Round(px * 4f) / 4f * 72f / Dpi;

    static Font Bold(float px) => Kit.Bold(Points(px));

    static Font Regular(float px) => Kit.Regular(Points(px));

    static Font Display(float px) => Kit.Display(Points(px));

    static Font Glyph(float px, StudioAssets? art) => art?.GlyphDeco is { } glyph ? Kit.Of(glyph, Points(px)) : Bold(px);

    static Font Number(float px) => Kit.Number(Points(px));

    static float LineHeight(Font font) => font.GetHeight(Dpi);

    static int MeasureWidth(string text, Font font) =>
        Kit.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;

    static Color Fade(Color c, float alpha) => Color.FromArgb((int)Math.Round(c.A * Math.Clamp(alpha, 0f, 1f)), c);

    public static Bitmap Face(Figure figure, float scale, StudioAssets? art, bool claim = false) =>
        Cached(figure, scale, FaceKind, art is not null, claim, () => Paint(figure, scale, art, claim));

    public static Bitmap Back(Figure figure, float scale) =>
        Cached(figure, scale, BackKind, false, false, () => PaintBack(figure, scale));

    static Bitmap Cached(Figure figure, float scale, int kind, bool art, bool claim, Func<Bitmap> paint)
    {
        var key = (figure.Model, (int)Math.Round(scale * 1000), kind, art, Kit.Art is not null, claim);
        if (!Cache.TryGetValue(key, out var bitmap))
            Cache[key] = bitmap = paint();
        return bitmap;
    }

    public static void Forget()
    {
        foreach (var bitmap in Cache.Values)
            bitmap.Dispose();
        Cache.Clear();
        foreach (var made in Reveals.Values)
            made.Bitmap.Dispose();
        Reveals.Clear();
        CardDraw.Forget();
    }

    public static Bitmap Notice(Figure figure, StudioAssets? art)
    {
        const int width = 224;
        const int height = 126;
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Kit.Body);
        var scale = height * 0.86f / Height;
        var face = Paint(figure, scale, art, false);
        try
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(face, (width - face.Width) / 2f, (height - face.Height) / 2f, face.Width, face.Height);
        }
        finally
        {
            face.Dispose();
        }
        return bitmap;
    }

    static Bitmap Canvas(float width, float height, out Graphics g)
    {
        var bitmap = new Bitmap(Math.Max(1, (int)Math.Ceiling(width)) + Pad * 2, Math.Max(1, (int)Math.Ceiling(height)) + Pad * 2, PixelFormat.Format32bppPArgb);
        bitmap.SetResolution(Dpi, Dpi);
        g = Graphics.FromImage(bitmap);
        g.Clear(Color.Transparent);
        g.TranslateTransform(Pad, Pad);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        return bitmap;
    }

    static void Body(Graphics g, SizeF size, float radius, Color fill, Color edge, float line)
    {
        using var path = Kit.Rounded(new RectangleF(line / 2f, line / 2f, size.Width - line, size.Height - line), Math.Max(1f, radius - line / 2f));
        using (var brush = new SolidBrush(fill))
            g.FillPath(brush, path);
        using var pen = new Pen(edge, line);
        g.DrawPath(pen, path);
    }

    static void Inside(Graphics g, SizeF size, float radius)
    {
        using var path = Kit.Rounded(new RectangleF(0, 0, size.Width, size.Height), radius);
        g.SetClip(path, CombineMode.Intersect);
    }

    static void Sigil(Graphics g, StudioAssets? art, string name, RectangleF box, Color accent)
    {
        var centre = new PointF(box.X + box.Width / 2f, box.Y + box.Height / 2f);
        var disc = box.Width * 1.25f;
        using (var brush = new SolidBrush(Fade(accent, 0.22f)))
            g.FillEllipse(brush, centre.X - disc / 2f, centre.Y - disc / 2f, disc, disc);
        if (art?.Stamp(StudioArt.ItemFamily, name)?.Bitmap is { } icon)
        {
            var fit = Math.Min(box.Width / icon.Width, box.Height / icon.Height);
            var w = icon.Width * fit;
            var h = icon.Height * fit;
            g.DrawImage(icon, new RectangleF(centre.X - w / 2f, centre.Y - h / 2f, w, h));
        }
        else
            JournalArt.PlainDiamond(g, centre, accent, box.Width / 2f);
    }

    static SizeF Shape(string name)
    {
        var opaque = Kit.Opaque(Kit.Art, name);
        return opaque.Width > 0 && opaque.Height > 0 ? opaque.Size : SizeF.Empty;
    }

    static void Ornament(Graphics g, string name, Color colour, RectangleF dest, bool flipX = false, bool flipY = false)
    {
        if (Kit.Trimmed(Kit.Art, name, colour) is not { } piece)
            return;
        var left = flipX ? dest.Right : dest.Left;
        var right = flipX ? dest.Left : dest.Right;
        var top = flipY ? dest.Bottom : dest.Top;
        var bottom = flipY ? dest.Top : dest.Bottom;
        g.DrawImage(piece, new[] { new PointF(left, top), new PointF(right, top), new PointF(left, bottom) });
    }

    static RectangleF Fitted(string name, PointF centre, float height)
    {
        var shape = Shape(name);
        if (shape.IsEmpty)
            return RectangleF.Empty;
        var width = height * shape.Width / shape.Height;
        return new RectangleF(centre.X - width / 2f, centre.Y - height / 2f, width, height);
    }

    static RectangleF Wide(string name, float x, float y, float width)
    {
        var shape = Shape(name);
        return shape.IsEmpty ? RectangleF.Empty : new RectangleF(x, y, width, width * shape.Height / shape.Width);
    }

    static void Watermark(Graphics g, CardSuit suit, PointF centre, float span, Color colour)
    {
        var name = suit switch
        {
            CardSuit.Story => KitArt.ClearMark,
            CardSuit.Quests => KitArt.TruthMark,
            _ => null
        };
        if (name is null)
            return;
        var box = Fitted(name, centre, span);
        if (!box.IsEmpty)
            Ornament(g, name, colour, box);
    }

    static void Decor(Graphics g, CardSuit suit, SizeF size, float u, Color colour, bool foot = true)
    {
        if (Kit.Art is null)
            return;
        var w = size.Width;
        var h = size.Height;
        switch (suit)
        {
            case CardSuit.Masks:
            {
                var corner = Wide(KitArt.Filigree, 5f * u, 5f * u, 50f * u);
                if (corner.IsEmpty)
                    return;
                var right = w - corner.Right;
                var low = h - corner.Bottom;
                Ornament(g, KitArt.Filigree, colour, corner);
                Ornament(g, KitArt.Filigree, colour, corner with { X = right }, flipX: true);
                Ornament(g, KitArt.Filigree, colour, corner with { Y = low }, flipY: true);
                Ornament(g, KitArt.Filigree, colour, corner with { X = right, Y = low }, true, true);
                break;
            }
            case CardSuit.Start:
                KitTimeline.PaintSpine(g, 9.5f * u, 14f * u, h - 14f * u, 7f * u, colour, Kit.Art);
                KitTimeline.PaintSpine(g, w - 9.5f * u, 14f * u, h - 14f * u, 7f * u, colour, Kit.Art);
                break;
            case CardSuit.Story:
            {
                var mark = Wide(KitArt.Separator, (w - 42f * u) / 2f, 5f * u, 42f * u);
                if (mark.IsEmpty)
                    return;
                Ornament(g, KitArt.Separator, colour, mark);
                if (foot)
                    Ornament(g, KitArt.Separator, colour, mark with { Y = h - mark.Bottom }, flipY: true);
                break;
            }
            case CardSuit.Quests:
            {
                var d = 13f * u;
                var inset = 6f * u;
                foreach (var (x, y) in new[] { (inset, inset), (w - inset - d, inset), (inset, h - inset - d), (w - inset - d, h - inset - d) })
                    Ornament(g, KitArt.Rhomb, colour, new RectangleF(x, y, d, d));
                using var pen = new Pen(Fade(colour, 0.55f), Math.Max(1f, 0.8f * u));
                var gap = inset + d / 2f;
                g.DrawLine(pen, inset + d + 2f * u, gap, w - inset - d - 2f * u, gap);
                g.DrawLine(pen, inset + d + 2f * u, h - gap, w - inset - d - 2f * u, h - gap);
                g.DrawLine(pen, gap, inset + d + 2f * u, gap, h - inset - d - 2f * u);
                g.DrawLine(pen, w - gap, inset + d + 2f * u, w - gap, h - inset - d - 2f * u);
                break;
            }
            default:
            {
                var line = Wide(KitArt.ShopLine, 7f * u, 7f * u, 60f * u);
                if (line.IsEmpty)
                    return;
                Ornament(g, KitArt.ShopLine, colour, line);
                if (foot)
                    Ornament(g, KitArt.ShopLine, colour, line with { X = w - line.Right, Y = h - line.Bottom }, true, true);
                break;
            }
        }
    }

    static Color DecorInk(CardSuit suit, CardPalette palette) => suit switch
    {
        CardSuit.Masks or CardSuit.Start => Fade(palette.Dim, 0.75f),
        _ => Fade(palette.Accent, 0.6f)
    };

    static void BackMark(Graphics g, PointF centre, float span, Color colour)
    {
        var box = Kit.Art is null ? RectangleF.Empty : Fitted(KitArt.Compass, centre, span);
        if (box.IsEmpty)
            JournalArt.PlainDiamond(g, centre, colour, span * BackSigil / CompassSpan / 2f);
        else
            Ornament(g, KitArt.Compass, colour, box);
    }

    const float CompassSpan = 96f;
    const float RevealDecor = 1.5f;
    const float TokenX = 54f;
    const float TokenTop = 36f;

    static Bitmap Paint(Figure figure, float scale, StudioAssets? art, bool claim)
    {
        var palette = Palette(figure.Suit);
        var size = new SizeF(Width * scale, Height * scale);
        var bitmap = Canvas(size.Width, size.Height, out var g);
        using (g)
        {
            var line = Math.Max(1f, scale);
            Body(g, size, Radius * scale, palette.Fill, Fade(palette.Accent, 0.6f), line);
            Inside(g, size, Radius * scale);
            Decor(g, figure.Suit, size, scale, DecorInk(figure.Suit, palette));
            g.ResetClip();
            var sigil = SigilSize * scale;
            var sigilBox = new RectangleF((size.Width - sigil) / 2f, SigilTop * scale, sigil, sigil);
            Watermark(g, figure.Suit, new PointF(size.Width / 2f, sigilBox.Y + sigil / 2f), sigil * 1.7f, Fade(palette.Accent, 0.16f));
            Sigil(g, art, figure.Sigil, sigilBox, palette.Accent);
            Label(g, figure.Title, new RectangleF((size.Width - LabelWidth * scale) / 2f, size.Height - (LabelBottom + LabelHeight) * scale, LabelWidth * scale, LabelHeight * scale), scale, palette.Ink, art);
            if (claim)
                ClaimMark(g, size, scale);
        }
        return bitmap;
    }

    static void ClaimMark(Graphics g, SizeF size, float scale)
    {
        using (var path = Kit.Rounded(new RectangleF(0, 0, size.Width, size.Height), Radius * scale))
        using (var veil = new SolidBrush(Color.FromArgb(110, 12, 10, 8)))
            g.FillPath(veil, path);
        var font = Bold(13f * scale);
        const string text = "Claim";
        var width = Math.Min(size.Width - 12f * scale, MeasureWidth(text, font) + 26f * scale);
        var height = 22f * scale;
        var box = Rectangle.Round(new RectangleF((size.Width - width) / 2f, (size.Height - height) / 2f, width, height));
        KitButton.PaintPill(g, box, text, font, true, false, false, false);
    }

    static List<string> Words(string title)
    {
        var words = new List<string>();
        foreach (var word in title.ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (words.Count > 0 && words[^1] == "&")
                words[^1] = $"& {word}";
            else
                words.Add(word);
        }
        return words;
    }

    static void Label(Graphics g, string title, RectangleF box, float scale, Color ink, StudioAssets? art)
    {
        var lines = Words(title);
        if (lines.Count == 0)
            return;
        var px = LabelSize * scale;
        var font = Glyph(px, art);
        while (px > 7f * scale)
        {
            font = Glyph(px, art);
            if (lines.Max(l => MeasureWidth(l, font)) <= box.Width && LineHeight(font) * lines.Count <= box.Height)
                break;
            px -= 0.5f * scale;
        }
        var height = LineHeight(font);
        var y = box.Y + (box.Height - height * lines.Count) / 2f;
        foreach (var text in lines)
        {
            Kit.DrawText(g, text, font, Rectangle.Round(new RectangleF(box.X - 4 * scale, y, box.Width + 8 * scale, height + 2)), ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            y += height;
        }
    }

    static Bitmap PaintBack(Figure figure, float scale)
    {
        var palette = Palette(figure.Suit);
        var size = new SizeF(Width * scale, Height * scale);
        var bitmap = Canvas(size.Width, size.Height, out var g);
        using (g)
        {
            var line = Math.Max(1f, scale);
            Body(g, size, Radius * scale, Kit.Raised, Fade(palette.Back, 0.6f), line);
            Inside(g, size, Radius * scale);
            Decor(g, figure.Suit, size, scale, Fade(palette.Back, 0.7f));
            g.ResetClip();
            BackMark(g, new PointF(size.Width / 2f, size.Height / 2f), CompassSpan * scale, Fade(palette.Back, 0.85f));
        }
        return bitmap;
    }

    public static (Bitmap Bitmap, RevealLayout Layout) Reveal(RevealFace face, float scale, StudioAssets? art)
    {
        var key = (face, (int)Math.Round(scale * 1000), art is not null, Kit.Art is not null);
        if (Reveals.TryGetValue(key, out var made))
            return made;
        if (Reveals.Count >= 4)
        {
            foreach (var old in Reveals.Values)
                old.Bitmap.Dispose();
            Reveals.Clear();
        }
        made = PaintReveal(face, scale, art);
        Reveals[key] = made;
        return made;
    }

    static (Bitmap, RevealLayout) PaintReveal(RevealFace face, float s, StudioAssets? art)
    {
        var figure = FigureTable.Find(face.Model)!;
        var palette = Palette(figure.Suit);
        var size = new SizeF(RevealWidth * s, RevealHeight * s);
        var bitmap = Canvas(size.Width, size.Height, out var g);
        var button = Rectangle.Empty;
        using (g)
        {
            var line = Math.Max(1f, 1.5f * s);
            var sigil = RevealSigil * s;
            var sigilBox = new RectangleF((size.Width - sigil) / 2f, RevealSigilTop * s, sigil, sigil);
            Color ink;
            Color dim;
            Color accent;
            if (face.Back)
            {
                accent = palette.Back;
                ink = Kit.Text;
                dim = Kit.Faint;
                Body(g, size, RevealRadius * s, Kit.Raised, Fade(accent, 0.6f), line);
                Inside(g, size, RevealRadius * s);
                Decor(g, figure.Suit, size, RevealDecor * s, Fade(accent, 0.7f), face.Button is null && face.Under is null);
                g.ResetClip();
                BackMark(g, new PointF(size.Width / 2f, sigilBox.Y + sigil / 2f), sigil * 1.2f, Fade(accent, 0.85f));
            }
            else
            {
                accent = palette.Accent;
                ink = palette.Ink;
                dim = palette.Dim;
                Body(g, size, RevealRadius * s, palette.Fill, Fade(accent, 0.6f), line);
                Inside(g, size, RevealRadius * s);
                Decor(g, figure.Suit, size, RevealDecor * s, DecorInk(figure.Suit, palette), face.Button is null && face.Under is null);
                g.ResetClip();
                Watermark(g, figure.Suit, new PointF(size.Width / 2f, sigilBox.Y + sigil / 2f), sigil * 1.7f, Fade(accent, 0.16f));
                Sigil(g, art, figure.Sigil, sigilBox, accent);
                if (face.Days is { } used)
                    DaysToken(g, new PointF(TokenX * s, TokenTop * s), used, s, ink, accent);
                if (face.Scans is { } total)
                    ScansToken(g, new PointF(size.Width - TokenX * s, TokenTop * s), total, s, ink, accent);
            }
            var width = size.Width - Margin * 2 * s;
            var y = TextTop * s;
            if (!face.Back)
            {
                Tracked(g, figure.Game.ToUpperInvariant(), Bold(15f * s), size.Width / 2f, y, width, 0.10f, dim);
                y += 20f * s;
                y = Title(g, figure.Title, new RectangleF(Margin * s, y, width, 0), s, ink, art);
                if (figure.Subtitle.Length > 0)
                {
                    var subtitle = Regular(16f * s);
                    Kit.DrawText(g, figure.Subtitle, subtitle, Rectangle.Round(new RectangleF(Margin * s, y, width, LineHeight(subtitle) + 2)), dim,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    y += LineHeight(subtitle);
                }
                y += 5f * s;
            }
            Tracked(g, SuitLine(figure.Suit), Bold(13f * s), size.Width / 2f, y, width, 0.14f, accent);
            y += 26f * s;
            using (var rule = new Pen(Fade(accent, 0.34f), Math.Max(1f, s)))
                g.DrawLine(rule, size.Width * 0.19f, y, size.Width * 0.81f, y);
            y += 16f * s;
            var bottom = size.Height - 16f * s;
            var control = Bold(15f * s);
            if (face.Under is { } under)
            {
                var small = Regular(13f * s);
                Kit.DrawText(g, under, small, Rectangle.Round(new RectangleF(Margin * s, bottom - 24f * s, width, 24f * s)), dim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                bottom -= 24f * s;
            }
            if (face.Button is { } text)
            {
                var pill = Math.Min(width, MeasureWidth(text, control) + 48f * s);
                var height = 30f * s;
                button = Rectangle.Round(new RectangleF((size.Width - pill) / 2f, bottom - height, pill, height));
                KitButton.PaintPill(g, button, text, control, face.ButtonEnabled, false, face.ButtonEnabled && face.ButtonHover, false);
                bottom = button.Top - 8f * s;
            }
            var describe = width - (DescriptionMargin - Margin) * 2 * s;
            var left = (size.Width - describe) / 2f;
            var body = Regular(16f * s);
            if (face.Back)
            {
                var bold = Bold(16f * s);
                y = Paragraph(g, "How to get it", bold, left, y, describe, bottom, Kit.Muted);
                if (face.Veiled)
                    JournalArt.StruckEye(g, new PointF(size.Width / 2f, y + 22f * s), 40f * s, Kit.Muted);
                else
                    Paragraph(g, face.Description, body, left, y, describe, bottom, figure.Gain == FigureGain.Price ? Kit.Rim : ink);
            }
            else
            {
                var lines = face.Description.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < lines.Length; i++)
                {
                    var last = face.Ready && i == lines.Length - 1;
                    y = Paragraph(g, lines[i], last ? Bold(16f * s) : body, left, y, describe, bottom, last ? accent : dim) + 2f * s;
                }
            }
        }
        return (bitmap, new RevealLayout(button));
    }

    static float Paragraph(Graphics g, string text, Font font, float x, float y, float width, float bottom, Color colour)
    {
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var height = Kit.MeasureText(text, font, new Size(Math.Max(1, (int)width), int.MaxValue), flags).Height;
        if (y + height <= bottom + 1)
            Kit.DrawText(g, text, font, Rectangle.Round(new RectangleF(x, y, width, height + 2)), colour, flags);
        return y + height;
    }

    static float Title(Graphics g, string title, RectangleF box, float s, Color ink, StudioAssets? art)
    {
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var px = 32f * s;
        Font font;
        int height;
        while (true)
        {
            font = art?.GlyphDeco is null ? Display(px) : Glyph(px, art);
            height = Kit.MeasureText(title, font, new Size(Math.Max(1, (int)box.Width), int.MaxValue), flags).Height;
            var widest = title.Split(' ').Max(w => MeasureWidth(w, font));
            if (height <= LineHeight(font) * 2.2f && widest <= box.Width || px <= 12f * s)
                break;
            px -= 1f * s;
        }
        Kit.DrawText(g, title, font, Rectangle.Round(new RectangleF(box.X, box.Y, box.Width, height + 2)), ink, flags);
        return box.Y + height;
    }

    static void Tracked(Graphics g, string text, Font font, float centre, float top, float width, float em, Color colour)
    {
        if (text.Length == 0)
            return;
        var px = font.SizeInPoints * Dpi / 72f;
        var widths = text.Select(c => (float)MeasureWidth(c.ToString(), font)).ToArray();
        var tracking = em * px;
        var total = widths.Sum() + tracking * (text.Length - 1);
        if (total > width && text.Length > 1)
        {
            tracking = Math.Max(0f, (width - widths.Sum()) / (text.Length - 1));
            total = widths.Sum() + tracking * (text.Length - 1);
        }
        if (total > width)
        {
            var shrink = width / total;
            font = Kit.Bold(Points(px * shrink));
            widths = text.Select(c => (float)MeasureWidth(c.ToString(), font)).ToArray();
            tracking *= shrink;
            total = widths.Sum() + tracking * (text.Length - 1);
        }
        var x = centre - total / 2f;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != ' ')
                Kit.DrawText(g, text[i].ToString(), font, new Point((int)Math.Round(x), (int)Math.Round(top)), colour, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            x += widths[i] + tracking;
        }
    }

    static void DaysToken(Graphics g, PointF at, int used, float s, Color ink, Color accent)
    {
        var d = 38f * s;
        var disc = new RectangleF(at.X - d / 2f, at.Y, d, d);
        using (var fill = new SolidBrush(Fade(accent, 0.22f)))
            g.FillEllipse(fill, disc);
        var ring = RectangleF.Inflate(disc, -2.5f * s, -2.5f * s);
        using (var track = new Pen(Fade(accent, 0.35f), 3f * s))
            g.DrawEllipse(track, ring);
        var share = Math.Min(used, FigureRecord.BonusDays) / (float)FigureRecord.BonusDays;
        if (share > 0f)
            using (var arc = new Pen(accent, 3f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(arc, ring, -90f, 360f * share);
        var value = Regular(13f * s);
        Kit.DrawText(g, $"{Math.Min(used, FigureRecord.BonusDays)} / {FigureRecord.BonusDays}", value, Rectangle.Round(new RectangleF(at.X - 30f * s, at.Y + 42f * s, 60f * s, LineHeight(value) + 2)), ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        Tracked(g, "DAYS", Bold(11f * s), at.X, at.Y + 42f * s + LineHeight(value), 54f * s, 0.14f, accent);
    }

    static void ScansToken(Graphics g, PointF at, long total, float s, Color ink, Color accent)
    {
        var d = 38f * s;
        var disc = new RectangleF(at.X - d / 2f, at.Y, d, d);
        using (var fill = new SolidBrush(Fade(accent, 0.22f)))
            g.FillEllipse(fill, disc);
        var text = total.ToString("#,0", System.Globalization.CultureInfo.CurrentCulture);
        var px = 17f * s;
        var number = Number(px);
        while (MeasureWidth(text, number) > d - 6f * s && px > 8f * s)
        {
            px -= 1f * s;
            number = Number(px);
        }
        Kit.DrawText(g, text, number, Rectangle.Round(disc), ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        Tracked(g, "SCANS", Bold(11f * s), at.X, at.Y + 42f * s, 54f * s, 0.14f, accent);
    }
}
