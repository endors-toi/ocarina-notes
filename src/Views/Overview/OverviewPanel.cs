using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace OcarinaNotes;

public abstract class OverviewPanel : JournalView
{
    protected const TextFormatFlags Plain = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    protected const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

    readonly List<(Rectangle Bounds, Action Act)> _acts = new();
    readonly Logger _log;
    readonly string _name;
    string? _failed;
    string? _broken;
    Rectangle _over;
    bool _down;

    protected OverviewPanel(string name, Logger log)
    {
        _name = name;
        _log = log;
    }

    public void Failed(string? message)
    {
        if (message == _failed)
            return;
        _failed = message;
        Invalidate();
    }

    protected abstract void PaintPanel(Graphics g);

    protected void Act(Rectangle bounds, Action act) => _acts.Add((bounds, act));

    protected bool Hovered(Rectangle bounds) => !_over.IsEmpty && _over == bounds;

    protected static int Measure(string text, Font font) => text.Length == 0 ? 0 : Kit.MeasureText(text, font, Size.Empty, Plain).Width + 2;

    protected static string Trimmed(string text, Font font, int width)
    {
        if (width <= 0)
            return "";
        if (Measure(text, font) <= width)
            return text;
        var words = text.Split(' ');
        for (var n = words.Length - 1; n > 0; n--)
        {
            var shown = string.Join(' ', words, 0, n).TrimEnd(',', ';', ':', '·', ' ') + "…";
            if (Measure(shown, font) <= width)
                return shown;
        }
        return "";
    }

    protected static void Fitted(Graphics g, string text, Font font, Rectangle bounds, Color colour)
    {
        var shown = Trimmed(text, font, bounds.Width);
        if (shown.Length > 0)
            Kit.DrawText(g, shown, font, new Rectangle(bounds.X, bounds.Y, bounds.Width + 2, bounds.Height), colour, Plain);
    }

    protected int Message(Graphics g, string text, Rectangle area, Color colour, TextFormatFlags extra = TextFormatFlags.Default)
    {
        var font = Kit.Regular(Kit.BodySize, this);
        var height = Kit.MeasureText(text, font, new Size(Math.Max(1, area.Width), 0), Wrap).Height;
        Kit.DrawText(g, text, font, area, colour, Wrap | extra);
        return height;
    }

    protected static void Bar(Graphics g, Rectangle bounds, double share, Color colour)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;
        using (var track = new SolidBrush(Kit.Band))
            g.FillRectangle(track, bounds);
        var filled = (int)Math.Round(bounds.Width * Math.Clamp(share, 0, 1));
        if (filled > 0)
            using (var fill = new SolidBrush(colour))
                g.FillRectangle(fill, bounds.X, bounds.Y, filled, bounds.Height);
    }

    protected void Tile(Graphics g, Rectangle bounds, bool hovered)
    {
        if (bounds.Width <= 1 || bounds.Height <= 1)
            return;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Kit.Rounded(new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1.5f, bounds.Height - 1.5f), S(6)))
        {
            using (var fill = new SolidBrush(Color.FromArgb(0x1A, 0x15, 0x12)))
                g.FillPath(fill, path);
            using var edge = new Pen(hovered ? Kit.Rim : Kit.Band);
            g.DrawPath(edge, path);
        }
        g.Restore(state);
    }

    protected Size PillSize(string text, Font font)
    {
        var height = font.Height + S(10);
        return new Size(Measure(text, font) + S(18) + height / 2, height);
    }

    protected void Pill(Graphics g, Rectangle bounds, string text, Font font, Action act)
    {
        KitButton.PaintPill(g, bounds, text, font, true, false, Hovered(bounds), Hovered(bounds) && _down);
        Act(bounds, act);
    }

    protected void Selector(Graphics g, Rectangle bounds, KitGlyph glyph, bool selected, Action act)
    {
        var hovered = Hovered(bounds);
        KitStrip.Pill(g, bounds, selected, hovered);
        var side = bounds.Height - S(12);
        KitGlyphs.Paint(g, glyph, new RectangleF(bounds.X + (bounds.Width - side) / 2f, bounds.Y + (bounds.Height - side) / 2f, side, side), selected ? Kit.Gold : hovered ? Kit.Text : Kit.Muted);
        if (!selected)
            Act(bounds, act);
    }

    protected void Badge(Graphics g, Rectangle bounds, string text, Font font, Color colour)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Kit.Pill(new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1.5f, bounds.Height - 1.5f)))
        {
            using var fill = new SolidBrush(Color.FromArgb(60, colour));
            g.FillPath(fill, path);
        }
        g.Restore(state);
        Kit.DrawText(g, text, font, bounds, colour, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    protected Size BadgeSize(string text, Font font) => new(Measure(text, font) + S(12), font.Height + S(4));

    protected static void DrawFit(Graphics g, Bitmap bitmap, Rectangle box, Rectangle? part = null, float alpha = 1f)
    {
        var source = part ?? new Rectangle(Point.Empty, bitmap.Size);
        if (source.Width <= 0 || source.Height <= 0)
            return;
        var scale = Math.Min(box.Width / (float)source.Width, box.Height / (float)source.Height);
        var w = source.Width * scale;
        var h = source.Height * scale;
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var target = new RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        if (alpha >= 1f)
            g.DrawImage(bitmap, target, source, GraphicsUnit.Pixel);
        else
        {
            using var faded = new ImageAttributes();
            faded.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
            g.DrawImage(bitmap, Rectangle.Round(target), source.X, source.Y, source.Width, source.Height, GraphicsUnit.Pixel, faded);
        }
        g.Restore(state);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        _acts.Clear();
        if (_failed is not null)
        {
            Message(e.Graphics, _failed, ClientRectangle, Kit.Faint);
            return;
        }
        try
        {
            PaintPanel(e.Graphics);
            _broken = null;
        }
        catch (Exception ex)
        {
            _acts.Clear();
            var line = $"Overview: the {_name} panel could not be drawn: {ex.GetType().Name}: {ex.Message}";
            if (line != _broken)
            {
                _broken = line;
                _log.Write(line);
            }
            e.Graphics.Clear(BackColor);
            Message(e.Graphics, $"This could not be drawn: {ex.Message}", ClientRectangle, Kit.Faint);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;
        _down = true;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _down = false;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left)
            Press(e.Location);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left)
            Press(e.Location);
    }

    void Press(Point at) => _acts.LastOrDefault(a => a.Bounds.Contains(at)).Act?.Invoke();

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var over = _acts.LastOrDefault(a => a.Bounds.Contains(e.Location)).Bounds;
        if (over != _over)
        {
            _over = over;
            Cursor = over.IsEmpty ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _over = Rectangle.Empty;
        _down = false;
        Cursor = Cursors.Default;
        Invalidate();
    }
}
