using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public static class CardDraw
{
    const float Prefilter = 0.8f;
    const float Flat = 0.05f;
    const float SheenAlpha = 0.22f;
    const float SheenWidth = 0.6f;
    const float SheenSpan = 3f;
    const int ShadowsKept = 24;

    static readonly Dictionary<(int, int, int, int), Bitmap> Shadows = new();
    static readonly Dictionary<Size, Bitmap> Scratch = new();
    static int[] _source = Array.Empty<int>();
    static int[] _target = Array.Empty<int>();
    static Bitmap? _warp;
    static Bitmap? _shrunk;

    public static bool IsFlat(PointF tilt) => Math.Abs(tilt.X) < Flat && Math.Abs(tilt.Y) < Flat;

    public static void Draw(Graphics g, Bitmap bitmap, PointF centre, float scale, float rot, float alpha, float scaleX = 1f)
    {
        if (alpha <= 0.004f || scale <= 0f || scaleX <= 0.01f)
            return;
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var w = bitmap.Width;
        var h = bitmap.Height;
        var still = Math.Abs(rot) < 0.01f && Math.Abs(scale - 1f) < 0.001f && scaleX >= 0.999f;
        RectangleF dest;
        if (still)
            dest = new RectangleF(MathF.Round(centre.X - w / 2f), MathF.Round(centre.Y - h / 2f), w, h);
        else
        {
            g.TranslateTransform(centre.X, centre.Y);
            g.RotateTransform(rot);
            g.ScaleTransform(scale * scaleX, scale);
            dest = new RectangleF(-w / 2f, -h / 2f, w, h);
        }
        if (alpha >= 0.996f)
            g.DrawImage(bitmap, dest, new RectangleF(0, 0, w, h), GraphicsUnit.Pixel);
        else
        {
            using var attributes = new ImageAttributes();
            attributes.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
            g.DrawImage(bitmap, new[] { dest.Location, new PointF(dest.Right, dest.Top), new PointF(dest.Left, dest.Bottom) },
                new RectangleF(0, 0, w, h), GraphicsUnit.Pixel, attributes);
        }
        g.Restore(state);
    }

    public static PointF Warp(float sx, float sy, Size size, PointF centre, float scale, float rot, PointF tilt, float distance)
    {
        var x = (sx - size.Width / 2f) * scale;
        var y = (sy - size.Height / 2f) * scale;
        var z = x * MathF.Sin(tilt.X * MathF.PI / 180f) + y * MathF.Sin(tilt.Y * MathF.PI / 180f);
        var k = 1f / (1f + z / distance);
        x *= k;
        y *= k;
        var r = rot * MathF.PI / 180f;
        var cos = MathF.Cos(r);
        var sin = MathF.Sin(r);
        return new PointF(centre.X + x * cos - y * sin, centre.Y + x * sin + y * cos);
    }

    public static void Warped(Graphics g, Bitmap bitmap, PointF centre, float scale, float rot, PointF tilt, float alpha, float distance)
    {
        if (IsFlat(tilt))
        {
            Draw(g, bitmap, centre, scale, rot, alpha);
            return;
        }
        if (alpha <= 0.004f || scale <= 0f)
            return;
        var size = bitmap.Size;
        if (scale < Prefilter)
        {
            var width = bitmap.Width;
            bitmap = Shrunk(bitmap, scale, out size);
            scale *= width / (float)size.Width;
        }
        var corners = new[]
        {
            Warp(0, 0, size, centre, scale, rot, tilt, distance),
            Warp(size.Width, 0, size, centre, scale, rot, tilt, distance),
            Warp(0, size.Height, size, centre, scale, rot, tilt, distance),
            Warp(size.Width, size.Height, size, centre, scale, rot, tilt, distance)
        };
        var visible = g.VisibleClipBounds;
        var left = (int)MathF.Floor(Math.Max(corners.Min(p => p.X), visible.Left));
        var top = (int)MathF.Floor(Math.Max(corners.Min(p => p.Y), visible.Top));
        var right = (int)MathF.Ceiling(Math.Min(corners.Max(p => p.X), visible.Right));
        var bottom = (int)MathF.Ceiling(Math.Min(corners.Max(p => p.Y), visible.Bottom));
        var w = right - left;
        var h = bottom - top;
        if (w <= 0 || h <= 0)
            return;
        var sw = size.Width;
        var sh = size.Height;
        if (_source.Length < sw * sh)
            _source = new int[sw * sh];
        var locked = bitmap.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (var y = 0; y < sh; y++)
                Marshal.Copy(locked.Scan0 + y * locked.Stride, _source, y * sw, sw);
        }
        finally
        {
            bitmap.UnlockBits(locked);
        }
        if (_target.Length < w * h)
            _target = new int[w * h];
        var target = _target;
        var source = _source;
        var r = rot * MathF.PI / 180f;
        var cos = MathF.Cos(r);
        var sin = MathF.Sin(r);
        var a = MathF.Sin(tilt.X * MathF.PI / 180f) / distance;
        var b = MathF.Sin(tilt.Y * MathF.PI / 180f) / distance;
        var inverse = 1f / scale;
        var fade = Math.Clamp(alpha, 0f, 1f);
        for (var y = 0; y < h; y++)
        {
            var dy = top + y + 0.5f - centre.Y;
            var row = y * w;
            for (var x = 0; x < w; x++)
            {
                var dx = left + x + 0.5f - centre.X;
                var u = dx * cos + dy * sin;
                var v = dy * cos - dx * sin;
                var depth = 1f - a * u - b * v;
                if (depth <= 0f)
                {
                    target[row + x] = 0;
                    continue;
                }
                var k = inverse / depth;
                var sx = u * k + sw / 2f - 0.5f;
                var sy = v * k + sh / 2f - 0.5f;
                target[row + x] = Sample(source, sw, sh, sx, sy, fade);
            }
        }
        if (_warp is null || _warp.Width < w || _warp.Height < h)
        {
            var room = new Size(Math.Max(w, _warp?.Width ?? 0), Math.Max(h, _warp?.Height ?? 0));
            _warp?.Dispose();
            _warp = new Bitmap(room.Width, room.Height, PixelFormat.Format32bppPArgb);
        }
        var output = _warp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (var y = 0; y < h; y++)
                Marshal.Copy(target, y * w, output.Scan0 + y * output.Stride, w);
        }
        finally
        {
            _warp.UnlockBits(output);
        }
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_warp, new Rectangle(left, top, w, h), new Rectangle(0, 0, w, h), GraphicsUnit.Pixel);
        g.Restore(state);
    }

    static int Sample(int[] source, int width, int height, float sx, float sy, float fade)
    {
        var fx = MathF.Floor(sx);
        var fy = MathF.Floor(sy);
        var x0 = (int)fx;
        var y0 = (int)fy;
        if (x0 < -1 || y0 < -1 || x0 >= width || y0 >= height)
            return 0;
        var tx = sx - fx;
        var ty = sy - fy;
        var p00 = Pixel(source, width, height, x0, y0);
        var p10 = Pixel(source, width, height, x0 + 1, y0);
        var p01 = Pixel(source, width, height, x0, y0 + 1);
        var p11 = Pixel(source, width, height, x0 + 1, y0 + 1);
        var w00 = (1f - tx) * (1f - ty) * fade;
        var w10 = tx * (1f - ty) * fade;
        var w01 = (1f - tx) * ty * fade;
        var w11 = tx * ty * fade;
        int Channel(int shift) => Math.Min(255, (int)(
            ((p00 >> shift) & 0xFF) * w00 + ((p10 >> shift) & 0xFF) * w10 +
            ((p01 >> shift) & 0xFF) * w01 + ((p11 >> shift) & 0xFF) * w11 + 0.5f));
        return (Channel(24) << 24) | (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }

    static int Pixel(int[] source, int width, int height, int x, int y) =>
        x < 0 || y < 0 || x >= width || y >= height ? 0 : source[y * width + x];

    static Bitmap Shrunk(Bitmap bitmap, float scale, out Size size)
    {
        size = new Size(Math.Max(1, (int)MathF.Round(bitmap.Width * scale)), Math.Max(1, (int)MathF.Round(bitmap.Height * scale)));
        if (_shrunk is null || _shrunk.Width < size.Width || _shrunk.Height < size.Height)
        {
            var room = new Size(Math.Max(size.Width, _shrunk?.Width ?? 0), Math.Max(size.Height, _shrunk?.Height ?? 0));
            _shrunk?.Dispose();
            _shrunk = new Bitmap(room.Width, room.Height, PixelFormat.Format32bppPArgb);
        }
        using var g = Graphics.FromImage(_shrunk);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.SetClip(new Rectangle(Point.Empty, size));
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var attributes = new ImageAttributes();
        attributes.SetWrapMode(WrapMode.TileFlipXY);
        g.DrawImage(bitmap, new Rectangle(Point.Empty, size), 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel, attributes);
        return _shrunk;
    }

    public static Bitmap Sheened(Bitmap card, PointF p, float weight, float radius)
    {
        if (!Scratch.TryGetValue(card.Size, out var scratch))
            Scratch[card.Size] = scratch = new Bitmap(card.Width, card.Height, PixelFormat.Format32bppPArgb);
        scratch.SetResolution(card.HorizontalResolution, card.VerticalResolution);
        using var g = Graphics.FromImage(scratch);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImageUnscaled(card, 0, 0);
        g.CompositingMode = CompositingMode.SourceOver;
        var peak = (int)Math.Round(255 * SheenAlpha * Math.Clamp(weight, 0f, 1f));
        if (peak <= 0)
            return scratch;
        var w = (float)card.Width;
        var h = (float)card.Height;
        var n = new PointF(1f / w, -1f / h);
        var squared = n.X * n.X + n.Y * n.Y;
        n = new PointF(n.X / squared, n.Y / squared);
        var c = new PointF(w / 2f, h / 2f);
        var from = new PointF(c.X - SheenSpan * n.X, c.Y - SheenSpan * n.Y);
        var to = new PointF(c.X + SheenSpan * n.X, c.Y + SheenSpan * n.Y);
        var at = p.X - p.Y;
        float Position(float d) => Math.Clamp((d + SheenSpan) / (2 * SheenSpan), 0f, 1f);
        var clear = Color.FromArgb(0, Color.White);
        var lit = Color.FromArgb(peak, Color.White);
        var stops = new List<(float, Color)> { (0f, clear) };
        foreach (var (d, colour) in new[] { (at - SheenWidth, clear), (at, lit), (at + SheenWidth, clear) })
        {
            var position = Position(d);
            if (position > stops[^1].Item1 && position < 1f)
                stops.Add((position, colour));
        }
        stops.Add((1f, clear));
        using var brush = new LinearGradientBrush(from, to, clear, clear);
        brush.InterpolationColors = new ColorBlend
        {
            Positions = stops.Select(s => s.Item1).ToArray(),
            Colors = stops.Select(s => s.Item2).ToArray()
        };
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Kit.Rounded(new RectangleF(CardArt.Pad + 0.5f, CardArt.Pad + 0.5f, w - CardArt.Pad * 2 - 1f, h - CardArt.Pad * 2 - 1f), radius);
        g.FillPath(brush, path);
        return scratch;
    }

    public static void Shadow(Graphics g, PointF centre, SizeF card, float scale, float blur, float radius, float alpha, PointF offset)
    {
        if (alpha <= 0.004f || card.Width <= 0 || card.Height <= 0)
            return;
        var key = ((int)Math.Round(card.Width), (int)Math.Round(card.Height), (int)Math.Round(blur), (int)Math.Round(radius));
        if (!Shadows.TryGetValue(key, out var shadow))
        {
            if (Shadows.Count >= ShadowsKept)
            {
                foreach (var old in Shadows.Values)
                    old.Dispose();
                Shadows.Clear();
            }
            Shadows[key] = shadow = Soft(key.Item1, key.Item2, key.Item3, key.Item4);
        }
        var w = shadow.Width * scale;
        var h = shadow.Height * scale;
        var dest = new RectangleF(centre.X + offset.X - w / 2f, centre.Y + offset.Y - h / 2f, w, h);
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix { Matrix33 = Math.Clamp(alpha, 0f, 1f) });
        g.DrawImage(shadow, new[] { dest.Location, new PointF(dest.Right, dest.Top), new PointF(dest.Left, dest.Bottom) },
            new RectangleF(0, 0, shadow.Width, shadow.Height), GraphicsUnit.Pixel, attributes);
        g.Restore(state);
    }

    static Bitmap Soft(int width, int height, int blur, int radius)
    {
        blur = Math.Max(1, blur);
        var w = width + blur * 2;
        var h = height + blur * 2;
        var pixels = new int[w * h];
        var half = new PointF(width / 2f - radius, height / 2f - radius);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var qx = Math.Abs(x + 0.5f - w / 2f) - half.X;
                var qy = Math.Abs(y + 0.5f - h / 2f) - half.Y;
                var outside = MathF.Sqrt(MathF.Pow(Math.Max(qx, 0f), 2) + MathF.Pow(Math.Max(qy, 0f), 2));
                var dist = outside + Math.Min(Math.Max(qx, qy), 0f) - radius;
                var t = Math.Clamp(dist / blur, 0f, 1f);
                var a = dist <= 0f ? 1f : 1f - t * t * (3f - 2f * t);
                pixels[y * w + x] = (int)Math.Round(a * 255) << 24;
            }
        var bitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        var locked = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (var y = 0; y < h; y++)
                Marshal.Copy(pixels, y * w, locked.Scan0 + y * locked.Stride, w);
        }
        finally
        {
            bitmap.UnlockBits(locked);
        }
        return bitmap;
    }

    public static void Flip(Graphics g, Bitmap front, Bitmap back, float t, PointF centre, float scale, float rot, float alpha)
    {
        t = Math.Clamp(t, 0f, 1f);
        var squeeze = Math.Abs(MathF.Cos(MathF.PI * t));
        Draw(g, t < 0.5f ? back : front, centre, scale, rot, alpha, squeeze);
    }

    public static void Forget()
    {
        foreach (var bitmap in Shadows.Values)
            bitmap.Dispose();
        Shadows.Clear();
        foreach (var bitmap in Scratch.Values)
            bitmap.Dispose();
        Scratch.Clear();
        _warp?.Dispose();
        _warp = null;
        _shrunk?.Dispose();
        _shrunk = null;
    }
}
