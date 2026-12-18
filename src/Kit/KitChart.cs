using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed record ChartColumn(string Label, double Value, double? Ghost, Action? Open);

public sealed record RankRow(string Name, long Value, string Text, Bitmap? Icon = null);

public sealed record SharePart(string Name, double Amount, string Text, Bitmap? Icon = null);

public static class KitChart
{
    public const int Shown = 10;
    const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
    const int BarMost = 24;
    const int Round = 4;
    const int Gap = 2;
    static readonly Color[] ShareColours = { Kit.Rim, Kit.Gold, Kit.Leaf, Kit.Parchment, Kit.Muted, Kit.Faint, Kit.Plain };

    public static Font Small(ChartPen p) => Kit.Regular(Kit.BodySize * 0.88f, p.Owner);

    public static void Text(ChartPen p, string text, Font font, Rectangle bounds, Color colour, TextFormatFlags flags = TextFormatFlags.Default)
    {
        if (p.G is not null)
            Kit.DrawText(p.G, text, font, bounds, colour, Line | flags);
    }

    public static int Measure(string text, Font font) => Kit.MeasureText(text, font, Size.Empty, Line).Width;

    public static int Across(ChartPen p, int dx, Func<ChartPen, int> draw)
    {
        static Rectangle Move(Rectangle r, int dx) => new(r.X + dx, r.Y, r.Width, r.Height);
        var shifted = new ChartPen(p.G, p.Owner, p.S, (r, a) => p.Act(Move(r, dx), a), r => p.Hovered(Move(r, dx)), p.Surface);
        p.G?.TranslateTransform(dx, 0);
        try
        {
            return draw(shifted);
        }
        finally
        {
            p.G?.TranslateTransform(-dx, 0);
        }
    }

    static void Rule(ChartPen p, int x, int y, int width)
    {
        if (p.G is null)
            return;
        using var pen = new Pen(Kit.Band);
        p.G.DrawLine(pen, x, y, x + width, y);
    }

