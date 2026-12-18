using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using static OcarinaNotes.HeroCurve;
using static OcarinaNotes.HeroPaint;

namespace OcarinaNotes;

public static class HeroSprites
{
    public static Bitmap MakeAccretion(int n)
    {
        var stops = new (double At, Color Tint, double Alpha)[] { (0, EmberHot, 0.5), (0.1, Ember, 0.3), (0.45, Ember, 0.07), (1, Ember, 0) };
        var pixels = new int[n * n];
        var c = (n - 1) / 2.0;
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var d = Math.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / (n / 2.0);
                if (d >= 1)
                    continue;
                var angle = Math.Atan2(y - c, x - c);
                var inner = 0.92 * Rim(angle) / 2.3;
                var s = Math.Max(0, (d - inner) / (1 - inner));
                var k = 1;
                while (k < stops.Length - 1 && stops[k].At < s)
                    k++;
                var (a0, t0, l0) = stops[k - 1];
                var (a1, t1, l1) = stops[k];
                var u = Math.Clamp((s - a0) / (a1 - a0), 0, 1);
                var tint = Lerp(t0, t1, u);
                var beam = 0.5 + 0.5 * Math.Cos(angle - Facing);
                var a = Math.Min(1, (l0 + (l1 - l0) * u) * (0.45 + 0.8 * beam * beam));
                pixels[y * n + x] = ((int)Math.Round(a * 255) << 24) | ((int)(tint.R * a) << 16) | ((int)(tint.G * a) << 8) | (int)(tint.B * a);
            }
        return FromPixels(pixels, n);
    }

    public static Bitmap MakeShadow(int n)
    {
        var pixels = new int[n * n];
        var c = (n - 1) / 2.0;
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var d = Math.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / (n / 2.0) * 1.1;
                var rim = Rim(Math.Atan2(y - c, x - c));
                var a = 0.985 * (1 - Smoothstep((d - 0.74 * rim) / (0.28 * rim)));
                pixels[y * n + x] = (int)Math.Round(a * 255) << 24;
            }
        return FromPixels(pixels, n);
    }

    public static Bitmap MakeSwirl(int n, double reach, double inner, double peak, double outer, int seed, double strength)
    {
        var random = new Random(seed);
        var modes = new[] { 3, 5, 8, 11, 13, 17, 23 }.Select(m => (M: m, Amp: 0.4 + random.NextDouble() * (m < 10 ? 1 : 0.7), Phase: random.NextDouble() * Math.PI * 2)).ToArray();
        var sum = modes.Sum(m => m.Amp);
        var knotPhase = random.NextDouble() * Math.PI * 2;
        var pixels = new int[n * n];
        var c = (n - 1) / 2.0;
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var rho = Math.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / (n / 2.0) * reach;
                if (rho >= outer || rho <= inner)
                    continue;
                var angle = Math.Atan2(y - c, x - c);
                var along = angle + 2.4 * Math.Log(rho);
                var streak = 0.0;
                foreach (var (m, amp, phase) in modes)
                    streak += amp * Math.Sin(m * along + phase);
                var v = Math.Pow(Math.Max(0, streak / sum * 1.6), 1.5);
                var knot = 0.55 + 0.45 * Math.Sin(9 * Math.Log(rho) + 3 * angle + knotPhase);
                var envelope = Smoothstep((rho - inner) / (peak - inner)) * (1 - Smoothstep((rho - peak) / (outer - peak)));
                var a = Math.Clamp(strength * v * knot * envelope, 0, 1);
                if (a <= 0.002)
                    continue;
                var tint = Lerp(EmberHot, Ember, Math.Clamp((rho - inner) / (outer - inner) * 1.6, 0, 1));
                pixels[y * n + x] = ((int)Math.Round(a * 255) << 24) | ((int)(tint.R * a) << 16) | ((int)(tint.G * a) << 8) | (int)(tint.B * a);
            }
        return FromPixels(pixels, n);
    }

    public static Bitmap MakeOrb(int n)
    {
        const int Sub = 4;
        var pixels = new int[n * n];
        var c = n / 2.0;
        var radius = n / 2.0 - 1;
        var white = Color.FromArgb(255, 255, 250);
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                double a = 0, r = 0, gr = 0, b = 0;
                for (var sy = 0; sy < Sub; sy++)
                    for (var sx = 0; sx < Sub; sx++)
                    {
                        var dx = x + (sx + 0.5) / Sub - c;
                        var dy = y + (sy + 0.5) / Sub - c;
                        var d = Math.Sqrt(dx * dx + dy * dy) / radius;
                        if (d > 1)
                            continue;
                        var tint = d < 0.55 ? Lerp(white, EmberHot, Math.Pow(d / 0.55, 1.5)) : Lerp(EmberHot, Ember, (d - 0.55) / 0.45);
                        a += 1;
                        r += tint.R;
                        gr += tint.G;
                        b += tint.B;
                    }
                if (a == 0)
                    continue;
                var share = a / (Sub * Sub);
                pixels[y * n + x] = ((int)Math.Round(share * 255) << 24) | ((int)(r / a * share) << 16) | ((int)(gr / a * share) << 8) | (int)(b / a * share);
            }
        return FromPixels(pixels, n);
    }

    public static Bitmap FromPixels(int[] pixels, int n)
    {
        var bitmap = new Bitmap(n, n, PixelFormat.Format32bppPArgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, n, n), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (var y = 0; y < n; y++)
                Marshal.Copy(pixels, y * n, data.Scan0 + y * data.Stride, n);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return bitmap;
    }

    public static Bitmap MakeHalo(int n, Color tint)
    {
        var pixels = new int[n * n];
        var c = (n - 1) / 2.0;
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var dx = (x - c) / (n / 2.0);
                var dy = (y - c) / (n / 2.0);
                var d = dx * dx + dy * dy;
                if (d >= 1)
                    continue;
                var a = Math.Exp(-d * 5) * (1 - d) * 0.75;
                var alpha = (int)Math.Round(a * 255);
                pixels[y * n + x] = (alpha << 24) | ((int)(tint.R * a) << 16) | ((int)(tint.G * a) << 8) | (int)(tint.B * a);
            }
        return FromPixels(pixels, n);
    }

    public static Bitmap MakeSpark(int n, Color tint, Color hot, int variant)
    {
        const int Super = 4;
        var m = n * Super;
        using var big = new Bitmap(m, m, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(big))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            var c = m / 2f;
            using (var path = new GraphicsPath())
            {
                var r = m * 0.34f;
                path.AddEllipse(c - r, c - r, r * 2, r * 2);
                using var glow = new PathGradientBrush(path) { CenterColor = Color.FromArgb(120, tint), SurroundColors = new[] { Color.FromArgb(0, tint) } };
                glow.Blend = new Blend { Factors = new[] { 0f, 0.12f, 0.4f, 0.75f, 1f }, Positions = new[] { 0f, 0.25f, 0.5f, 0.75f, 1f } };
                g.FillPath(glow, path);
            }
            var random = new Random(variant * 131 + 7);
            var turn = variant * 0.41 + 0.2;
            for (var k = 0; k < 8; k++)
            {
                var angle = turn + k * Math.PI / 4 + (random.NextDouble() - 0.5) * 0.12;
                var length = (k % 2 == 0 ? 0.49f : 0.3f) * m * (0.82f + (float)random.NextDouble() * 0.18f);
                var half = Math.Max(Super * 0.45f, m * (k % 2 == 0 ? 0.028f : 0.02f));
                var dx = (float)Math.Cos(angle);
                var dy = (float)Math.Sin(angle);
                var tip = new PointF(c + dx * length, c + dy * length);
                var shape = new[] { new PointF(c - dy * half, c + dx * half), tip, new PointF(c + dy * half, c - dx * half), new PointF(c - dx * half, c - dy * half) };
                using var ray = new LinearGradientBrush(new PointF(c, c), tip, Color.FromArgb(230, hot), Color.FromArgb(0, tint)) { WrapMode = WrapMode.TileFlipX };
                g.FillPolygon(ray, shape);
            }
            var dust = Math.Max(6, n / 4);
            using (var brush = new SolidBrush(hot))
                for (var k = 0; k < dust; k++)
                {
                    var angle = random.NextDouble() * Math.PI * 2;
                    var distance = m * (0.1 + random.NextDouble() * 0.34);
                    var dot = Math.Max(Super * 0.9f, m / 64f);
                    brush.Color = Color.FromArgb(60 + random.Next(110), hot);
                    g.FillEllipse(brush, c + (float)(Math.Cos(angle) * distance) - dot / 2, c + (float)(Math.Sin(angle) * distance) - dot / 2, dot, dot);
                }
            using (var path = new GraphicsPath())
            {
                var r = m * 0.14f;
                path.AddEllipse(c - r, c - r, r * 2, r * 2);
                using var core = new PathGradientBrush(path) { CenterColor = Color.FromArgb(255, 255, 255, 250), SurroundColors = new[] { Color.FromArgb(0, hot) } };
                g.FillPath(core, path);
            }
        }
        var bitmap = new Bitmap(n, n, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(big, new Rectangle(0, 0, n, n), 0, 0, m, m, GraphicsUnit.Pixel, attributes);
        }
        return bitmap;
    }
}
