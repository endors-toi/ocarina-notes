using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public static class WelcomeArt
{
    public static double Clamp(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    public static double EaseOut(double t) => 1 - Math.Pow(1 - t, 3);

    public static double EaseBack(double t)
    {
        const double c = 1.9;
        var u = t - 1;
        return 1 + (c + 1) * u * u * u + c * u * u;
    }

    public static Color Fade(Color colour, double alpha) => Color.FromArgb(
        (int)(Kit.Body.R + (colour.R - Kit.Body.R) * alpha),
        (int)(Kit.Body.G + (colour.G - Kit.Body.G) * alpha),
        (int)(Kit.Body.B + (colour.B - Kit.Body.B) * alpha));

    public static Color Alpha(Color colour, double alpha) => Color.FromArgb((int)(255 * Clamp(alpha)), colour);

    public static void Draw(Graphics g, Bitmap image, RectangleF bounds, double alpha)
    {
        if (bounds.Width < 1)
            return;
        var fit = Math.Min(bounds.Width / image.Width, bounds.Height / image.Height);
        var w = image.Width * fit;
        var h = image.Height * fit;
        var target = new RectangleF(bounds.X + (bounds.Width - w) / 2, bounds.Y + (bounds.Height - h) / 2, w, h);
        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix { Matrix33 = (float)Clamp(alpha) });
        g.DrawImage(image, Rectangle.Round(target), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
    }

    public static void DrawIcon(Graphics g, string name, Rectangle box, double alpha)
    {
        if (alpha >= 1)
        {
            JournalArt.DrawIcon(g, Kit.Art, name, Kit.Rim, box, false, Kit.Rim);
            return;
        }
        using var layer = new Bitmap(Math.Max(1, box.Width), Math.Max(1, box.Height));
        using (var lg = Graphics.FromImage(layer))
        {
            lg.SmoothingMode = SmoothingMode.AntiAlias;
            JournalArt.DrawIcon(lg, Kit.Art, name, Kit.Rim, new Rectangle(0, 0, box.Width, box.Height), false, Kit.Rim);
        }
        Draw(g, layer, box, alpha);
    }

    public static void Glow(Graphics g, PointF centre, float radiusX, float radiusY, double alpha)
    {
        if (alpha <= 0)
            return;
        using var path = new GraphicsPath();
        path.AddEllipse(new RectangleF(centre.X - radiusX, centre.Y - radiusY, radiusX * 2, radiusY * 2));
        using var brush = new PathGradientBrush(path)
        {
            CenterColor = Alpha(Kit.Gold, alpha),
            SurroundColors = new[] { Alpha(Kit.Gold, 0) }
        };
        g.FillPath(brush, path);
    }

    public static void Panel(Graphics g, Rectangle panel, int radius, double alpha)
    {
        if (alpha <= 0)
            return;
        using var path = Kit.Rounded(panel, radius);
        using var fill = new SolidBrush(Fade(Kit.Raised, alpha));
        g.FillPath(fill, path);
        using var pen = new Pen(Fade(Kit.Frame, alpha), 1.5f);
        g.DrawPath(pen, path);
    }

    public static void CheckMark(Graphics g, Rectangle box, Color colour)
    {
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(colour, Math.Max(1.6f, box.Height / 7f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, new[]
        {
            new PointF(box.X + box.Width * 0.2f, box.Y + box.Height * 0.55f),
            new PointF(box.X + box.Width * 0.42f, box.Y + box.Height * 0.76f),
            new PointF(box.X + box.Width * 0.82f, box.Y + box.Height * 0.3f)
        });
        g.SmoothingMode = smoothing;
    }

    public static byte[] Pixels(Bitmap image)
    {
        var bits = image.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[image.Width * image.Height * 4];
            if (bits.Stride == image.Width * 4)
                Marshal.Copy(bits.Scan0, pixels, 0, pixels.Length);
            else
                for (var y = 0; y < image.Height; y++)
                    Marshal.Copy(bits.Scan0 + y * bits.Stride, pixels, y * image.Width * 4, image.Width * 4);
            return pixels;
        }
        finally
        {
            image.UnlockBits(bits);
        }
    }

    public static Bitmap Blurred(byte[] pixels, int width, int height, int radius)
    {
        var soft = pixels;
        for (var pass = 0; pass < 3; pass++)
            soft = BoxPass(BoxPass(soft, width, height, radius, true), width, height, radius, false);
        return FromPixels(soft, width, height);
    }

    static Bitmap FromPixels(byte[] pixels, int width, int height)
    {
        var image = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var bits = image.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            if (bits.Stride == width * 4)
                Marshal.Copy(pixels, 0, bits.Scan0, pixels.Length);
            else
                for (var y = 0; y < height; y++)
                    Marshal.Copy(pixels, y * width * 4, bits.Scan0 + y * bits.Stride, width * 4);
        }
        finally
        {
            image.UnlockBits(bits);
        }
        return image;
    }

    static byte[] BoxPass(byte[] source, int width, int height, int radius, bool horizontal)
    {
        var result = new byte[source.Length];
        var size = horizontal ? width : height;
        var lines = horizontal ? height : width;
        var prefix = new int[(size + 1) * 3];
        for (var line = 0; line < lines; line++)
        {
            Array.Clear(prefix);
            for (var i = 0; i < size; i++)
            {
                var at = (horizontal ? line * width + i : i * width + line) * 4;
                for (var c = 0; c < 3; c++)
                    prefix[(i + 1) * 3 + c] = prefix[i * 3 + c] + source[at + c];
            }
            for (var i = 0; i < size; i++)
            {
                var lo = Math.Max(0, i - radius);
                var hi = Math.Min(size - 1, i + radius);
                var count = hi - lo + 1;
                var at = (horizontal ? line * width + i : i * width + line) * 4;
                for (var c = 0; c < 3; c++)
                    result[at + c] = (byte)((prefix[(hi + 1) * 3 + c] - prefix[lo * 3 + c]) / count);
                result[at + 3] = source[at + 3];
            }
        }
        return result;
    }
}
