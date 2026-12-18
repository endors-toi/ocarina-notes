using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public abstract class WorldBody : KitScrollView
{
    protected override Color Surface => Kit.Body;

    protected const TextFormatFlags Wrapping = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

    protected Font Body => Kit.Regular(Kit.BodySize, this);
    protected Font Strong => Kit.Bold(Kit.BodySize, this);
    protected Font Small => Kit.Regular(Kit.BodySize * 0.88f, this);
    protected Font PillFont => Kit.Bold(Kit.BodySize * 0.9f, this);

    protected int Wrap(Graphics? g, string text, Font font, int x, int y, int width, Color colour, TextFormatFlags extra = TextFormatFlags.Default)
    {
        if (text.Length == 0 || width <= 0)
            return 0;
        var height = Kit.MeasureText(text, font, new Size(width, 0), Wrapping | extra).Height;
        if (g is not null)
            Kit.DrawText(g, text, font, new Rectangle(x, y, width, height), colour, Wrapping | extra);
        return height;
    }

    protected static int TextWidth(string text, Font font) => Kit.MeasureText(text, font, Size.Empty, Line).Width;

    protected int PillWidth(string text) => TextWidth(text, PillFont) + S(18) + (PillFont.Height + S(10)) / 2;

    protected int MoreFacts(Graphics? g, int x, int y, Action more)
    {
        var small = Small;
        var text = "More facts";
        var h = small.Height + S(10);
        var area = new Rectangle(x, y, TextWidth(text, small) + S(24) + h / 2, h);
        if (g is not null)
            KitButton.PaintPill(g, area, text, small, true, false, Hovered(area), false);
        Act(g, area, more);
        return h;
    }

    protected int Pills(Graphics? g, int x, int y, int width, IReadOnlyList<(string Text, bool Selected, Action Act)> pills, bool right = false)
    {
        var height = PillFont.Height + S(10);
        var gap = S(6);
        var rows = new List<List<(string Text, bool Selected, Action Act, int Width)>> { new() };
        var used = 0;
        foreach (var (text, selected, act) in pills)
        {
            var w = PillWidth(text);
            if (rows[^1].Count > 0 && used + gap + w > width)
            {
                rows.Add(new());
                used = 0;
            }
            used += (rows[^1].Count > 0 ? gap : 0) + w;
            rows[^1].Add((text, selected, act, w));
        }
        var pen = Pen(g, Surface);
        var top = y;
        foreach (var row in rows)
        {
            var span = row.Sum(r => r.Width) + gap * Math.Max(0, row.Count - 1);
            var left = right ? x + width - span : x;
            foreach (var (text, selected, act, w) in row)
            {
                KitChart.Selector(pen, new Rectangle(left, top, w, height), text, PillFont, selected, act);
                left += w + gap;
            }
            top += height + gap;
        }
        return top - gap - y;
    }

    protected void Rule(Graphics? g, int y, int x, int width, Color colour)
    {
        if (g is null)
            return;
        using var pen = new Pen(colour);
        g.DrawLine(pen, x, y, x + width, y);
    }

    protected static void Lock(Graphics? g, Rectangle box)
    {
        if (g is null)
            return;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var w = box.Width * 0.6f;
        var body = new RectangleF(box.X + (box.Width - w) / 2, box.Y + box.Height * 0.46f, w, box.Height * 0.4f);
        using (var fill = new SolidBrush(Kit.Band))
            g.FillRectangle(fill, body);
        using var pen = new Pen(Kit.Faint, Math.Max(1.2f, box.Height / 12f));
        g.DrawRectangle(pen, body.X, body.Y, body.Width, body.Height);
        var arc = body.Width * 0.62f;
        g.DrawArc(pen, body.X + (body.Width - arc) / 2, box.Y + box.Height * 0.16f, arc, box.Height * 0.6f, 180, 180);
        g.Restore(state);
    }

    protected static void Frame(Graphics? g, Rectangle bounds, Color colour)
    {
        if (g is null)
            return;
        using var edge = new Pen(colour);
        g.DrawRectangle(edge, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
    }

    protected int Columns(Graphics? g, int y, int width, int height, IReadOnlyList<(string Label, long Count)> bins, int you, bool numbers, string? leftLabel = null, string? rightLabel = null, int peak = -1)
    {
        if (bins.Count == 0)
            return 0;
        var small = Small;
        var most = Math.Max(1, bins.Max(b => b.Count));
        var gap = S(4);
        var slot = (width + gap) / (double)bins.Count;
        var top = y + (numbers ? small.Height + S(2) : 0);
        var baseline = top + height;
        for (var i = 0; i < bins.Count; i++)
        {
            var count = bins[i].Count;
            var left = (int)(i * slot);
            var w = Math.Max(1, (int)(slot - gap));
            var h = count > 0 ? Math.Max(S(4), (int)(height * count / (double)most)) : S(2);
            var colour = i == you ? Kit.Leaf : i == peak ? Kit.Rim : count > 0 ? peak >= 0 ? Kit.Track : Kit.TabSelected : Kit.Band;
            if (g is not null)
            {
                var state = g.Save();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var radius = Math.Min(S(3), Math.Min(w, h) / 2f);
                using (var fill = new SolidBrush(colour))
                using (var path = new GraphicsPath())
                {
                    var r = new RectangleF(left, baseline - h, w, h);
                    if (radius >= 1)
                    {
                        path.AddArc(r.Left, r.Top, radius * 2, radius * 2, 180, 90);
                        path.AddArc(r.Right - radius * 2, r.Top, radius * 2, radius * 2, 270, 90);
                        path.AddLine(r.Right, r.Bottom, r.Left, r.Bottom);
                        path.CloseFigure();
                    }
                    else
                        path.AddRectangle(r);
                    g.FillPath(fill, path);
                }
                g.Restore(state);
            }
            if (numbers && count > 0)
                Draw(g, count.ToString("#,0", CultureInfo.CurrentCulture), small, new Rectangle(left - S(6), baseline - h - small.Height - S(1), w + S(12), small.Height), i == you ? Kit.Leaf : i == peak ? Kit.Rim : Kit.Faint, TextFormatFlags.HorizontalCenter);
        }
        if (g is not null)
            using (var rule = new Pen(Kit.Band))
                g.DrawLine(rule, 0, baseline, width, baseline);
        var labels = baseline + S(4);
        if (leftLabel is not null || rightLabel is not null)
        {
            if (leftLabel is not null)
                Draw(g, leftLabel, small, new Rectangle(0, labels, width / 2, small.Height), Kit.Faint);
            if (rightLabel is not null)
                Draw(g, rightLabel, small, new Rectangle(width / 2, labels, width - width / 2, small.Height), Kit.Faint, TextFormatFlags.Right);
        }
        else
        {
            var widest = bins.Max(b => TextWidth(b.Label, small)) + S(6);
            var every = Math.Max(1, (int)Math.Ceiling(widest / slot));
            for (var i = 0; i < bins.Count; i += every)
            {
                var centre = i * slot + (slot - gap) / 2;
                var w = TextWidth(bins[i].Label, small) + S(2);
                var left = (int)Math.Clamp(centre - w / 2.0, 0, Math.Max(0, width - w));
                Draw(g, bins[i].Label, small, new Rectangle(left, labels, w, small.Height), i == you ? Kit.Leaf : Kit.Faint);
            }
        }
        return labels + small.Height - y;
    }

    protected Font SayFont => Kit.Regular(Kit.BodySize * 1.35f, this);
    protected Font SayBold => Kit.Bold(Kit.BodySize * 1.35f, this);

    protected int Bars(Graphics? g, IReadOnlyList<FactBar> bars, double scale, int x, int y, int width)
    {
        var body = Body;
        var strong = Strong;
        var rowHeight = body.Height + S(12);
        var textWidth = bars.Max(b => TextWidth(b.Text, strong)) + S(4);
        var lockWidth = bars.Any(b => b.Veiled) ? body.Height + S(4) : 0;
        var labelWidth = Math.Min(bars.Max(b => TextWidth(b.Label, body)) + S(4) + lockWidth, width * 2 / 5);
        var gap = S(12);
        var track = Math.Max(S(20), width - labelWidth - textWidth - gap * 2);
        for (var i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            var top = y + i * rowHeight;
            var lx = x;
            if (bar.Veiled)
            {
                Lock(g, new Rectangle(lx, top + (rowHeight - body.Height) / 2, body.Height, body.Height));
                lx += lockWidth;
            }
            Draw(g, bar.Label, body, new Rectangle(lx, top, x + labelWidth - lx, rowHeight), bar.Mine ? Kit.Text : Kit.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            var tx = x + labelWidth + gap;
            var thick = S(10);
            var box = new Rectangle(tx, top + (rowHeight - thick) / 2, track, thick);
            Capsule(g, box, Kit.Band, Color.Empty);
            var filled = scale > 0 ? (int)Math.Round(track * Math.Clamp(bar.Value / scale, 0, 1)) : 0;
            if (filled > 0)
                Capsule(g, new Rectangle(tx, box.Y, Math.Max(thick, filled), thick), bar.Mine ? Kit.Leaf : Kit.Rim, Color.Empty);
            Draw(g, bar.Text, strong, new Rectangle(tx + track + gap, top, textWidth, rowHeight), bar.Mine ? Kit.Leaf : Kit.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
        return bars.Count * rowHeight;
    }

    protected void Soft(Graphics? g, Rectangle box, double? you, double? average)
    {
        if (g is null)
            return;
        var middle = box.X + box.Width / 2;
        using (var axis = new Pen(Kit.Band))
            g.DrawLine(axis, middle, box.Y, middle, box.Bottom);
        if (you is not { } mine || average is not > 0)
            return;
        var change = Math.Clamp(mine / average.Value - 1, -0.46, 0.46);
        var w = Math.Max(1f, (float)(Math.Abs(change) * box.Width));
        var thick = S(4);
        var bar = new RectangleF(change >= 0 ? middle : middle - w, box.Y + (box.Height - thick) / 2f, w, thick);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Kit.Rounded(bar, Math.Min(thick / 2f, w / 2f)))
        using (var fill = new SolidBrush(change >= 0 ? Kit.Rim : Kit.Plain))
            g.FillPath(fill, path);
        g.Restore(state);
    }

    protected static int Shifted(Graphics? g, int x, Func<int> draw)
    {
        if (g is null)
            return draw();
        var state = g.Save();
        g.TranslateTransform(x, 0);
        var height = draw();
        g.Restore(state);
        return height;
    }

    protected int Say(Graphics? g, IReadOnlyList<(string Text, bool Strong)> runs, int x, int y, int width)
    {
        var regular = SayFont;
        var bold = SayBold;
        var space = Math.Max(1, TextWidth("x x", regular) - TextWidth("xx", regular));
        var line = Math.Max(regular.Height, bold.Height) + S(4);
        var cx = 0;
        var cy = 0;
        var spaced = false;
        foreach (var (text, strong) in runs)
        {
            var font = strong ? bold : regular;
            var words = text.Split(' ');
            for (var i = 0; i < words.Length; i++)
            {
                if (i > 0)
                    spaced = true;
                if (words[i].Length == 0)
                    continue;
                var w = TextWidth(words[i], font);
                var lead = spaced && cx > 0 ? space : 0;
                if (cx > 0 && cx + lead + w > width)
                {
                    cx = 0;
                    cy += line;
                    lead = 0;
                }
                Draw(g, words[i], font, new Rectangle(x + cx + lead, y + cy, w + S(4), line), strong ? Kit.Text : Kit.Muted, TextFormatFlags.VerticalCenter);
                cx += lead + w;
                spaced = false;
            }
        }
        return cy + line;
    }

    protected void Capsule(Graphics? g, Rectangle box, Color fill, Color edge)
    {
        if (g is null)
            return;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Kit.Pill(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1f, box.Height - 1f)))
        {
            using (var brush = new SolidBrush(fill))
                g.FillPath(brush, path);
            if (edge.A > 0)
                using (var pen = new Pen(edge))
                    g.DrawPath(pen, path);
        }
        g.Restore(state);
    }

    protected static string Number(double value) =>
        value.ToString(Math.Abs(value) >= 100 || value == Math.Floor(value) ? "#,0" : "#,0.#", CultureInfo.CurrentCulture);
}
