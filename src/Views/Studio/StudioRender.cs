using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace OcarinaNotes;

public sealed class StudioLayers : IDisposable
{
    Bitmap? _photo;
    (Bitmap? Source, Rectangle Crop, Size Size) _photoKey;
    Bitmap? _frame;
    (StudioAssets? Art, string Frame, string Colour, Size Size) _frameKey;

    public Bitmap Photo(Bitmap source, Rectangle crop, Size size, Action<Graphics, RectangleF> draw)
    {
        if (_photo is not null && ReferenceEquals(_photoKey.Source, source) && _photoKey.Crop == crop && _photoKey.Size == size)
            return _photo;
        _photo?.Dispose();
        _photo = null;
        var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bitmap))
            draw(g, new RectangleF(0, 0, size.Width, size.Height));
        _photo = bitmap;
        _photoKey = (source, crop, size);
        return bitmap;
    }

    public Bitmap Frame(StudioAssets? art, string frame, string colour, Size size, Action<Graphics, RectangleF> draw)
    {
        if (_frame is not null && ReferenceEquals(_frameKey.Art, art) && _frameKey.Frame == frame && _frameKey.Colour == colour && _frameKey.Size == size)
            return _frame;
        _frame?.Dispose();
        _frame = null;
        var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bitmap))
            draw(g, new RectangleF(0, 0, size.Width, size.Height));
        _frame = bitmap;
        _frameKey = (art, frame, colour, size);
        return bitmap;
    }

    public void Forget()
    {
        _photo?.Dispose();
        _photo = null;
        _frame?.Dispose();
        _frame = null;
        _photoKey = default;
        _frameKey = default;
    }

    public void Dispose() => Forget();
}

public static class StudioRender
{
    const float CaptionShare = 0.055f;
    const float DateShare = 0.032f;
    const float TextShadow = 0.04f;
    const float CaptionShadowLight = 0.70f;
    const float FrameShadowLight = 0.60f;
    const float FrameShadowOffset = 0.0025f;
    const float PlainInset = 0.015f;
    const float NpcNameShare = 0.070f;
    const float NpcNameToSub = 0.354f;
    const float NpcDecoToSub = 1.88f;
    const float NpcDecoGap = 0.18f;
    const string BoldFallback = "Segoe UI Semibold";
    const string BodyFallback = "Segoe UI";
    const int FontsKept = 32;

    static readonly Dictionary<(string, float, bool), Font> Fonts = new();
    static readonly object FontLock = new();
    static Graphics? _measure;

    public static float Scale(StudioEdit edit, RectangleF target) => target.Width / Math.Max(1, edit.Crop.Width);

    public static PointF ToTarget(StudioEdit edit, RectangleF target, double x, double y)
    {
        var scale = Scale(edit, target);
        return new PointF(target.X + (float)(x - edit.Crop.X) * scale, target.Y + (float)(y - edit.Crop.Y) * scale);
    }

    public static PointF ToSource(StudioEdit edit, RectangleF target, PointF point)
    {
        var scale = Scale(edit, target);
        return new PointF(edit.Crop.X + (point.X - target.X) / scale, edit.Crop.Y + (point.Y - target.Y) / scale);
    }

    public static SizeF StampSize(StudioStampPlacement stamp, StudioAssets? art)
    {
        var height = (float)stamp.Height;
        if (art?.Stamp(stamp.Family, stamp.Name) is { } found)
            return new SizeF(height * found.Bitmap.Width / found.Bitmap.Height, height);
        return new SizeF(height, height);
    }

    public static PointF[] StampCorners(StudioEdit edit, StudioStampPlacement stamp, StudioAssets? art, RectangleF target)
    {
        var scale = Scale(edit, target);
        var size = StampSize(stamp, art);
        var centre = ToTarget(edit, target, stamp.X, stamp.Y);
        var points = new[]
        {
            new PointF(-size.Width / 2 * scale, -size.Height / 2 * scale),
            new PointF(size.Width / 2 * scale, -size.Height / 2 * scale),
            new PointF(size.Width / 2 * scale, size.Height / 2 * scale),
            new PointF(-size.Width / 2 * scale, size.Height / 2 * scale)
        };
        using var turn = new Matrix();
        turn.Translate(centre.X, centre.Y);
        turn.Rotate((float)stamp.Rotation);
        turn.TransformPoints(points);
        return points;
    }

