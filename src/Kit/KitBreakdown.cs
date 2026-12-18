using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed class KitBreakdown : ScrollableControl
{
    const int Inset = 10;
    const int Cut = 8;
    const int Inner = 12;
    const int RowPad = 6;
    const int Indent = 16;
    const int LineGap = 4;
    const int IconPad = 6;
    const int IconGap = 8;
    const int PlainSeparator = 40;
    const float HeadingScale = 1.15f;
    const float NumberScale = 2.0f;

    IReadOnlyList<DaySection> _sections = Array.Empty<DaySection>();
    string _copy = "";
    readonly ContextMenuStrip _menu;

    Func<string, Bitmap?>? _icons;

    public void UseIcons(Func<string, Bitmap?> icons)
    {
        _icons = icons;
        Invalidate();
    }

    public KitBreakdown()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Kit.Body;
        ForeColor = Kit.Text;
        AutoScroll = true;
        TabStop = true;
        Kit.Theme(this, "DarkMode_Explorer");
        KitScrollbar.Thin(this);
        _menu = new ContextMenuStrip();
        _menu.Items.Add("Copy", null, (_, _) => Copy());
        KitStripRenderer.Style(_menu, this);
        ContextMenuStrip = _menu;
        Kit.Follow(this, Relayout);
    }

    public void Show(DayRecord? record)
    {
        if (record is null)
            Show(Array.Empty<DaySection>(), "");
        else
            Show(record.Sections, record.Text());
    }

    public void Show(IReadOnlyList<DaySection> sections, string copy)
    {
        if (ReferenceEquals(sections, _sections) && copy == _copy)
            return;
        _sections = sections;
        _copy = copy;
        Relayout();
    }

    void Relayout()
    {
        AutoScrollMinSize = new Size(0, Measure(ClientSize.Width));
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Relayout();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Relayout();
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        base.OnMouseDown(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.C))
        {
            Copy();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void Copy()
    {
        if (_copy.Length == 0)
            return;
        try
        {
            Clipboard.SetText(_copy);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
        }
    }

    Font BodyFont => Kit.Regular(Kit.BodySize, this);
    Font HeadingFont => Kit.Bold(Kit.BodySize * HeadingScale, this);
    Font NumberFont => Kit.Number(Kit.BodySize * NumberScale, this);

    int RowHeight => Math.Max(HeadingFont.Height, NumberFont.Height) + RowPad * 2;

    int Measure(int width) => Lay(null, width);

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Kit.Body);
        e.Graphics.TranslateTransform(0, AutoScrollPosition.Y);
        Lay(e.Graphics, ClientSize.Width);
    }

    int Lay(Graphics? g, int width)
    {
        var art = Kit.ArtOf(this);
        var body = BodyFont;
        var panelLeft = Inset;
        var panelWidth = Math.Max(40, width - Inset * 2);
        var innerLeft = panelLeft + Inner;
        var innerWidth = panelWidth - Inner * 2;
        var y = Inset + Inner;
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;
        var steps = new List<Action<Graphics>>();
        if (_sections.Count == 0)
        {
            var size = Kit.MeasureText(DayRecord.Empty, body, new Size(innerWidth, 0), flags);
            var at = new Rectangle(innerLeft, y, innerWidth, size.Height);
            steps.Add(gr => Kit.DrawText(gr, DayRecord.Empty, body, at, Kit.Text, flags));
            y += size.Height;
        }
        for (var s = 0; s < _sections.Count; s++)
        {
            var section = _sections[s];
            if (s > 0)
            {
                var height = body.Height;
                var top = y + LineGap;
                steps.Add(gr => PaintSeparator(gr, art, innerLeft, innerWidth, top, height));
                y = top + height + LineGap;
            }
            var row = new Rectangle(innerLeft, y, innerWidth, RowHeight);
            var sectionCopy = section;
            steps.Add(gr => PaintRow(gr, row, sectionCopy));
            y += row.Height + LineGap;
            var iconSize = section.Lines.Any(l => l.Icon is not null) ? body.Height + LogicalToDeviceUnits(IconPad) : 0;
            var textLeft = innerLeft + Indent + (iconSize > 0 ? iconSize + LogicalToDeviceUnits(IconGap) : 0);
            var textWidth = Math.Max(1, innerLeft + innerWidth - textLeft);
            foreach (var line in section.Lines)
            {
                var size = Kit.MeasureText(line.Text, body, new Size(textWidth, 0), flags);
                var height = Math.Max(size.Height, iconSize);
                var at = new Rectangle(textLeft, y + (height - size.Height) / 2, textWidth, size.Height);
                var text = line.Text;
                if (iconSize > 0)
                {
                    var box = new Rectangle(innerLeft + Indent, y + (height - iconSize) / 2, iconSize, iconSize);
                    var key = line.Icon;
                    steps.Add(gr => PaintIcon(gr, key is null ? null : _icons?.Invoke(key), box));
                }
                steps.Add(gr => Kit.DrawText(gr, text, body, at, Kit.Text, flags));
                y += height + LineGap;
            }
        }
        var panelBottom = y + Inner - (_sections.Count > 0 ? LineGap : 0);
        var panel = new Rectangle(panelLeft, Inset, panelWidth, panelBottom - Inset);
        if (g is not null)
        {
            PaintPanel(g, panel);
            foreach (var step in steps)
                step(g);
        }
        return panel.Bottom + Inset;
    }

    static void PaintPanel(Graphics g, Rectangle r)
    {
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = new GraphicsPath();
        float l = r.Left + 0.5f, t = r.Top + 0.5f, rt = r.Right - 0.5f, b = r.Bottom - 0.5f;
        path.AddPolygon(new[]
        {
            new PointF(l + Cut, t), new PointF(rt - Cut, t), new PointF(rt, t + Cut), new PointF(rt, b - Cut),
            new PointF(rt - Cut, b), new PointF(l + Cut, b), new PointF(l, b - Cut), new PointF(l, t + Cut)
        });
        using (var fill = new SolidBrush(Kit.Raised))
            g.FillPath(fill, path);
        using (var pen = new Pen(Kit.Frame))
            g.DrawPath(pen, path);
        g.SmoothingMode = smoothing;
    }

    void PaintRow(Graphics g, Rectangle row, DaySection section)
    {
        using (var band = new SolidBrush(Kit.Band))
            g.FillRectangle(band, row);
        var heading = HeadingFont;
        var number = NumberFont;
        var baseline = row.Top + RowPad + Math.Max(Ascent(g, heading), Ascent(g, number));
        Kit.DrawText(g, section.Heading, heading, new Point(row.Left + 8, baseline - Ascent(g, heading)), Kit.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        if (section.Total is not { } total)
            return;
        var text = total.ToString(System.Globalization.CultureInfo.CurrentCulture);
        var size = Kit.MeasureText(text, number, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        Kit.DrawText(g, text, number, new Point(row.Right - 8 - size.Width, baseline - Ascent(g, number)), Kit.Text, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    static void PaintIcon(Graphics g, Bitmap? icon, Rectangle box)
    {
        if (icon is null)
        {
            JournalArt.PlainDiamond(g, new PointF(box.X + box.Width / 2f, box.Y + box.Height / 2f), Kit.Plain, Math.Max(3f, box.Width / 5f));
            return;
        }
        var scale = Math.Min(box.Width / (float)icon.Width, box.Height / (float)icon.Height);
        var w = icon.Width * scale;
        var h = icon.Height * scale;
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(icon, new RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
        g.Restore(state);
    }

    static int Ascent(Graphics g, Font font)
    {
        var family = font.FontFamily;
        var ascent = family.GetCellAscent(font.Style);
        var spacing = family.GetLineSpacing(font.Style);
        return (int)Math.Round(font.GetHeight(g) * ascent / Math.Max(1, spacing));
    }

    static void PaintSeparator(Graphics g, KitAssets? art, int left, int width, int top, int height)
    {
        if (Kit.Tinted(art, KitArt.Separator, Kit.Frame) is { } mark)
        {
            var state = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var source = Kit.Opaque(art, KitArt.Separator);
            var w = source.Width * height / (float)source.Height;
            var target = new RectangleF(left + (width - w) / 2, top, w, height);
            g.DrawImage(mark, new[] { target.Location, new PointF(target.Right, target.Top), new PointF(target.Left, target.Bottom) }, source, GraphicsUnit.Pixel);
            g.Restore(state);
            return;
        }
        using var pen = new Pen(Kit.Frame);
        var y = top + height / 2;
        g.DrawLine(pen, left + (width - PlainSeparator) / 2, y, left + (width + PlainSeparator) / 2, y);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _menu.Dispose();
        base.Dispose(disposing);
    }
}