    static GraphicsPath Capped(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        radius = Math.Min(radius, Math.Min(r.Width / 2, r.Height));
        if (radius <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddLine(r.Left, r.Bottom, r.Left, r.Top + radius);
        path.AddArc(r.Left, r.Top, radius * 2, radius * 2, 180, 90);
        path.AddArc(r.Right - radius * 2, r.Top, radius * 2, radius * 2, 270, 90);
        path.AddLine(r.Right, r.Top + radius, r.Right, r.Bottom);
        path.CloseFigure();
        return path;
    }

    static void Fill(ChartPen p, RectangleF r, Color colour, bool capped)
    {
        if (p.G is null || r.Width <= 0 || r.Height <= 0)
            return;
        var state = p.G.Save();
        p.G.SmoothingMode = SmoothingMode.AntiAlias;
        using (var brush = new SolidBrush(colour))
        {
            if (capped)
            {
                using var path = Capped(r, p.S(Round));
                p.G.FillPath(brush, path);
            }
            else
                p.G.FillRectangle(brush, r);
        }
        p.G.Restore(state);
    }

    public static double Nice(double most)
    {
        if (most <= 0)
            return 1;
        var power = Math.Pow(10, Math.Floor(Math.Log10(most)));
        foreach (var step in new[] { 1, 2, 2.5, 5, 10 })
            if (step * power >= most)
                return step * power;
        return 10 * power;
    }

    public static int Columns(ChartPen p, int y, int width, IReadOnlyList<ChartColumn> columns, Func<double, string> axis, int plot = 120)
    {
        var small = Small(p);
        var height = p.S(plot);
        if (columns.Count == 0)
            return 0;
        var top = Nice(columns.Max(c => Math.Max(c.Value, c.Ghost ?? 0)));
        var topText = axis(top);
        var gutter = Measure(topText, small) + p.S(8);
        var x0 = gutter;
        var plotWidth = Math.Max(1, width - gutter);
        var plotTop = y + small.Height / 2;
        var baseline = plotTop + height;
        Text(p, topText, small, new Rectangle(0, plotTop - small.Height / 2, gutter - p.S(6), small.Height), Kit.Faint, TextFormatFlags.Right);
        Text(p, axis(0), small, new Rectangle(0, baseline - small.Height / 2, gutter - p.S(6), small.Height), Kit.Faint, TextFormatFlags.Right);
        Rule(p, x0, plotTop, plotWidth);
        var slot = plotWidth / (double)columns.Count;
        var bar = (float)Math.Max(1, Math.Min(p.S(BarMost), slot * (columns.Any(c => c.Ghost is not null) ? 0.5 : 0.7)));
        var most = columns.Select((c, i) => (c, i)).OrderByDescending(c => c.c.Value).First();
        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var centre = x0 + slot * (i + 0.5);
            var area = new Rectangle((int)(x0 + slot * i), plotTop, Math.Max(1, (int)Math.Ceiling(slot)), height);
            if (column.Open is not null && p.Hovered(area))
                Fill(p, area, Kit.Band, false);
            if (column.Ghost is { } ghost && ghost > 0)
            {
                var h = (float)(height * ghost / top);
                Fill(p, new RectangleF((float)centre - bar * 0.85f, baseline - h, bar, h), Kit.Plain, true);
            }
            if (column.Value > 0)
            {
                var h = Math.Max(1f, (float)(height * column.Value / top));
                var left = column.Ghost is not null ? (float)centre - bar * 0.15f : (float)centre - bar / 2;
                Fill(p, new RectangleF(left, baseline - h, bar, h), Kit.Rim, true);
            }
            if (column.Open is not null)
                p.Act(area, column.Open);
        }
        if (most.c.Value > 0)
        {
            var text = axis(most.c.Value);
            var w = Measure(text, small);
            var centre = x0 + slot * (most.i + 0.5);
            var h = (int)(height * most.c.Value / top);
            var labelTop = Math.Max(plotTop - small.Height, baseline - h - small.Height - p.S(2));
            if (labelTop > y - small.Height)
                Text(p, text, small, new Rectangle((int)Math.Clamp(centre - w / 2.0, x0, x0 + plotWidth - w), labelTop, w + 1, small.Height), Kit.Muted);
        }
        Rule(p, x0, baseline, plotWidth);
        var label = columns.Max(c => Measure(c.Label, small)) + p.S(10);
        var every = Math.Max(1, (int)Math.Ceiling(label / slot));
        var labels = baseline + p.S(4);
        for (var i = 0; i < columns.Count; i += every)
        {
            var w = Measure(columns[i].Label, small);
            var centre = x0 + slot * (i + 0.5);
            var left = (int)Math.Clamp(centre - w / 2.0, x0, Math.Max(x0, x0 + plotWidth - w));
            Text(p, columns[i].Label, small, new Rectangle(left, labels, w + 1, small.Height), Kit.Faint);
        }
        return labels + small.Height - y;
    }

    public static void Selector(ChartPen p, Rectangle bounds, string text, Font font, bool selected, Action act)
    {
        if (p.G is not null)
        {
            KitStrip.Tab(p.G, bounds, text, font, selected, !selected && p.Hovered(bounds));
        }
        if (!selected)
            p.Act(bounds, act);
    }

    public static int More(ChartPen p, int y, int width, int hidden, bool open, Action toggle)
    {
        var small = Small(p);
        var text = open ? "Show fewer" : $"+{hidden} more";
        var height = small.Height + p.S(8);
        var area = new Rectangle(0, y + p.S(2), Math.Min(width, Measure(text, small) + p.S(24) + height / 2), height);
        if (p.G is not null)
            KitButton.PaintPill(p.G, area, text, small, true, false, p.Hovered(area), false);
        p.Act(area, toggle);
        return height + p.S(8);
    }

    public const int Podium = 3;

    public static Font Lead(ChartPen p) => Kit.Display(Kit.BodySize * 1.3f, p.Owner);

    public static (Font Name, Font Value, Color NameColour, Color ValueColour, Color Bar) Place(ChartPen p, int rank, Font body)
    {
        if (rank == 0)
            return (Kit.Bold(Kit.BodySize, p.Owner), Lead(p), Kit.Gold, Kit.Gold, Kit.Gold);
        if (rank < Podium)
            return (Kit.Bold(Kit.BodySize, p.Owner), Kit.Bold(Kit.BodySize, p.Owner), Kit.Text, Kit.Text, Kit.Rim);
        return (body, body, Kit.Text, Kit.Muted, Kit.Rim);
    }