    public static RectangleF CaptionBounds(StudioEdit edit, StudioAssets? art, string date, RectangleF target)
    {
        var size = CaptionSize(edit, art, date, target);
        if (size.IsEmpty)
            return RectangleF.Empty;
        return new RectangleF(target.X + (float)edit.Caption.X * target.Width, target.Y + (float)edit.Caption.Y * target.Height, size.Width, size.Height);
    }

    static SizeF CaptionSize(StudioEdit edit, StudioAssets? art, string date, RectangleF target)
    {
        lock (FontLock)
        {
            _measure ??= Graphics.FromHwnd(IntPtr.Zero);
            _measure.PageUnit = GraphicsUnit.Pixel;
            _measure.TextRenderingHint = TextRenderingHint.AntiAlias;
            using var format = Format();
            float width = 0, height = 0;
            if (NpcLayout(edit, art, target, _measure) is { } npc)
            {
                width = npc.Width;
                height = npc.Height;
            }
            foreach (var (text, font) in Lines(edit, art, date, target))
            {
                width = Math.Max(width, _measure.MeasureString(text, font, PointF.Empty, format).Width);
                height += font.GetHeight(_measure);
            }
            return width <= 0 || height <= 0 ? SizeF.Empty : new SizeF(width, height);
        }
    }

    public static void Draw(Graphics g, Bitmap source, StudioEdit edit, StudioAssets? art, string date, RectangleF target, bool draft, StudioLayers? layers = null)
    {
        if (target.Width <= 0 || target.Height <= 0)
            return;
        var state = g.Save();
        try
        {
            g.SetClip(target, CombineMode.Intersect);
            var whole = target.X == MathF.Round(target.X) && target.Y == MathF.Round(target.Y) && target.Width == MathF.Round(target.Width) && target.Height == MathF.Round(target.Height);
            var size = new Size((int)target.Width, (int)target.Height);
            if (layers is not null && whole)
            {
                var photo = layers.Photo(source, edit.Crop.Rectangle, size, (lg, r) => DrawPhoto(lg, source, edit, r, false));
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImageUnscaled(photo, (int)target.X, (int)target.Y);
            }
            else
                DrawPhoto(g, source, edit, target, draft);
            g.InterpolationMode = draft ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingMode = CompositingMode.SourceOver;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            foreach (var stamp in edit.Stamps)
                DrawStamp(g, edit, stamp, art, target, attributes);
            if (layers is not null && whole && HasFrame(edit))
            {
                var frame = layers.Frame(art, edit.Frame, StudioEdit.Hex(edit.Tint), size, (lg, r) =>
                {
                    lg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    lg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    lg.SmoothingMode = SmoothingMode.AntiAlias;
                    using var frameAttributes = new ImageAttributes();
                    frameAttributes.SetWrapMode(WrapMode.TileFlipXY);
                    DrawFrame(lg, edit, art, r, frameAttributes);
                });
                g.DrawImageUnscaled(frame, (int)target.X, (int)target.Y);
            }
            else
                DrawFrame(g, edit, art, target, attributes);
            DrawCaption(g, edit, art, date, target);
        }
        finally
        {
            g.Restore(state);
        }
    }

