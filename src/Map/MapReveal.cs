using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public static class MapReveal
{
    const double ArtWidth = 2000;
    const double RimWidth = 3;
    const double GlowWidth = 14;
    const double GlowAlpha = 110;
    const double Corner = 3;
    static readonly (byte R, byte G, byte B) Ground = (212, 178, 96);
    static readonly (byte R, byte G, byte B) Rim = (104, 46, 24);
    static readonly (byte R, byte G, byte B) Glow = (191, 143, 0);

    abstract record Part;

    sealed record Room(double X0, double Z0, double X1, double Z1) : Part;

    sealed record Hall(double X0, double Z0, double X1, double Z1) : Part;

    sealed record Shape(params (double X, double Z)[] Points) : Part;

    static readonly Dictionary<string, Part[]> Outlines = new(StringComparer.Ordinal)
    {
        ["LostWood"] = new Part[]
        {
            new Room(-47, 28, -30, 76),
            new Hall(-41, 9, -35, 28),
            new Room(-43, -12, -19, 11),
            new Hall(-19, -2.5, 26, 2.5),
            new Hall(-2.5, -19, 2.5, 19),
            new Hall(21.5, -40, 26.5, 19),
            new Hall(26, -2.5, 34, 2.5),
            new Shape((31, -3), (41, -5), (55, 14), (49, 22.5), (30.5, 6)),
            new Room(14, -40, 38, -20),
            new Hall(5, -28.5, 60, -23.5),
            new Room(57, -32, 68, -20),
            new Hall(45, -91, 50, -4),
            new Room(-20, -55, 33, -42),
            new Hall(33, -51.5, 67, -46.5),
            new Hall(5, -74.5, 67, -69.5),
            new Hall(21.5, -91, 26.5, -56),
            new Shape((5, -90), (18, -90), (23, -76), (16, -72), (6, -82))
        },
        ["HountedWasteland"] = new Part[]
        {
            new Shape((-118, -68), (-98, -88), (-67, -78), (-49, -136), (29, -143), (46, -133), (57, -94), (46, -64), (36, -57),
                (39, -45), (48, -39), (43, -22), (52, -15), (40, 11), (44, 19), (57, 19), (66, -2), (135, 52), (125, 68), (63, 56),
                (54, 65), (46, 81), (21, 74), (21, 13), (19, -25), (7, -34), (5, -57), (-10, -65), (-18, -87), (-10, -104), (-14, -107),
                (-35, -96), (-33, -85), (-25, -78), (-22, -49), (-37, -35), (-105, -24), (-119, -45))
        }
    };

    public static bool Has(string label) => Outlines.ContainsKey(label);

    public static void Paint(DecodedTexture texture, MapArea area)
    {
        if (!Outlines.TryGetValue(area.Label, out var parts))
            return;
        var (width, height) = (texture.Width, texture.Height);
        PointF At(double x, double z)
        {
            var (u, v) = area.ToTexture(x, z, width, height);
            return new PointF((float)u, (float)v);
        }
        var ground = new bool[width * height];
        using (var mask = new Bitmap(width, height, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(mask))
            {
                g.SmoothingMode = SmoothingMode.None;
                g.Clear(Color.Transparent);
                foreach (var part in parts)
                {
                    using var path = new GraphicsPath();
                    switch (part)
                    {
                        case Room room:
                            Rounded(path, At(room.X0, room.Z0), At(room.X1, room.Z1), (float)(At(Corner, 0).X - At(0, 0).X));
                            break;
                        case Hall hall:
                            path.AddRectangle(RectangleF.FromLTRB(At(hall.X0, hall.Z0).X, At(hall.X0, hall.Z0).Y, At(hall.X1, hall.Z1).X, At(hall.X1, hall.Z1).Y));
                            break;
                        case Shape shape:
                            path.AddPolygon(shape.Points.Select(p => At(p.X, p.Z)).ToArray());
                            break;
                    }
                    g.FillPath(Brushes.White, path);
                }
            }
            var locked = mask.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[width * 4];
                for (var y = 0; y < height; y++)
                {
                    Marshal.Copy(locked.Scan0 + y * locked.Stride, row, 0, row.Length);
                    for (var x = 0; x < width; x++)
                        ground[y * width + x] = row[x * 4 + 3] != 0;
                }
            }
            finally
            {
                mask.UnlockBits(locked);
            }
        }
        var distance = Distances(ground, width, height);
        var unit = width / ArtWidth;
        var rim = RimWidth * unit;
        var glow = GlowWidth * unit;
        var rgba = texture.Rgba;
        for (var i = 0; i < ground.Length; i++)
        {
            var d = distance[i] / 3.0;
            if (ground[i])
                Blend(rgba, i * 4, Ground, 1);
            else if (d <= rim)
                Blend(rgba, i * 4, Rim, 1);
            else if (d <= rim + glow)
                Blend(rgba, i * 4, Glow, GlowAlpha / 255 * (1 - (d - rim) / glow));
        }
    }

    static void Rounded(GraphicsPath path, PointF a, PointF b, float radius)
    {
        var box = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        var d = Math.Min(radius * 2, Math.Min(box.Width, box.Height));
        if (d <= 0)
        {
            path.AddRectangle(box);
            return;
        }
        path.AddArc(box.Left, box.Top, d, d, 180, 90);
        path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
        path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
        path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
    }

    static void Blend(byte[] rgba, int at, (byte R, byte G, byte B) colour, double alpha)
    {
        var a = rgba[at + 3] / 255.0;
        var outA = alpha + a * (1 - alpha);
        if (outA <= 0)
            return;
        rgba[at] = (byte)Math.Round((colour.R * alpha + rgba[at] * a * (1 - alpha)) / outA);
        rgba[at + 1] = (byte)Math.Round((colour.G * alpha + rgba[at + 1] * a * (1 - alpha)) / outA);
        rgba[at + 2] = (byte)Math.Round((colour.B * alpha + rgba[at + 2] * a * (1 - alpha)) / outA);
        rgba[at + 3] = (byte)Math.Round(outA * 255);
    }

    static int[] Distances(bool[] inside, int width, int height)
    {
        const int far = int.MaxValue / 2;
        var d = new int[inside.Length];
        for (var i = 0; i < d.Length; i++)
            d[i] = inside[i] ? 0 : far;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var i = y * width + x;
                if (d[i] == 0)
                    continue;
                var best = d[i];
                if (x > 0)
                    best = Math.Min(best, d[i - 1] + 3);
                if (y > 0)
                {
                    best = Math.Min(best, d[i - width] + 3);
                    if (x > 0)
                        best = Math.Min(best, d[i - width - 1] + 4);
                    if (x < width - 1)
                        best = Math.Min(best, d[i - width + 1] + 4);
                }
                d[i] = best;
            }
        for (var y = height - 1; y >= 0; y--)
            for (var x = width - 1; x >= 0; x--)
            {
                var i = y * width + x;
                if (d[i] == 0)
                    continue;
                var best = d[i];
                if (x < width - 1)
                    best = Math.Min(best, d[i + 1] + 3);
                if (y < height - 1)
                {
                    best = Math.Min(best, d[i + width] + 3);
                    if (x < width - 1)
                        best = Math.Min(best, d[i + width + 1] + 4);
                    if (x > 0)
                        best = Math.Min(best, d[i + width - 1] + 4);
                }
                d[i] = best;
            }
        return d;
    }
}
