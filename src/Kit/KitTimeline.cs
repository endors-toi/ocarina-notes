using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public static class KitTimeline
{
    public const int Width = 100;
    const int BraidLeft = 14;
    const int BraidWidth = 14;
    const int Diamond = 16;
    const int TimeGap = 10;

    public static Color Core(EntryKind kind) => kind switch
    {
        EntryKind.Photo or EntryKind.Milestone or EntryKind.Quest => Kit.Gold,
        EntryKind.Screenshot => Kit.Plain,
        _ => Kit.Rim
    };

    public static void PaintCell(Graphics g, Rectangle cell, int phase, EntryKind kind, string time, bool selected, Font font, Control? owner)
    {
        var art = Kit.ArtOf(owner);
        using (var fill = new SolidBrush(selected ? Kit.HeaderBottom : Kit.Body))
            g.FillRectangle(fill, cell);
        var state = g.Save();
        g.SetClip(cell, CombineMode.Intersect);
        PaintBraid(g, cell, phase, art);
        var centre = new PointF(cell.Left + BraidLeft + BraidWidth / 2f, cell.Top + cell.Height / 2f);
        PaintDiamond(g, centre, Core(kind), art);
        g.Restore(state);
        var text = new Rectangle(cell.Left + BraidLeft + BraidWidth + TimeGap, cell.Top, Math.Max(0, cell.Width - BraidLeft - BraidWidth - TimeGap - 2), cell.Height);
        Kit.DrawText(g, time, Kit.Bold(font.SizeInPoints, owner), text, Kit.Time,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    public static void PaintBraidCell(Graphics g, Rectangle cell, int phase, Control? owner)
    {
        using (var fill = new SolidBrush(Kit.Body))
            g.FillRectangle(fill, cell);
        var state = g.Save();
        g.SetClip(cell, CombineMode.Intersect);
        PaintBraid(g, cell, phase, Kit.ArtOf(owner));
        g.Restore(state);
    }

    static void PaintBraid(Graphics g, Rectangle cell, int phase, KitAssets? art)
    {
        var left = cell.Left + BraidLeft;
        if (Kit.Tinted(art, KitArt.Braid, Kit.Braid) is { } braid)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var tile = braid.Height * BraidWidth / (float)braid.Width;
            var y = cell.Top - phase % tile;
            for (; y < cell.Bottom; y += tile)
                g.DrawImage(braid, new RectangleF(left, y, BraidWidth, tile));
            return;
        }
        using var line = new SolidBrush(Kit.Braid);
        g.FillRectangle(line, left + BraidWidth / 2f - 1, cell.Top, 2, cell.Height);
    }

    public static void PaintSpine(Graphics g, float centre, float top, float bottom, float width, Color colour, KitAssets? art)
    {
        if (bottom <= top || width <= 0)
            return;
        var state = g.Save();
        var left = centre - width / 2;
        g.SetClip(new RectangleF(left, top, width, bottom - top), CombineMode.Intersect);
        if (Kit.Tinted(art, KitArt.Braid, colour) is { } braid)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var tile = braid.Height * width / braid.Width;
            for (var y = top; y < bottom; y += tile)
                g.DrawImage(braid, new RectangleF(left, y, width, tile));
        }
        else
            using (var line = new SolidBrush(colour))
                g.FillRectangle(line, centre - 1, top, 2, bottom - top);
        g.Restore(state);
    }

    public static void PaintDiamond(Graphics g, PointF centre, Color core, KitAssets? art) => PaintDiamond(g, centre, core, art, Diamond, Kit.Text);

    public static void PaintDiamond(Graphics g, PointF centre, Color core, KitAssets? art, float diamond, Color edge)
    {
        var outline = Kit.Tinted(art, KitArt.DotOutline, edge);
        var inner = Kit.Tinted(art, KitArt.DotCore, core);
        if (outline is not null && inner is not null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var visible = Kit.Opaque(art, KitArt.DotOutline);
            var scale = diamond / (float)Math.Max(1, Math.Max(visible.Width, visible.Height));
            var size = outline.Width * scale;
            var target = new RectangleF(centre.X - size / 2, centre.Y - size / 2, size, size);
            g.DrawImage(outline, target);
            g.DrawImage(inner, target);
            return;
        }
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = diamond / 2f;
        var points = new[]
        {
            new PointF(centre.X, centre.Y - r), new PointF(centre.X + r, centre.Y),
            new PointF(centre.X, centre.Y + r), new PointF(centre.X - r, centre.Y)
        };
        using (var fill = new SolidBrush(core))
            g.FillPolygon(fill, points);
        using (var pen = new Pen(edge, 1.5f))
            g.DrawPolygon(pen, points);
        g.SmoothingMode = smoothing;
    }
}
