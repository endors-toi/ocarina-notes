using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using static OcarinaNotes.HeroCurve;

namespace OcarinaNotes;

public static class HeroPaint
{
    public static void Fade(Graphics g, Rectangle box, Color colour, LinearGradientMode mode, bool fromStart)
    {
        if (box.Width <= 0 || box.Height <= 0)
            return;
        var brushBox = Rectangle.Inflate(box, mode == LinearGradientMode.Horizontal ? 1 : 0, mode == LinearGradientMode.Vertical ? 1 : 0);
        using var brush = new LinearGradientBrush(brushBox, fromStart ? colour : Color.FromArgb(0, colour), fromStart ? Color.FromArgb(0, colour) : colour, mode);
        g.FillRectangle(brush, box);
    }

    public static Color Lerp(Color a, Color b, double k) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));

    public static double Wrap(double value, double span) => span <= 0 ? 0 : value - Math.Floor(value / span) * span;

    public static void Lensed(Graphics g, SolidBrush brush, Pen arc, PointF c, float rh, double einstein, double sx, double sy, float r, double alpha)
    {
        var dx = sx - c.X;
        var dy = sy - c.Y;
        var d = Math.Sqrt(dx * dx + dy * dy);
        if (d < 0.5)
            return;
        var ux = dx / d;
        var uy = dy / d;
        var root = Math.Sqrt(d * d + 4 * einstein * einstein);
        var angle = Math.Atan2(dy, dx) * 180 / Math.PI;
        foreach (var (at, side, weight) in new[] { ((d + root) / 2, 1.0, 1.0), ((root - d) / 2, -1.0, 0.7) })
        {
            if (at < rh * 1.08)
                continue;
            var stretch = at / d;
            var shown = alpha * weight * Math.Min(1.8, Math.Sqrt(side > 0 ? stretch : stretch * stretch));
            if (side < 0 && shown < 6)
                continue;
            var tone = Color.FromArgb(Math.Clamp((int)shown, 0, 255), Kit.Muted);
            var px = (float)(c.X + ux * at * side);
            var py = (float)(c.Y + uy * at * side);
            var sweep = 2 * r * stretch / at * 180 / Math.PI;
            if (sweep < 2.2 * r / at * 180 / Math.PI || sweep < 3)
            {
                brush.Color = tone;
                g.FillEllipse(brush, px - r, py - r, r * 2, r * 2);
                continue;
            }
            arc.Color = tone;
            arc.Width = r * 2;
            var mid = side > 0 ? angle : angle + 180;
            var span = (float)Math.Min(300, sweep);
            g.DrawArc(arc, (float)(c.X - at), (float)(c.Y - at), (float)(at * 2), (float)(at * 2), (float)(mid - span / 2), span);
        }
    }

    public static void Faded(Graphics g, Bitmap image, float x, float y, double alpha)
    {
        if (alpha <= 0.01)
            return;
        var box = new Rectangle((int)Math.Round(x), (int)Math.Round(y), image.Width, image.Height);
        if (alpha >= 0.99)
        {
            g.DrawImage(image, box);
            return;
        }
        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix { Matrix33 = (float)alpha });
        g.DrawImage(image, box, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
    }

    public static void Keep(List<(PointF At, float Fade)> path, PointF p, float fade, float gap, bool force)
    {
        if (path.Count > 0 && !force)
        {
            var (q, f) = path[^1];
            if (Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y) < gap && Math.Abs(fade - f) < 0.5f / FadeLevels)
                return;
        }
        path.Add((p, fade));
    }

    public static double Smoothstep(double u)
    {
        u = Math.Clamp(u, 0, 1);
        return u * u * (3 - 2 * u);
    }

    public static void Turn(Graphics g, Rectangle area, Bitmap sprite, PointF c, float radius, double angle, double alpha)
    {
        if (radius < 1 || alpha <= 0.01)
            return;
        var visible = RectangleF.Intersect(new RectangleF(c.X - radius, c.Y - radius, radius * 2, radius * 2), area);
        if (visible.Width < 1 || visible.Height < 1)
            return;
        using var attributes = alpha < 0.99 ? new ImageAttributes() : null;
        attributes?.SetColorMatrix(new ColorMatrix { Matrix33 = (float)alpha });
        using var brush = attributes is null ? new TextureBrush(sprite, WrapMode.Clamp) : new TextureBrush(sprite, new Rectangle(0, 0, sprite.Width, sprite.Height), attributes) { WrapMode = WrapMode.Clamp };
        var k = radius * 2 / sprite.Width;
        brush.TranslateTransform(c.X, c.Y);
        brush.RotateTransform((float)(Wrap(angle, Math.PI * 2) * 180 / Math.PI));
        brush.ScaleTransform(k, k);
        brush.TranslateTransform(-sprite.Width / 2f, -sprite.Height / 2f);
        g.FillRectangle(brush, visible);
    }

    public static bool Within(PointF c, float r, Rectangle box)
    {
        var dx = Math.Max(Math.Abs(box.Left - c.X), Math.Abs(box.Right - c.X));
        var dy = Math.Max(Math.Abs(box.Top - c.Y), Math.Abs(box.Bottom - c.Y));
        return dx * dx + dy * dy <= r * r;
    }

    public static void Glow(Graphics g, Rectangle area, Bitmap sprite, PointF c, float radius, double alpha)
    {
        if (radius < 1 || alpha <= 0.01)
            return;
        var dest = new RectangleF(c.X - radius, c.Y - radius, radius * 2, radius * 2);
        var visible = RectangleF.Intersect(dest, area);
        if (visible.Width < 1 || visible.Height < 1)
            return;
        var k = sprite.Width / dest.Width;
        using var attributes = new ImageAttributes();
        attributes.SetWrapMode(WrapMode.TileFlipXY);
        attributes.SetColorMatrix(new ColorMatrix { Matrix33 = (float)Math.Min(1, alpha) });
        g.DrawImage(sprite, Rectangle.Round(visible), (visible.X - dest.X) * k, (visible.Y - dest.Y) * k, visible.Width * k, visible.Height * k, GraphicsUnit.Pixel, attributes);
    }

    public static void Comet(Graphics g, List<PointF> trail, Color tint, Color hot, float width)
    {
        if (trail.Count < 3)
            return;
        var head = trail[0];
        var tail = trail[^1];
        var dx = head.X - tail.X;
        var dy = head.Y - tail.Y;
        var length = (float)Math.Sqrt(dx * dx + dy * dy);
        if (length < 2)
            return;
        Ribbon(g, trail, width * 3.2f, tint, 60, dx / length, dy / length);
        Ribbon(g, trail, width, hot, 235, dx / length, dy / length);
    }

    public static void Ribbon(Graphics g, List<PointF> trail, float width, Color colour, int alpha, float ux, float uy)
    {
        var n = trail.Count;
        var shape = new PointF[n * 2];
        for (var k = 0; k < n; k++)
        {
            var a = trail[Math.Max(0, k - 1)];
            var b = trail[Math.Min(n - 1, k + 1)];
            var dx = a.X - b.X;
            var dy = a.Y - b.Y;
            var length = (float)Math.Sqrt(dx * dx + dy * dy);
            var (nx, ny) = length < 0.001f ? (-uy, ux) : (-dy / length, dx / length);
            var half = width / 2 * (float)Math.Pow(1 - k / (double)(n - 1), 1.3);
            shape[k] = new PointF(trail[k].X + nx * half, trail[k].Y + ny * half);
            shape[n * 2 - 1 - k] = new PointF(trail[k].X - nx * half, trail[k].Y - ny * half);
        }
        var head = trail[0];
        var tail = trail[^1];
        var start = new PointF(head.X + ux * width, head.Y + uy * width);
        using var brush = new LinearGradientBrush(start, tail, Color.FromArgb(alpha, colour), Color.FromArgb(0, colour)) { WrapMode = WrapMode.TileFlipX };
        g.FillPolygon(brush, shape);
    }

    public static int Quantize(float size)
    {
        var n = (int)Math.Round(size);
        return n < 64 ? Math.Max(6, n) : n < 128 ? n / 2 * 2 : n / 4 * 4;
    }
}