    public static void DrawIcon(ChartPen p, Bitmap? icon, Rectangle box)
    {
        if (p.G is null)
            return;
        if (icon is null)
        {
            JournalArt.PlainDiamond(p.G, new PointF(box.X + box.Width / 2f, box.Y + box.Height / 2f), Kit.Plain, Math.Max(3f, box.Width / 5f));
            return;
        }
        var scale = Math.Min(box.Width / (float)icon.Width, box.Height / (float)icon.Height);
        var w = icon.Width * scale;
        var h = icon.Height * scale;
        var state = p.G.Save();
        p.G.InterpolationMode = InterpolationMode.HighQualityBicubic;
        p.G.PixelOffsetMode = PixelOffsetMode.HighQuality;
        p.G.DrawImage(icon, new RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
        p.G.Restore(state);
    }

    public static int Ranked(ChartPen p, int y, int width, IReadOnlyList<RankRow> rows, Font body, bool all = false)
    {
        var start = y;
        var most = Math.Max(1, rows.Count == 0 ? 1 : rows.Max(r => r.Value));
        var icons = rows.Any(r => r.Icon is not null);
        var iconSize = icons ? body.Height + p.S(8) : 0;
        var indent = icons ? iconSize + p.S(8) : 0;
        var rank = 0;
        foreach (var row in all ? rows : rows.Take(Shown))
        {
            var (nameFont, valueFont, nameColour, valueColour, bar) = Place(p, rank++, body);
            var line = Math.Max(Math.Max(nameFont.Height, valueFont.Height), iconSize);
            if (icons)
                DrawIcon(p, row.Icon, new Rectangle(0, y + (line - iconSize) / 2, iconSize, iconSize));
            var valueWidth = Measure(row.Text, valueFont);
            Text(p, row.Name, nameFont, new Rectangle(indent, y + (line - nameFont.Height) / 2, Math.Max(0, width - indent - valueWidth - p.S(12)), nameFont.Height), nameColour);
            Text(p, row.Text, valueFont, new Rectangle(width - valueWidth - p.S(1), y + (line - valueFont.Height) / 2, valueWidth + 1, valueFont.Height), valueColour);
            y += line + p.S(3);
            if (p.G is not null)
            {
                using (var track = new SolidBrush(Kit.Track))
                    p.G.FillRectangle(track, indent, y, width - indent, p.S(4));
                var filled = (int)Math.Round((width - indent) * Math.Clamp(row.Value / (double)most, 0, 1));
                if (filled > 0)
                    using (var fill = new SolidBrush(bar))
                        p.G.FillRectangle(fill, indent, y, filled, p.S(4));
            }
            y += p.S(13);
        }
        return y - start;
    }

    public static int Share(ChartPen p, int y, int width, IReadOnlyList<SharePart> parts, Font body)
    {
        var start = y;
        if (parts.Count > ShareColours.Length)
        {
            var kept = parts.Take(ShareColours.Length - 1).ToList();
            var rest = parts.Skip(ShareColours.Length - 1).ToList();
            kept.Add(new SharePart("Other", rest.Sum(r => r.Amount), ""));
            parts = kept;
        }
        var total = parts.Sum(s => s.Amount);
        var barHeight = p.S(14);
        var gap = p.S(Gap);
        var usable = width - gap * Math.Max(0, parts.Count - 1);
        var x = 0f;
        for (var i = 0; i < parts.Count; i++)
        {
            var w = total <= 0 ? 0 : Math.Max(p.S(2), (float)(usable * parts[i].Amount / total));
            var segment = new RectangleF(x, y, Math.Min(w, width - x), barHeight);
            Fill(p, segment, ShareColours[i], false);
            x += w + gap;
        }
        y += barHeight + p.S(10);
        var swatch = p.S(10);
        var icons = parts.Any(s => s.Icon is not null);
        var iconSize = icons ? body.Height + p.S(8) : 0;
        var indent = swatch + p.S(8) + (icons ? iconSize + p.S(6) : 0);
        for (var i = 0; i < parts.Count; i++)
        {
            var (nameFont, valueFont, nameColour, valueColour, _) = Place(p, i, body);
            var line = Math.Max(Math.Max(nameFont.Height, valueFont.Height), iconSize);
            Fill(p, new RectangleF(0, y + (line - swatch) / 2f, swatch, swatch), ShareColours[i], false);
            if (icons)
                DrawIcon(p, parts[i].Icon, new Rectangle(swatch + p.S(8), y + (line - iconSize) / 2, iconSize, iconSize));
            var valueWidth = Measure(parts[i].Text, valueFont);
            Text(p, parts[i].Name, nameFont, new Rectangle(indent, y + (line - nameFont.Height) / 2, Math.Max(0, width - indent - p.S(12) - valueWidth), nameFont.Height), nameColour);
            Text(p, parts[i].Text, valueFont, new Rectangle(width - valueWidth - p.S(1), y + (line - valueFont.Height) / 2, valueWidth + 1, valueFont.Height), valueColour);
            y += line + p.S(5);
        }
        return y - start;
    }

    public static int Steps(ChartPen p, int y, int width, IReadOnlyList<(DateTime Time, double Value)> samples, DateTime start, DateTime end, int plot = 100)
    {
        var small = Small(p);
        if (samples.Count == 0)
            return 0;
        var low = Math.Max(0, Math.Floor((samples.Min(s => s.Value) - 0.01) * 20) / 20);
        var high = Math.Min(1, Math.Ceiling((samples.Max(s => s.Value) + 0.01) * 20) / 20);
        if (high - low < 0.05)
            high = Math.Min(1, low + 0.05);
        static string Percent(double v) => (v * 100).ToString("0'%'", CultureInfo.CurrentCulture);
        var gutter = Measure(Percent(high), small) + p.S(8);
        var plotWidth = Math.Max(1, width - gutter);
        var plotTop = y + small.Height / 2;
        var height = p.S(plot);
        var baseline = plotTop + height;
        Text(p, Percent(high), small, new Rectangle(0, plotTop - small.Height / 2, gutter - p.S(6), small.Height), Kit.Faint, TextFormatFlags.Right);
        Text(p, Percent(low), small, new Rectangle(0, baseline - small.Height / 2, gutter - p.S(6), small.Height), Kit.Faint, TextFormatFlags.Right);
        Rule(p, gutter, plotTop, plotWidth);
        Rule(p, gutter, baseline, plotWidth);
        var span = Math.Max(1, (end - start).TotalSeconds);
        float X(DateTime t) => gutter + (float)(plotWidth * Math.Clamp((t - start).TotalSeconds / span, 0, 1));
        float Y(double v) => baseline - (float)(height * (v - low) / (high - low));
        var points = new List<PointF>();
        for (var i = 0; i < samples.Count; i++)
        {
            var (time, value) = samples[i];
            var until = i + 1 < samples.Count ? samples[i + 1].Time : end;
            points.Add(new PointF(X(time), Y(value)));
            points.Add(new PointF(X(until), Y(value)));
        }
        if (p.G is not null)
        {
            var state = p.G.Save();
            p.G.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Kit.Gold, p.S(2)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                if (points.Count > 1)
                    p.G.DrawLines(pen, points.ToArray());
            var last = points[^1];
            var r = p.S(4);
            using (var ring = new SolidBrush(p.Surface))
                p.G.FillEllipse(ring, last.X - r - p.S(2), last.Y - r - p.S(2), (r + p.S(2)) * 2, (r + p.S(2)) * 2);
            using (var dot = new SolidBrush(Kit.Gold))
                p.G.FillEllipse(dot, last.X - r, last.Y - r, r * 2, r * 2);
            p.G.Restore(state);
        }
        var labels = baseline + p.S(4);
        var from = When.Short(start);
        var to = When.Short(end);
        Text(p, from, small, new Rectangle(gutter, labels, Measure(from, small) + 1, small.Height), Kit.Faint);
        var toWidth = Measure(to, small);
        Text(p, to, small, new Rectangle(width - toWidth - 1, labels, toWidth + 1, small.Height), Kit.Faint);
        return labels + small.Height - y;
    }
}