    public static Bitmap Export(Bitmap source, StudioEdit edit, StudioAssets? art, string date, bool upscaled = false)
    {
        var size = upscaled ? edit.Output : edit.Crop.Rectangle.Size;
        var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var g = Graphics.FromImage(bitmap);
            Draw(g, source, edit, art, date, new RectangleF(0, 0, bitmap.Width, bitmap.Height), false);
            return bitmap;
        }
        catch (Exception)
        {
            bitmap.Dispose();
            throw;
        }
    }

    public static FontFamily? CaptionFamily(string font, StudioAssets? art) => font == StudioEdit.GlyphFont && art?.GlyphDeco is { } glyph ? glyph : Kit.Art?.Bold;

    static FontFamily? DateFamily(string font, StudioAssets? art) => font == StudioEdit.GlyphFont && art?.GlyphPlain is { } glyph ? glyph : Kit.Art?.Body;

    static bool HasFrame(StudioEdit edit) => edit.Frame != StudioEdit.NoFrame && !string.IsNullOrEmpty(edit.Frame);

    static void DrawPhoto(Graphics g, Bitmap source, StudioEdit edit, RectangleF target, bool draft)
    {
        var crop = edit.Crop.Rectangle;
        var exact = target.X == MathF.Round(target.X) && target.Y == MathF.Round(target.Y) && target.Width == crop.Width && target.Height == crop.Height;
        if (exact)
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(source, Rectangle.Round(target), crop, GraphicsUnit.Pixel);
            return;
        }
        g.InterpolationMode = draft ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingMode = CompositingMode.SourceCopy;
        using var attributes = new ImageAttributes();
        attributes.SetWrapMode(WrapMode.TileFlipXY);
        g.DrawImage(source, new[] { target.Location, new PointF(target.Right, target.Top), new PointF(target.Left, target.Bottom) }, crop, GraphicsUnit.Pixel, attributes);
    }

    static void DrawStamp(Graphics g, StudioEdit edit, StudioStampPlacement stamp, StudioAssets? art, RectangleF target, ImageAttributes attributes)
    {
        var scale = Scale(edit, target);
        var size = StampSize(stamp, art);
        var w = size.Width * scale;
        var h = size.Height * scale;
        if (w <= 0 || h <= 0)
            return;
        var centre = ToTarget(edit, target, stamp.X, stamp.Y);
        var transform = g.Transform;
        g.TranslateTransform(centre.X, centre.Y);
        g.RotateTransform((float)stamp.Rotation);
        var box = new RectangleF(-w / 2, -h / 2, w, h);
        if (art?.Stamp(stamp.Family, stamp.Name) is { } found)
        {
            var bitmap = found.Bitmap;
            g.DrawImage(bitmap, new[] { box.Location, new PointF(box.Right, box.Top), new PointF(box.Left, box.Bottom) }, new RectangleF(0, 0, bitmap.Width, bitmap.Height), GraphicsUnit.Pixel, attributes);
        }
        else
            DrawPlainStamp(g, box);
        g.Transform = transform;
    }

    static void DrawPlainStamp(Graphics g, RectangleF box)
    {
        using (var path = Kit.Rounded(box, Math.Max(1, box.Height * 0.12f)))
        using (var fill = new SolidBrush(Kit.Plain))
            g.FillPath(fill, path);
        var font = PixelFont(Kit.Art?.Bold, BoldFallback, Math.Max(1, box.Height * 0.6f));
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        using var brush = new SolidBrush(Kit.Text);
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.DrawString("?", font, brush, box, format);
        g.TextRenderingHint = hint;
    }

    static void DrawFrame(Graphics g, StudioEdit edit, StudioAssets? art, RectangleF target, ImageAttributes attributes)
    {
        if (!HasFrame(edit))
            return;
        if (art?.Frame(edit.Frame) is { } frame)
        {
            var offset = target.Height * FrameShadowOffset;
            Quarters(g, art.Tinted(frame.Mask, edit.Shadow(FrameShadowLight)), new RectangleF(target.X + offset, target.Y + offset, target.Width, target.Height), attributes);
            Quarters(g, art.Tinted(frame.Mask, edit.Tint), target, attributes);
            return;
        }
        var width = Math.Max(1f, target.Height * 0.004f);
        using var pen = new Pen(edit.Tint, width);
        foreach (var inset in new[] { PlainInset, PlainInset * 2 })
        {
            var d = target.Height * inset;
            g.DrawRectangle(pen, target.X + d, target.Y + d, target.Width - d * 2, target.Height - d * 2);
        }
    }

    static void Quarters(Graphics g, Bitmap mask, RectangleF r, ImageAttributes attributes)
    {
        var source = new RectangleF(0, 0, mask.Width, mask.Height);
        var mx = r.X + r.Width / 2;
        var my = r.Y + r.Height / 2;
        g.DrawImage(mask, new[] { new PointF(r.Left, r.Top), new PointF(mx, r.Top), new PointF(r.Left, my) }, source, GraphicsUnit.Pixel, attributes);
        g.DrawImage(mask, new[] { new PointF(r.Right, r.Top), new PointF(mx, r.Top), new PointF(r.Right, my) }, source, GraphicsUnit.Pixel, attributes);
        g.DrawImage(mask, new[] { new PointF(r.Left, r.Bottom), new PointF(mx, r.Bottom), new PointF(r.Left, my) }, source, GraphicsUnit.Pixel, attributes);
        g.DrawImage(mask, new[] { new PointF(r.Right, r.Bottom), new PointF(mx, r.Bottom), new PointF(r.Right, my) }, source, GraphicsUnit.Pixel, attributes);
    }

    static List<(string Text, Font Font)> Lines(StudioEdit edit, StudioAssets? art, string date, RectangleF target)
    {
        var lines = new List<(string, Font)>();
        if (edit.Caption.Shown && edit.Caption.Text.Length > 0 && edit.Caption.Kind != StudioCaption.NpcKind)
            lines.Add((edit.Caption.Text, PixelFont(CaptionFamily(edit.Font, art), BoldFallback, target.Height * CaptionShare * (float)edit.Caption.Size)));
        if (edit.Date && date.Length > 0)
            lines.Add((date, PixelFont(DateFamily(edit.Font, art), BodyFallback, target.Height * DateShare * (float)edit.Caption.Size)));
        return lines;
    }

    sealed record NpcCaptionLayout(Font Name, Font Sub, float NameWidth, float SubWidth, float Deco, float Gap, float RowWidth, float Width, float NameHeight, float RowHeight)
    {
        public float Height => NameHeight + RowHeight;
    }

    static NpcCaptionLayout? NpcLayout(StudioEdit edit, StudioAssets? art, RectangleF target, Graphics measure)
    {
        if (!edit.Caption.Shown || edit.Caption.Kind != StudioCaption.NpcKind || target.Height <= 0)
            return null;
        var name = edit.Caption.Text.Trim().ToUpperInvariant();
        var sub = edit.Caption.Sub.Trim();
        if (name.Length == 0 && sub.Length == 0)
            return null;
        var nameFont = PixelFont(art?.GlyphDeco, BoldFallback, target.Height * NpcNameShare * (float)edit.Caption.Size);
        var subFont = PixelFont(Kit.Art?.Body, BodyFallback, nameFont.Size * NpcNameToSub);
        using var format = Format();
        var nameWidth = name.Length == 0 ? 0 : measure.MeasureString(name, nameFont, PointF.Empty, format).Width;
        var subWidth = sub.Length == 0 ? 0 : measure.MeasureString(sub, subFont, PointF.Empty, format).Width;
        var deco = sub.Length == 0 || art?.NpcDeco is null ? 0 : subFont.Size * NpcDecoToSub;
        var gap = deco > 0 ? subFont.Size * NpcDecoGap : 0;
        var rowWidth = deco * 2 + gap * 2 + subWidth;
        var nameHeight = name.Length == 0 ? 0 : nameFont.GetHeight(measure);
        var rowHeight = sub.Length == 0 ? 0 : Math.Max(subFont.GetHeight(measure), deco);
        return new NpcCaptionLayout(nameFont, subFont, nameWidth, subWidth, deco, gap, rowWidth, Math.Max(nameWidth, rowWidth), nameHeight, rowHeight);
    }

    static void DrawDeco(Graphics g, Bitmap bitmap, RectangleF box, bool mirror)
    {
        if (box.Width <= 0 || box.Height <= 0)
            return;
        var source = new RectangleF(0, 0, bitmap.Width, bitmap.Height);
        var points = mirror
            ? new[] { new PointF(box.Right, box.Top), new PointF(box.Left, box.Top), new PointF(box.Right, box.Bottom) }
            : new[] { new PointF(box.Left, box.Top), new PointF(box.Right, box.Top), new PointF(box.Left, box.Bottom) };
        g.DrawImage(bitmap, points, source, GraphicsUnit.Pixel);
    }

    static void DrawCaption(Graphics g, StudioEdit edit, StudioAssets? art, string date, RectangleF target)
    {
        var lines = Lines(edit, art, date, target);
        var npc = NpcLayout(edit, art, target, g);
        if (lines.Count == 0 && npc is null)
            return;
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using var format = Format();
        using var shadow = new SolidBrush(edit.Shadow(CaptionShadowLight));
        using var colour = new SolidBrush(edit.Tint);
        var x = target.X + (float)edit.Caption.X * target.Width;
        var y = target.Y + (float)edit.Caption.Y * target.Height;
        if (npc is not null)
        {
            var centre = x + npc.Width / 2;
            var name = edit.Caption.Text.Trim().ToUpperInvariant();
            if (name.Length > 0)
            {
                var offset = npc.Name.Size * TextShadow;
                var left = centre - npc.NameWidth / 2;
                g.DrawString(name, npc.Name, shadow, new PointF(left + offset, y + offset), format);
                g.DrawString(name, npc.Name, colour, new PointF(left, y), format);
            }
            y += npc.NameHeight;
            var sub = edit.Caption.Sub.Trim();
            if (sub.Length > 0)
            {
                var left = centre - npc.RowWidth / 2;
                if (npc.Deco > 0 && art?.NpcDeco is { } deco)
                {
                    var tinted = art.Tinted(deco, edit.Tint);
                    var box = new RectangleF(left, y + (npc.RowHeight - npc.Deco) / 2, npc.Deco, npc.Deco);
                    DrawDeco(g, tinted, box, false);
                    DrawDeco(g, tinted, new RectangleF(left + npc.RowWidth - npc.Deco, box.Y, npc.Deco, npc.Deco), true);
                }
                var offset = npc.Sub.Size * TextShadow;
                var textX = left + npc.Deco + npc.Gap;
                g.DrawString(sub, npc.Sub, shadow, new PointF(textX + offset, y + offset), format);
                g.DrawString(sub, npc.Sub, colour, new PointF(textX, y), format);
            }
            y += npc.RowHeight;
        }
        foreach (var (text, font) in lines)
        {
            var offset = font.Size * TextShadow;
            g.DrawString(text, font, shadow, new PointF(x + offset, y + offset), format);
            g.DrawString(text, font, colour, new PointF(x, y), format);
            y += font.GetHeight(g);
        }
        g.TextRenderingHint = hint;
    }

    static StringFormat Format()
    {
        var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        format.FormatFlags &= ~StringFormatFlags.LineLimit;
        return format;
    }

    static Font PixelFont(FontFamily? family, string fallback, float pixels)
    {
        var size = (float)Math.Round(Math.Max(1, pixels), 1);
        var name = family?.Name ?? fallback;
        lock (FontLock)
        {
            if (Fonts.TryGetValue((name, size, family is not null), out var known) && (family is null || known.FontFamily.Equals(family)))
                return known;
            if (Fonts.Count >= FontsKept)
                Fonts.Clear();
            Font made;
            try
            {
                made = family is not null ? new Font(family, size, FontStyle.Regular, GraphicsUnit.Pixel) : new Font(name, size, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            catch (ArgumentException)
            {
                made = new Font(FontFamily.GenericSansSerif, size, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            Fonts[(name, size, family is not null)] = made;
            return made;
        }
    }
}
