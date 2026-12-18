using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public sealed class KitHeading : Label
{
    const float LineShare = 0.6f;
    const float CurlShare = 1f / 3;

    readonly float _scale;
    readonly Padding _padding;
    readonly int? _height;

    public KitHeading(float scale = 1f, Padding? padding = null, int? height = null)
    {
        _scale = scale;
        _padding = padding ?? Padding.Empty;
        _height = height;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        ForeColor = Kit.Text;
        ApplyKit();
        Kit.Follow(this, ApplyKit);
    }

    int Underline => (int)Math.Round(Font.Height * LineShare);

    void ApplyKit()
    {
        Font = Kit.Bold(Kit.BodySize * _scale, this);
        Padding = new Padding(_padding.Left, _padding.Top, _padding.Right, _padding.Bottom + Underline);
        if (_height is { } height)
            Height = height + Underline;
        Invalidate();
    }

    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);
        ApplyKit();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var area = new Rectangle(Padding.Left, Padding.Top, Math.Max(0, ClientSize.Width - Padding.Horizontal), Math.Max(0, ClientSize.Height - Padding.Vertical));
        var size = Kit.MeasureText(Text, Font, area.Size, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        var middle = TextAlign is ContentAlignment.MiddleLeft or ContentAlignment.MiddleCenter or ContentAlignment.MiddleRight;
        var top = middle ? area.Top + (area.Height - size.Height) / 2 : area.Top;
        Kit.DrawText(g, Text, Font, new Point(area.Left, top), Enabled ? ForeColor : Kit.Faint, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        PaintUnderline(g, Kit.ArtOf(this), area.Left, top + size.Height, size.Width, Underline);
    }

    public static void PaintUnderline(Graphics g, KitAssets? art, int left, int top, int textWidth, int height)
    {
        if (textWidth <= 0 || height <= 0)
            return;
        var state = g.Save();
        if (Kit.Tinted(art, KitArt.DecoLine, Kit.Rim) is { } line)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var source = Kit.Opaque(art, KitArt.DecoLine);
            var curlSource = source.Width * CurlShare;
            var curlWidth = curlSource * height / source.Height;
            var lineRight = left + textWidth - curlWidth / 2;
            var y = top + 1;
            using var attributes = new System.Drawing.Imaging.ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            var lineSource = source.Width - curlSource;
            if (lineRight > left)
                g.DrawImage(line, Rectangle.Round(new RectangleF(left, y, lineRight - left, height)), source.Left, source.Top, lineSource, source.Height, GraphicsUnit.Pixel, attributes);
            g.DrawImage(line, Rectangle.Round(new RectangleF(lineRight, y, curlWidth, height)), source.Left + lineSource, source.Top, curlSource, source.Height, GraphicsUnit.Pixel, attributes);
        }
        else
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var y = top + 2.5f;
            using var pen = new Pen(Kit.Rim, 1f);
            g.DrawLine(pen, left, y, left + textWidth, y);
            using var dot = new SolidBrush(Kit.Rim);
            g.FillEllipse(dot, left + textWidth, y - 2, 4, 4);
        }
        g.Restore(state);
    }
}
